"""Daxora ETL optional Python AutoML engine.

Called by Daxora ETL as:  python automl_engine.py <work-dir>     (or  --probe  to check the install)
<work-dir> holds spec.json, x.bin and y.bin (little-endian float64, rows x cols already encoded by Daxora ETL).
Writes model.json in Daxora ETL's portable format (trees / weights), so the saved model scores inside Daxora ETL
pipelines without Python. Before writing, the exported model is re-scored here and must match scikit-learn's own
predictions; otherwise the run fails rather than saving a wrong model.
"""
import json
import sys
import time

import numpy as np


def optional(name):
    try:
        return __import__(name).__version__
    except Exception:
        return None


def probe():
    import sklearn
    print(json.dumps({"sklearn": sklearn.__version__, "numpy": np.__version__, "python": sys.version.split()[0],
                      "xgboost": optional("xgboost"), "lightgbm": optional("lightgbm")}))


def tree_export(t, classifier):
    feat = t.feature.astype(int)
    feat[feat < 0] = -1
    if classifier:
        v = t.value[:, 0, :]
        s = v.sum(axis=1, keepdims=True)
        s[s == 0] = 1
        v = v / s
        values = v.reshape(-1)
    else:
        values = t.value[:, 0, 0]
    return {"Feature": feat.tolist(), "Threshold": t.threshold.astype(float).tolist(),
            "Left": t.children_left.astype(int).tolist(), "Right": t.children_right.astype(int).tolist(),
            "Value": [float(v) for v in values]}


def hist_export(predictor):
    nodes = predictor.nodes
    feat = np.where(nodes["is_leaf"].astype(bool), -1, nodes["feature_idx"].astype(int))
    return {"Feature": feat.tolist(), "Threshold": nodes["num_threshold"].astype(float).tolist(),
            "Left": nodes["left"].astype(int).tolist(), "Right": nodes["right"].astype(int).tolist(),
            "Value": nodes["value"].astype(float).tolist()}


def xgb_export(node_json):
    """XGBoost goes left when float32(x) < c. Convert to Daxora ETL's x <= t on doubles: t is the midpoint between c and
    the float32 just below it (doubles below it round to a float32 under c)."""
    nodes = {}

    def walk(n):
        nodes[n["nodeid"]] = n
        for ch in n.get("children", []):
            walk(ch)
    walk(json.loads(node_json))
    size = max(nodes) + 1
    feat, th, left, right, val = [-1] * size, [0.0] * size, [-1] * size, [-1] * size, [0.0] * size
    for i, n in nodes.items():
        if "leaf" in n:
            val[i] = float(n["leaf"])
            continue
        f = n["split"]
        feat[i] = int(f[1:]) if isinstance(f, str) else int(f)
        c = np.float32(n["split_condition"])
        below = np.nextafter(c, np.float32(-np.inf))
        th[i] = (float(below) + float(c)) / 2
        left[i], right[i] = n["yes"], n["no"]
    return {"Feature": feat, "Threshold": th, "Left": left, "Right": right, "Value": val}


def lgb_export(tree):
    feat, th, left, right, val = [], [], [], [], []

    def add(n):
        i = len(feat)
        feat.append(-1); th.append(0.0); left.append(-1); right.append(-1); val.append(0.0)
        if "leaf_value" in n:
            val[i] = float(n["leaf_value"])
            return i
        if n.get("decision_type", "<=") != "<=":
            raise RuntimeError("LightGBM categorical splits are not supported")
        feat[i] = int(n["split_feature"]); th[i] = float(n["threshold"])
        left[i] = add(n["left_child"]); right[i] = add(n["right_child"])
        return i
    add(tree["tree_structure"])
    return {"Feature": feat, "Threshold": th, "Left": left, "Right": right, "Value": val}


def init_from_margin(trees, per, X, margin):
    """Starting score per output = raw margin minus the sum of the trees (median over a few rows)."""
    rows = X[:50]
    m = np.asarray(margin).reshape(len(rows), -1)[:, :per] if per > 1 else np.asarray(margin).reshape(-1, 1)[:len(rows)]
    sums = np.zeros((len(rows), per))
    for r, row in enumerate(rows):
        for j, t in enumerate(trees):
            sums[r, j % per] += t["Value"][leaf(t, row)]
    return [float(v) for v in np.median(m - sums, axis=0)]


