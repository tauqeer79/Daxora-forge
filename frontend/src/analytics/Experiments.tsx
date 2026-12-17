import { PagedTable } from "../PagedTable";
import { useCopilotPage } from "../CopilotContext";
import { useEffect, useRef, useState } from "react";
import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import {
  DatasetPicker,
  DataTable,
  NumberField,
  ColumnField,
  MultiColumns,
  iqBase,
  number,
  type Dataset,
} from "./DataControls";
import { ComputedPlot } from "./ChartView";
import {
  experimentsUrl as url,
  type Experiment,
  type ExperimentRun,
  type Summary,
  type Job,
  type Curves,
  type Importances,
} from "./learningTypes";

type Opts = {
  canEdit: boolean;
  items: Experiment[];
  presets: {
    mode: string;
    algorithms: string[];
    tune: boolean;
    description: string;
  }[];
  algorithms: string[];
  pythonAlgorithms: string[];
  agentCanTrain: boolean;
};
type Trained = {
  run: ExperimentRun;
  droppedRows: number;
  regression: { r2: number; mae: number; rmse: number; mape: number } | null;
  classification: {
    labels: string[];
    confusion: number[][];
    accuracy: number;
    macroF1: number;
    perClass: {
      class: string;
      support: number;
      precision: number;
      recall: number;
      f1: number;
    }[];
  } | null;
  trainAccuracy: number | null;
};
const jobsActive = (list: Job[] | undefined) =>
  !!list?.some((j) => j.status === "Queued" || j.status === "Running");
