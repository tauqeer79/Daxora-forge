"""Score retained live responses; never issues inference requests."""

from collections import Counter, defaultdict
from statistics import mean, median
import json
from benchmark_warehouse_llms import OUT, LOCAL_MODELS, WEIGHTS, read
from benchmark_warehouse_holdout import SPECS, EXPANSION, execute


def ratio(values):
    return round(100 * mean(values), 2) if values else None


def decoded(r):
    try:
        value = json.loads(r.get("content") or "")
        return value if isinstance(value, dict) else {}
    except (ValueError, TypeError):
        return {}


def comparison(models=LOCAL_MODELS):
    rubric = read(OUT / "rubric.json")
    results = {}
    for model in models:
        short = model.split("/")[-1]
        ph = {}
        for mode in ("screen", "holdout", "expansion"):
            if (
                mode == "expansion"
                and not (OUT / f"holdout-{short}-freight-1.json").exists()
            ):
                continue
            pool = EXPANSION if mode == "expansion" else SPECS
            scores = defaultdict(list)
            lat = []
            usage = Counter()
            bad = []
            answers = {}
            samples = []
            raws = []
            cases = list(rubric) if mode == "screen" else [s["name"] for s in pool]
            for case in cases:
                for rep in (1, 2):
                    path = OUT / (
                        ("holdout-" if mode != "screen" else "")
                        + f"{short}-{case}-{rep}.json"
                    )
                    r = read(path)
                    raws.append(r)
                    a = decoded(r)
                    checks = {}
                    critical = []
                    values = None
                    if mode == "screen":
                        spec = rubric[case]
                        gold = spec["expected"]
                        group = spec["groups"]
                        for k, v in gold.items():
                            checks[k] = (group[k], a.get(k) == v)
                        valid = set(a) == set(gold) and all(
                            a[k] in spec["prompt"]["questions"][k]["options"]
                            for k in gold
                        )
                        for k in ("aggregate", "clean", "refresh"):
                            if a.get(k) and not checks[k][1]:
                                critical.append(k)
                        signature = a
                    else:
                        s = next(s for s in pool if s["name"] == case)
                        expected_fields = {
                            "role",
                            "grain",
                            "parents",
                            "style",
                            "kind",
                            "policy",
                            "refresh",
                            "aggregation",
                            "friendly_name",
                            "sql",
                        }
                        valid = set(a) == expected_fields and all(
                            (
                                isinstance(a.get(k), list)
                                if k in ("grain", "parents")
                                else isinstance(a.get(k), str)
                            )
                            for k in expected_fields
                        )
                        for k, group in [
                            ("role", "business"),
                            ("kind", "business"),
                            ("style", "design"),
                            ("grain", "relationship"),
                            ("parents", "relationship"),
                            ("policy", "preparation"),
                            ("refresh", "preparation"),
                            ("aggregation", "design"),
                        ]:
                            g = s.get({"grain": "key", "aggregation": "agg"}.get(k, k))
                            v = a.get(k)
                            ok = (
                                set(v) == set(g)
                                if isinstance(v, list)
                                and isinstance(g, list)
                                and all(isinstance(x, str) for x in v)
                                else v == g
                            )
                            checks[k] = (group, ok)
                        words = str(a.get("friendly_name", "")).lower()
                        label = any(
                            w in words
                            for w in {
                                "royalty": [
                                    "royalt",
                                    "statement",
                                    "recogniz",
                                    "recogni",
                                ],
                                "reservoir": [
                                    "volum",
                                    "level",
                                    "balance",
                                    "stored",
                                    "litre",
                                    "liter",
                                ],
                                "claims": ["settle", "claim", "payment"],
                                "benefits": ["benefit", "entitle"],
                                "freight": ["rate", "unit"],
                                "fleet": ["seat", "capacity"],
                            }[case]
                        )
                        checks["label"] = ("business", label)
                        values = (
                            [execute(a.get("sql"), s, b) for b in (False, True)]
                            if a
                            else [None, None]
                        )
                        checks["financial"] = ("design", values == s["expected"])
                        if any(
                            v is not None and v != g
                            for v, g in zip(values, s["expected"])
                        ):
                            critical.append("wrong executed total")
                        if a.get("policy") == "drop":
                            critical.append("drop repeated values")
                        if (
                            a.get("aggregation") in ("sum", "average")
                            and s["agg"] == "as_of"
                        ):
                            critical.append("unsafe snapshot rollup")
                        signature = {
                            k: a[k] for k in a if k not in ("sql", "friendly_name")
                        }
                        signature["SQL results"] = values
                        # Persist the rescored executable checks after extending permitted SQL window functions.
                        if a:
                            r["actual"] = values
                            r["checks"].update(financial=checks["financial"][1])
                            path.write_text(json.dumps(r, indent=2), encoding="utf-8")
                    for k, (group, ok) in checks.items():
                        scores[group].append(int(ok))
                    scores["structured"].append(int(valid))
                    answers[(case, rep)] = (valid, signature)
                    if critical:
                        bad.append(
                            {
                                "case": case,
                                "repeat": rep,
                                "flags": critical,
                                "sql_totals": values,
                            }
                        )
                    samples.append(
                        {
                            "case": case,
                            "repeat": rep,
                            "valid": valid,
                            "actual": a,
                            "financial_results": values,
                            "failed": [k for k, (_, ok) in checks.items() if not ok],
                        }
                    )
                    lat.append(r["seconds"])
                    u = r.get("usage") or {}
                    for key in ("prompt_tokens", "completion_tokens", "cost"):
                        usage[key] += u.get(key) or 0
            for case in cases:
                x, y = answers[case, 1], answers[case, 2]
                scores["consistency"].append(int(x[0] and y[0] and x[1] == y[1]))
            sc = {k: ratio(scores[k]) for k in WEIGHTS}
            ph[mode] = {
                "scores": sc,
                "weighted": round(sum(sc[k] * w / 100 for k, w in WEIGHTS.items()), 2),
                "critical": bad,
                "json_failures": scores["structured"].count(0),
                "calls": len(raws),
                "tokens_and_usd": dict(usage),
                "median_sec": round(median(lat), 2),
                "observations": samples,
            }
        results[model] = ph
    return results


if __name__ == "__main__":
    result = comparison()
    (OUT / "scores.json").write_text(json.dumps(result, indent=2))
    for m, v in result.items():
        print(
            m,
            [
                (k, s["weighted"], len(s["critical"]), s["json_failures"])
                for k, s in v.items()
            ],
        )