def leaf(tree, row):
    n = 0
    f, th, l, r = tree["Feature"], tree["Threshold"], tree["Left"], tree["Right"]
    while f[n] >= 0:
        n = l[n] if row[f[n]] <= th[n] else r[n]
    return n


def replay(model, X, task):
    """Predict the way Daxora ETL's ScoringModel.Predict does."""
    out = []
    for row in X:
        if model["Algorithm"] == "RandomForest":
            k = model["Outputs"]
            acc = np.zeros(k)
            for t in model["Trees"]:
                i = leaf(t, row)
                acc += np.array(t["Value"][i * k:(i + 1) * k])
            acc /= len(model["Trees"])
            if task != "regression":
                acc = acc / acc.sum() if acc.sum() else np.full(k, 1 / k)
            out.append(acc)
        else:
            raw = np.array(model["Init"], dtype=float)
            per = len(raw)
            for j, t in enumerate(model["Trees"]):
                raw[j % per] += model["LearningRate"] * t["Value"][leaf(t, row)]
            if task == "regression":
                out.append(raw)
            elif task == "binary":
                p = 1 / (1 + np.exp(-raw[0]))
                out.append(np.array([1 - p, p]))
            else:
                e = np.exp(raw - raw.max())
                out.append(e / e.sum())
    return np.array(out)