export function Metrics({ summary: s }: { summary: Summary }) {
  return (
    <>
      <div className="kpis">
        {[
          [s.scoreName, s.score],
          ["Training rows", s.trainRows],
          ["Held-out rows", s.testRows],
          ["MAE", s.mae],
          ["RMSE", s.rmse],
          ["Accuracy", s.accuracy],
          ["AUC", s.auc],
          ["Macro F1", s.macroF1],
        ]
          .filter(([, v]) => v != null)
          .map(([k, v]) => (
            <div className="kpi" key={k}>
              <span>{t(String(k))}</span>
              <b>{number(Number(v))}</b>
            </div>
          ))}
      </div>
      {s.notes.map((n, i) => (
        <p className="small muted" key={i}>
          {n}
        </p>
      ))}
    </>
  );
}
export function Interpretation({
  importance,
  shap,
  dependence,
}: {
  importance: Importances;
  shap: Importances;
  dependence: Curves;
}) {
  return (
    <>
      {[
        [t("Permutation importance"), importance],
        [t("SHAP contributions"), shap],
      ].map(
        ([name, rows]) =>
          (rows as Importances).length > 0 && (
            <details key={String(name)}>
              <summary>{String(name)}</summary>
              <DataTable
                columns={["Feature", "Value"]}
                rows={(rows as Importances).map((v) => [v.column, v.drop])}
              />
            </details>
          ),
      )}
      {dependence.length > 0 && (
        <details>
          <summary>{t("Partial dependence")}</summary>
          {dependence.map((c) => (
            <ComputedPlot
              key={c.column}
              label={c.column}
              option={{
                xAxis: { type: "category", data: c.x },
                yAxis: { type: "value" },
                series: [{ type: "line", data: c.y }],
                title: { text: c.column },
              }}
            />
          ))}
        </details>
      )}
    </>
  );
}
export function Experiments() {
  const client = useQueryClient(),
    catalog = useQuery({
      queryKey: ["experiments"],
      queryFn: () => api<Opts>(url),
    });
  const [newForm, create] = useState(false),
    [choice, pick] = useState("");
  const e = catalog.data?.items.find((e) => e.id === choice);
  const [newData, source] = useState<Dataset>(),
    [name, setName] = useState(""),
    [description, describe] = useState(""),
    [target, setTarget] = useState("");
  const newView = useQuery({
    queryKey: ["iq-explore", newData],
    queryFn: () =>
      api<{ columns: { name: string; kind: string }[] }>(
        iqBase + "/explore",
        "POST",
        newData,
      ),
    enabled: !!newData,
  });
  const [overridden,override]=useState(false);
  const suggested=useQuery({
    queryKey:["experiment-target",newData],enabled:!!newData && !!newView.data,staleTime:Infinity,retry:false,
    queryFn:()=>api<{target:string|null}>("/analytics/experiment-target","POST",newData)
  });
  useEffect(()=>{
    if(!overridden && suggested.data?.target && newView.data?.columns.some(c=>c.name===suggested.data?.target))
      setTarget(suggested.data.target);
  },[suggested.data,newView.data,overridden]);
  const save = useMutation({
    mutationFn: () =>
      api<Experiment>(url, "POST", { ...newData, name, description, target }),
    onSuccess: async (e) => {
      await client.invalidateQueries({ queryKey: ["experiments"] });
      pick(e.id);
      create(false);
      source(undefined);
      setTarget("");
      setName("");
      describe("");
    },
  });
  const error = catalog.error ?? newView.error ?? save.error;
  useCopilotPage(
    newForm || !e
      ? {
          route: "/experiments",
          datasetConnection: newData?.connectionId,
          datasetPath: newData?.path,
          columns: newView.data?.columns.map((c) => c.name),
        }
      : null,
    {
      action: async (instruction) => {
        if (
          !instruction.toLowerCase().startsWith("target:") ||
          !newForm ||
          !newData
        )
          throw Error(t("Choose the dataset for a new experiment first."));
        const asked = instruction.slice(7).trim(),
          column = newView.data?.columns.find(
            (c) => c.name.toLowerCase() === asked.toLowerCase(),
          );
        if (!column) throw Error(t("Choose an existing target column."));
        const result = await api<Experiment>(url, "POST", {
          ...newData,
          name: name.trim() || "Predict " + column.name,
          description,
          target: column.name,
        });
        await client.invalidateQueries({ queryKey: ["experiments"] });
        pick(result.id);
        create(false);
        source(undefined);
        setTarget("");
        setName("");
        describe("");
        return t("Experiment created") + " · " + result.name;
      },
    },
  );
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t("Experiments")}</h1>
          <p className="muted">
            {t(
              "Train and compare models on a dataset. Every metric is measured on rows held out from training; the best run can be registered as a model.",
            )}
          </p>
        </div>
        {catalog.data?.canEdit && (
          <button className="btn primary" onClick={() => create(!newForm)}>
            + {t("New experiment")}
          </button>
        )}
      </div>
      {error && <p role="alert">{error.message}</p>}
      {catalog.isLoading && <p role="status">{t("Loading…")}</p>}
      {newForm && (
        <form
          className="panel"
          onSubmit={(ev) => {
            ev.preventDefault();
            save.mutate();
          }}
        >
          <h2>{t("New experiment")}</h2>
          <DatasetPicker
            selected={newData}
            onSelect={(d) => {
              source(d);
              override(false);setTarget("");
            }}
          />
          <div className="form-grid">
            <label>
              {t("Experiment name")}
              <input
                required
                value={name}
                onChange={(ev) => setName(ev.target.value)}
              />
            </label>
            <label>
              {t("Description")}
              <input
                value={description}
                onChange={(ev) => describe(ev.target.value)}
              />
            </label>
            <ColumnField
              label="Prediction target"
              values={newView.data?.columns.map((c) => c.name) ?? []}
              value={target}
              onChange={v=>{override(true);setTarget(v)}}
            />
            {suggested.isFetching && <small role="status">{t("Choosing an outcome…")}</small>}
            {!overridden && suggested.data?.target && <small>{t("AI suggestion. Review or change the prediction target.")}</small>}
          </div>
          <button
            className="btn primary"
            disabled={!newData || !target || save.isPending}
          >
            {t("Create experiment")}
          </button>
          <button type="button" onClick={() => create(false)}>
            {t("Cancel")}
          </button>
        </form>
      )}
      <div className="two-col">
        <section className="panel">
          <h2>{t("Experiments")}</h2>
          {catalog.data?.items.length === 0 && (
            <p className="muted">{t("No experiments yet.")}</p>
          )}
          <ul className="plain">
            {catalog.data?.items.map((e) => (
              <li key={e.id}>
                <button
                  className={"btn " + (choice === e.id ? "primary" : "ghost")}
                  onClick={() => pick(e.id)}
                >
                  {e.name}
                </button>
                <div className="small muted">
                  {e.task} · {e.target} · {e.runs.length} {t("runs")}
                </div>
              </li>
            ))}
          </ul>
        </section>
        {e && catalog.data && (
          <ExperimentDetail
            key={e.id}
            e={e}
            opts={catalog.data}
            gone={() => pick("")}
          />
        )}
      </div>
    </>
  );
}
function ExperimentDetail({
  e,
  opts,
  gone,
}: {
  e: Experiment;
  opts: Opts;
  gone: () => void;
}) {
  const client = useQueryClient(),
    endpoint = url + "/" + e.id;
  const view = useQuery({
    queryKey: [
      "iq-explore",
      { connectionId: e.dataset.connectionId, path: e.dataset.objectPath },
    ],
    queryFn: () =>
      api<{ columns: { name: string; kind: string }[] }>(
        iqBase + "/explore",
        "POST",
        { connectionId: e.dataset.connectionId, path: e.dataset.objectPath },
      ),
  });
  const choices = (view.data?.columns ?? [])
    .filter((c) => c.kind !== "Date")
    .map((c) => c.name)
    .filter((n) => n !== e.target);
  const [features, setFeatures] = useState<string[]>([]),
    initialized = useRef(false);
  useEffect(() => {
    if (view.data && !initialized.current) {
      setFeatures(choices);
      initialized.current = true;
    }
  }, [view.data]);
  const [testShare, split] = useState(0.2),
    [seed, setSeed] = useState(42),
    [lambda, setLambda] = useState(0.001),
    [topK, setTop] = useState(0);
  const [preset, setPreset] = useState("Quick"),
    [algorithms, algs] = useState<string[]>(opts.presets[0]?.algorithms ?? []),
    [tune, setTune] = useState(false);
  const [selected, select] = useState<string>(""),
    [compare, setCompare] = useState<string[]>([]),
    [regName, reg] = useState(e.name),
    [receipt, notify] = useState("");
  const jobs = useQuery({
    queryKey: ["training-jobs", e.id],
    queryFn: () => api<Job[]>(endpoint + "/jobs"),
    refetchInterval: (q) => (jobsActive(q.state.data) ? 2000 : false),
  });
  const jobStamp = useRef("");
  useEffect(() => {
    const stamp =
      jobs.data
        ?.filter((j) => j.status === "Succeeded" || j.status === "Failed")
        .map((j) => j.id)
        .join(",") ?? "";
    if (stamp && stamp !== jobStamp.current) {
      void client.invalidateQueries({ queryKey: ["experiments"] });
    }
    jobStamp.current = stamp;
  }, [jobs.data]);
  const python = useQuery({
    queryKey: ["training-python"],
    queryFn: () =>
      api<{ available: boolean; message: string }>(url + "/python"),
    enabled: preset === "Custom",
    staleTime: 60000,
  });
  const train = useMutation({
    mutationFn: () =>
      api<Trained>(endpoint + "/train", "POST", {
        target: e.target,
        features,
        testShare,
        seed,
        lambda,
        topK: topK || null,
      }),
    onSuccess: async (d) => {
      select(d.run.id);
      await client.invalidateQueries({ queryKey: ["experiments"] });
    },
  });
  const auto = useMutation({
    mutationFn: () =>
      api<Job>(endpoint + "/automl", "POST", {
        features,
        algorithms,
        testShare,
        seed,
        tune,
      }),
    onSuccess: () => jobs.refetch(),
  });
  useCopilotPage(
    {
      route: "/experiments",
      datasetConnection: e.dataset.connectionId,
      datasetPath: e.dataset.objectPath,
      itemName: e.name,
      columns: view.data?.columns.map((c) => c.name),
    },
    {
      action: async (instruction) => {
        if (instruction.toLowerCase() !== "automl")
          throw Error(t("That action is unavailable for this experiment."));
        if (!features.length)
          throw Error(t("Choose at least one feature column."));
        if (auto.isPending)
          throw Error(t("Training is already being requested."));
        await auto.mutateAsync();
        return t("Training started") + " · " + e.name;
      },
    },
  );
  const remove = useMutation({
    mutationFn: () => api(endpoint, "DELETE"),
    onSuccess: async () => {
      gone();
      await client.invalidateQueries({ queryKey: ["experiments"] });
    },
  });
  const register = useMutation({
    mutationFn: (id: string) =>
      api<{ name: string; version: number }>(endpoint + "/register", "POST", {
        runId: id,
        name: regName,
      }),
    onSuccess: async (d) => {
      notify(d.name + " v" + d.version + " · " + t("Staging"));
      await client.invalidateQueries({ queryKey: ["models"] });
    },
  });
  const explain = useMutation({
    mutationFn: (id: string) =>
      api<{ text: string; unverifiedNumbers: string[] }>(
        endpoint + "/explain",
        "POST",
        { runId: id },
      ),
  });
  const r = e.runs.find((r) => r.id === selected),
    latest = train.data?.run.id === r?.id ? train.data : undefined,
    error =
      view.error ??
      train.error ??
      auto.error ??
      remove.error ??
      register.error ??
      explain.error ??
      jobs.error;
  return (
    <section className="panel">
      <div className="panel-head">
        <h2>{e.name}</h2>
        {opts.canEdit && (
          <button
            className="btn small ghost"
            disabled={remove.isPending}
            onClick={() => {
              if (confirm(t("Delete this experiment?"))) remove.mutate();
            }}
          >
            {t("Delete")}
          </button>
        )}
      </div>
      <p className="small muted">
        {e.dataset.connectionName} · {e.dataset.objectPath} · {e.task} ·{" "}
        {e.target}
      </p>
      {error && <p role="alert">{error.message}</p>}
      {receipt && (
        <p role="status">
          {receipt} · <a href="/predictions">{t("Model registry")}</a>
        </p>
      )}
      {opts.canEdit && (
        <>
          <MultiColumns names={choices} selected={features} set={setFeatures} />
          <div className="form-grid">
            <NumberField
              label="Test share"
              value={testShare}
              onChange={split}
              min={0.05}
              max={0.5}
              step={0.05}
            />
            <NumberField label="Seed" value={seed} onChange={setSeed} />
            <NumberField
              label="Regularization"
              value={lambda}
              onChange={setLambda}
              min={0}
              step={0.001}
            />
            <NumberField
              label="Top features (0 = all)"
              value={topK}
              onChange={setTop}
              min={0}
            />
          </div>
          <button
            className="btn primary"
            disabled={!features.length || train.isPending}
            onClick={() => train.mutate()}
          >
            {t("Train baseline")}
          </button>
          <h3>{t("AutoML")}</h3>
          <ColumnField
            label="Training preset"
            values={opts.presets.map((p) => p.mode)}
            value={preset}
            onChange={(m) => {
              setPreset(m);
              const p = opts.presets.find((p) => p.mode === m)!;
              if (m !== "Custom") {
                algs(p.algorithms);
                setTune(p.tune);
              }
            }}
            optional={false}
          />
          <p className="small muted">
            {opts.presets.find((p) => p.mode === preset)?.description}
          </p>
          {preset === "Custom" && (
            <>
              <fieldset>
                <legend>{t("Algorithms")}</legend>
                {[...opts.algorithms, ...opts.pythonAlgorithms].map((a) => (
                  <label key={a} className="check">
                    <input
                      type="checkbox"
                      checked={algorithms.includes(a)}
                      onChange={(v) =>
                        algs(
                          v.target.checked
                            ? [...algorithms, a]
                            : algorithms.filter((x) => x !== a),
                        )
                      }
                    />
                    {a}
                  </label>
                ))}
              </fieldset>
              {python.data && <p className="muted">{python.data.message}</p>}
              <label className="check">
                <input
                  type="checkbox"
                  checked={tune}
                  onChange={(v) => setTune(v.target.checked)}
                />
                {t("Tune hyperparameters")}
              </label>
            </>
          )}
          <button
            className="btn"
            disabled={!features.length || !algorithms.length || auto.isPending}
            onClick={() => auto.mutate()}
          >
            {t("Run AutoML")}
          </button>
        </>
      )}
      {!!jobs.data?.length && (
        <DataTable
          columns={["Training job", "Status", "Outcome", "Worker"]}
          rows={jobs.data.map((j) => [
            j.title,
            j.status,
            j.outcome,
            j.agentName || t("Local"),
          ])}
        />
      )}
      <h3>{t("Run history")}</h3>
      <div className="table-scroll">
        <PagedTable className="data">
          <thead>
            <tr>
              {["Compare", "Run", "Algorithm", "Holdout score", "Seconds"].map(
                (s) => (
                  <th key={s}>{t(s)}</th>
                ),
              )}
            </tr>
          </thead>
          <tbody>
            {[...e.runs].reverse().map((x) => (
              <tr key={x.id}>
                <td>
                  <input
                    aria-label={t("Compare") + " " + x.number}
                    type="checkbox"
                    checked={compare.includes(x.id)}
                    onChange={(v) =>
                      setCompare(
                        v.target.checked
                          ? [...compare.slice(-1), x.id]
                          : compare.filter((k) => k !== x.id),
                      )
                    }
                  />
                </td>
                <td>
                  <button
                    className="btn small"
                    onClick={() => {
                      select(x.id);
                      explain.reset();
                    }}
                  >
                    #{x.number}
                  </button>
                </td>
                <td>{x.algorithm}</td>
                <td>
                  {x.summary.scoreName} {number(x.summary.score)}
                </td>
                <td>{number(x.seconds)}</td>
              </tr>
            ))}
          </tbody>
        </PagedTable>
      </div>
      {compare.length === 2 && (
        <DataTable
          columns={[
            "Run",
            "Train rows",
            "Test rows",
            "R²",
            "MAE",
            "Accuracy",
            "AUC",
          ]}
          rows={compare
            .map((id) => e.runs.find((x) => x.id === id)!)
            .map((x) => [
              x.number,
              x.summary.trainRows,
              x.summary.testRows,
              x.summary.r2,
              x.summary.mae,
              x.summary.accuracy,
              x.summary.auc,
            ])}
        />
      )}
      {r && (
        <>
          <h3>
            {t("Run")} #{r.number}
          </h3>
          <p>
            {r.algorithm} · {r.settings}
          </p>
          <Metrics summary={r.summary} />
          <DataTable
            columns={["Feature", "Association", "Weight", "Selected"]}
            rows={r.summary.ranking.map((x) => [
              x.column,
              x.association,
              x.weight,
              x.selected ? "✓" : "",
            ])}
          />
          {latest?.classification && (
            <DataTable
              columns={["Actual / predicted", ...latest.classification.labels]}
              rows={latest.classification.confusion.map((row, i) => [
                latest.classification!.labels[i],
                ...row,
              ])}
            />
          )}
          <Interpretation
            importance={r.importance}
            shap={r.shap}
            dependence={r.dependence}
          />
          <button
            disabled={explain.isPending}
            onClick={() => explain.mutate(r.id)}
          >
            {t("Explain run")}
          </button>
          {explain.data && (
            <p style={{ whiteSpace: "pre-wrap" }}>{explain.data.text}</p>
          )}
          {opts.canEdit && (
            <div className="toolbar">
              <label>
                {t("Registered model name")}
                <input value={regName} onChange={(v) => reg(v.target.value)} />
              </label>
              <button
                disabled={register.isPending || !regName}
                onClick={() => register.mutate(r.id)}
              >
                {t("Register model")}
              </button>
            </div>
          )}
        </>
      )}
    </section>
  );
}