def main(work):
    import sklearn
    from sklearn.ensemble import (ExtraTreesClassifier, ExtraTreesRegressor, HistGradientBoostingClassifier,
                                  HistGradientBoostingRegressor, RandomForestClassifier, RandomForestRegressor)
    from sklearn.model_selection import KFold, RandomizedSearchCV, StratifiedKFold

    spec = json.load(open(f"{work}/spec.json"))
    n, p = spec["rows"], spec["cols"]
    X = np.fromfile(f"{work}/x.bin", dtype="<f8").reshape(n, p)
    y = np.fromfile(f"{work}/y.bin", dtype="<f8")
    task, algo, seed, tune = spec["task"], spec["algorithm"], spec["seed"], spec["tune"]
    classifier = task != "regression"
    if classifier:
        y = y.astype(int)
    started = time.time()

    if algo == "PyHistGB":
        est = (HistGradientBoostingClassifier if classifier else HistGradientBoostingRegressor)(random_state=seed, max_iter=300)
        grid = {"learning_rate": [0.03, 0.06, 0.1, 0.2], "max_leaf_nodes": [15, 31, 63], "min_samples_leaf": [10, 20, 50],
                "l2_regularization": [0.0, 0.1, 1.0], "max_depth": [None, 6, 10]}
    elif algo == "PyXGBoost":
        import xgboost as xgb
        est = (xgb.XGBClassifier if classifier else xgb.XGBRegressor)(n_estimators=300, learning_rate=0.1, max_depth=6, tree_method="hist",
                                                                       random_state=seed, n_jobs=-1, verbosity=0)
        grid = {"learning_rate": [0.03, 0.06, 0.1, 0.2], "max_depth": [3, 4, 6, 8], "min_child_weight": [1, 5, 10],
                "subsample": [0.7, 0.85, 1.0], "colsample_bytree": [0.6, 0.8, 1.0], "reg_lambda": [0.0, 1.0, 5.0]}
    elif algo == "PyLightGBM":
        import lightgbm as lgb
        est = (lgb.LGBMClassifier if classifier else lgb.LGBMRegressor)(n_estimators=300, learning_rate=0.1, num_leaves=31, subsample_freq=1,
                                                                         random_state=seed, n_jobs=-1, verbose=-1)
        grid = {"learning_rate": [0.03, 0.06, 0.1, 0.2], "num_leaves": [15, 31, 63], "min_child_samples": [10, 20, 50],
                "subsample": [0.7, 0.85, 1.0], "colsample_bytree": [0.6, 0.8, 1.0], "reg_lambda": [0.0, 1.0, 5.0]}
    else:
        cls = {"PyRandomForest": (RandomForestClassifier, RandomForestRegressor),
               "PyExtraTrees": (ExtraTreesClassifier, ExtraTreesRegressor)}[algo][0 if classifier else 1]
        # Depth and leaf size are bounded so the exported model stays a reasonable size.
        est = cls(n_estimators=100, random_state=seed, n_jobs=-1, max_depth=14, min_samples_leaf=2)
        grid = {"max_depth": [8, 11, 14], "min_samples_leaf": [2, 5, 10], "max_features": ["sqrt", 0.5, 1.0]}

    note = "default settings"
    if tune:
        cv = StratifiedKFold(3, shuffle=True, random_state=seed) if classifier else KFold(3, shuffle=True, random_state=seed)
        scoring = "r2" if not classifier else ("roc_auc" if task == "binary" else "accuracy")
        search = RandomizedSearchCV(est, grid, n_iter=12, cv=cv, scoring=scoring, random_state=seed, n_jobs=1)
        search.fit(X, y)
        est = search.best_estimator_
        label = {"r2": "R²", "roc_auc": "AUC", "accuracy": "accuracy"}[scoring]
        best = ", ".join(f"{k.replace('_', ' ')} {v}" for k, v in search.best_params_.items())
        note = f"tuned: best of 12 by 3-fold cross-validation ({label} {search.best_score_:.3f}) · {best}"
    else:
        est.fit(X, y)

    if algo == "PyHistGB":
        per = len(est._predictors[0])
        model = {"Algorithm": "GradientBoosting", "Outputs": 1, "LearningRate": 1.0,
                 "Init": [float(v) for v in np.ravel(est._baseline_prediction)][:per],
                 "Trees": [hist_export(pr) for it in est._predictors for pr in it]}
        detail = f"{est.n_iter_} rounds{' (stopped early)' if est.n_iter_ < est.max_iter else ''}, learning rate {est.learning_rate}"
    elif algo == "PyXGBoost":
        trees = [xgb_export(t) for t in est.get_booster().get_dump(dump_format="json")]
        per = spec["classes"] if task == "multi" else 1
        model = {"Algorithm": "GradientBoosting", "Outputs": 1, "LearningRate": 1.0, "Trees": trees,
                 "Init": init_from_margin(trees, per, X, est.predict(X[:50], output_margin=True))}
        detail = f"xgboost {__import__('xgboost').__version__}, {len(trees) // per} rounds, learning rate {est.learning_rate}, depth ≤ {est.max_depth}"
    elif algo == "PyLightGBM":
        trees = [lgb_export(t) for t in est.booster_.dump_model()["tree_info"]]
        per = spec["classes"] if task == "multi" else 1
        model = {"Algorithm": "GradientBoosting", "Outputs": 1, "LearningRate": 1.0, "Trees": trees,
                 "Init": init_from_margin(trees, per, X, est.predict(X[:50], raw_score=True))}
        detail = f"lightgbm {__import__('lightgbm').__version__}, {len(trees) // per} rounds, learning rate {est.learning_rate}, {est.num_leaves} leaves per tree"
    else:
        model = {"Algorithm": "RandomForest", "Outputs": spec["classes"] if classifier else 1, "LearningRate": 1.0, "Init": [],
                 "Trees": [tree_export(e.tree_, classifier) for e in est.estimators_]}
        detail = f"{len(est.estimators_)} trees, depth ≤ {est.max_depth}, ≥ {est.min_samples_leaf} rows per leaf"

    # Check the export: Daxora ETL's prediction rule on the exported trees must reproduce scikit-learn.
    check = X[np.random.default_rng(seed).choice(n, size=min(n, 300), replace=False)]
    mine = replay(model, check, task)
    theirs = est.predict(check).reshape(-1, 1) if not classifier else est.predict_proba(check)
    gap = float(np.max(np.abs(mine - theirs)))
    # XGBoost / LightGBM accumulate in single precision; allow that rounding (a wrong split would be far larger).
    tol = 1e-6 if algo.startswith("PyHist") or algo in ("PyRandomForest", "PyExtraTrees") else 1e-5 * (1 + float(np.max(np.abs(theirs))))
    if gap > tol:
        raise RuntimeError(f"Exported model does not reproduce scikit-learn (max difference {gap:g}); not saved.")

    model["Settings"] = f"scikit-learn {sklearn.__version__} · {note} · {detail}"
    model["Seconds"] = round(time.time() - started, 2)
    json.dump(model, open(f"{work}/model.json", "w"))


if __name__ == "__main__":
    try:
        probe() if sys.argv[1] == "--probe" else main(sys.argv[1])
    except Exception as ex:  # reported to Daxora ETL as the error message
        print(f"{type(ex).__name__}: {ex}", file=sys.stderr)
        sys.exit(1)
