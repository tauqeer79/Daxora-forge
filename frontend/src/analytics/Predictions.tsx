import { RegistryOperations } from "./RegistryOperations";
import { useEffect, useState } from "react";
import { useQuery, useMutation } from "@tanstack/react-query";
import { api, useConnections } from "../api";
import { t } from "../i18n";
import {
  ColumnField,
  DatasetPicker,
  DataTable,
  EnumField,
  useDatasetMenu,
  download,
  iqBase,
  type Dataset,
} from "./DataControls";
import { ComputedPlot } from "./ChartView";
import { type Model, modelsUrl } from "./learningTypes";

type Point = { period: string; value: number; low: number; high: number };
type Result = {
  method: string;
  history: Point[];
  forecast: Point[];
  holdout: number;
  season: number;
  note: string;
  explanation: { text: string } | null;
  backtests: { label: string; mae: number; rmse: number; mape: number }[];
};
function Forecast() {
  const [dataset, select] = useState<Dataset|undefined>(()=>{
    const q=new URLSearchParams(location.search);
    const connectionId=q.get("connectionId"),path=q.get("path");
    return connectionId && path?{connectionId,path}:undefined;
  }),
    [date, setDate] = useState(""),
    [measure, setMeasure] = useState(""),
    [agg, setAgg] = useState(1),
    [grain, setGrain] = useState(0),
    [horizon, setHorizon] = useState(6),
    [season, setSeason] = useState(""),
    [explain, setExplain] = useState(false);
  const menu = useDatasetMenu(),
    profile = useQuery({
      queryKey: ["forecast-profile", dataset],
      queryFn: () =>
        api<{ columns: { name: string; kind: string }[] }>(
          iqBase + "/explore",
          "POST",
          dataset,
        ),
      enabled: !!dataset,
    });
  const dates =
      profile.data?.columns
        .filter((c) => c.kind === "Date")
        .map((c) => c.name) ?? [],
    measures =
      profile.data?.columns
        .filter((c) => c.kind === "Numeric")
        .map((c) => c.name) ?? [];
  const connections=useConnections();
  const destinations=connections.data?.filter(c=>c.canWrite && ["sqlserver","postgresql"].includes(c.connectorKey))??[];
  const [destination,setDestination]=useState("");
  const [schema,setSchema]=useState("");
  const [edited,setEdited]=useState(false);
  const recommendation=useQuery({
    queryKey:["forecast-recommend",dataset],
    enabled:!!dataset && dates.length>0, staleTime:Infinity,retry:false,
    queryFn:()=>api<{date:string|null;measure:string|null;aggregation:number;grain:number;ai:boolean}>("/analytics/forecast/recommend","POST",dataset)
  });
  useEffect(()=>{
    const choice=recommendation.data;
    if(!choice || edited)return;
    setDate(choice.date??"");
    setMeasure(choice.measure??"");
    setAgg(choice.aggregation);
    setGrain(choice.grain);
  },[recommendation.data,edited]);
  const input={...dataset,dateColumn:date||dates[0],measure:agg && measure?measure:null,agg:measure?agg:0,
    grain,horizon,season:season?+season:null,explain};
  const selected=destinations.find(c=>c.id===destination)??destinations.find(c=>c.id===dataset?.connectionId)??destinations[0];
  const targetSchema=schema || (selected?.connectorKey==="sqlserver"?"dbo":"public");
  const pipeline=useMutation({
    mutationFn:()=>api<{id:string;schema:string;table:string}>("/analytics/forecast/pipeline","POST",{
      input,destination:selected?.id,schema:targetSchema
    })
  });
  const run = useMutation({
    mutationFn: () =>
      api<Result>("/analytics/forecast", "POST", input),
  });
  const f = run.data;
  return (
    <>
      <DatasetPicker
        selected={dataset}
        onSelect={(d) => {
          select(d);
          setEdited(false);setAgg(1);setGrain(0);setDestination("");setSchema("");pipeline.reset();
          setDate("");
          setMeasure("");
          run.reset();
        }}
      />
      {recommendation.isFetching && <p role="status">{t("Choosing forecast columns…")}</p>}
      {profile.data && !recommendation.isFetching && <p className="muted">{t(edited?"Custom forecast":recommendation.data?.ai?"AI suggested these settings. You can change them.":"Review the date and row count or choose a measure.")}</p>}
      {profile.error && <p role="alert">{profile.error.message}</p>}
      {profile.data && (
        <form onChange={()=>{setEdited(true);run.reset();pipeline.reset()}}
          className="inline-form"
          onSubmit={(e) => {
            e.preventDefault();
            run.mutate();
          }}
        >
          <ColumnField
            label="Date"
            value={date || dates[0] || ""}
            values={dates}
            optional={false}
            onChange={setDate}
          />
          <ColumnField
            label="Measure"
            values={measures}
            value={measure}
            onChange={v=>{setMeasure(v);setAgg(v?1:0)}}
          />
          <EnumField
            label="Aggregation"
            values={menu.data?.aggregations ?? []}
            value={measure ? agg : 0}
            onChange={setAgg}
          />
          <EnumField
            label="Time grain"
            values={menu.data?.grains ?? []}
            value={grain}
            onChange={setGrain}
          />
          <label>
            {t("Horizon")}
            <input
              type="number"
              min={1}
              max={365}
              value={horizon}
              onChange={(e) => setHorizon(+e.target.value)}
            />
          </label>
          <label>
            {t("Season length")}
            <input
              type="number"
              min={2}
              placeholder={t("Automatic")}
              value={season}
              onChange={(e) => setSeason(e.target.value)}
            />
          </label>
          <label>
            <input
              type="checkbox"
              checked={explain}
              onChange={(e) => setExplain(e.target.checked)}
            />
            {t("AI explanation")}
          </label>
          <button
            className="btn primary"
            disabled={run.isPending || recommendation.isFetching || !dates.length}
          >
            {t("Forecast")}
          </button>
        </form>
      )}
      {run.error && <p role="alert">{run.error.message}</p>}
      {f && (
        <section className="surface">
          <h2>{f.method}</h2>
          <details>
            <summary>{t("Save forecast to a warehouse")}</summary>
            {dataset?.path.toLowerCase().includes("dx_stage_")?<p role="alert">{t("Select the published warehouse view instead of a temporary staging table.")}</p>:
             !selected?<p role="alert">{t("Add a SQL Server or PostgreSQL destination first.")}</p>:
             pipeline.data?<p role="status">{t("Draft saved.")} {pipeline.data.schema}.{pipeline.data.table} · <a href={"/pipelines/"+pipeline.data.id}>{t("Open pipeline to deploy and run")}</a></p>:
             <div className="inline-form">
               <label>{t("Destination")}<select value={selected.id} onChange={e=>{setDestination(e.target.value);setSchema("")}}>
                 {destinations.map(c=><option key={c.id} value={c.id}>{c.name}</option>)}
               </select></label>
               <label>{t("Schema")}<input value={targetSchema} onChange={e=>setSchema(e.target.value)}/></label>
               <button type="button" disabled={pipeline.isPending} onClick={()=>pipeline.mutate()}>{t("Create forecast pipeline")}</button>
               <small>{t("Each run replaces only the dedicated forecast table. Source records stay unchanged.")}</small>
             </div>}
            {pipeline.error && <p role="alert">{pipeline.error.message}</p>}
          </details>
          <p>{f.note}</p>
          <ComputedPlot
            label={t("Forecast")}
            option={{
              tooltip: { trigger: "axis" },
              legend: {},
              xAxis: {
                type: "category",
                data: [...f.history, ...f.forecast].map((p) =>
                  p.period.slice(0, 10),
                ),
              },
              yAxis: { type: "value", scale: true },
              series: [
                {
                  name: t("History"),
                  type: "line",
                  data: f.history.map((p) => p.value),
                },
                ...(["value", "low", "high"] as const).map((k) => ({
                  name: t(k === "value" ? "Forecast" : k),
                  type: "line",
                  data: [
                    ...f.history.map(() => null),
                    ...f.forecast.map((p) => p[k]),
                  ],
                })),
              ],
            }}
          />
          <DataTable
            columns={["Period", "Prediction", "Low", "High"]}
            rows={f.forecast.map((p) => [
              p.period.slice(0, 10),
              p.value,
              p.low,
              p.high,
            ])}
          />
          <h3>
            {t("Backtests")} · {f.holdout}
          </h3>
          <DataTable
            columns={["Method", "MAE", "RMSE", "MAPE"]}
            rows={f.backtests.map((b) => [b.label, b.mae, b.rmse, b.mape])}
          />
          {f.explanation?.text && <p>{f.explanation.text}</p>}
          <button
            className="btn"
            onClick={() =>
              download(
                "forecast.csv",
                [
                  "period,value,low,high",
                  ...f.forecast.map((p) =>
                    [p.period, p.value, p.low, p.high].join(","),
                  ),
                ].join("\r\n"),
              )
            }
          >
            {t("Download CSV")}
          </button>
        </section>
      )}
    </>
  );
}
function Registry() {
  const registry = useQuery({
      queryKey: ["prediction-registry"],
      queryFn: () =>
        api<{
          models: Model[];
          stages: string[];
          canDeploy: boolean;
          canEdit: boolean;
          scoreModes: string[];
        }>(modelsUrl),
    }),
    [id, change] = useState(
      new URLSearchParams(location.search).get("model") ?? "",
    );
  const model = registry.data?.models.find((m) => m.id === id);
  return (
    <>
      {registry.error && <p role="alert">{registry.error.message}</p>}
      <label>
        {t("Registered model")}
        <select value={id} onChange={(e) => change(e.target.value)}>
          <option value="">{t("Choose")}</option>
          {registry.data?.models.map((m) => (
            <option value={m.id} key={m.id}>
              {m.name} · v{m.version} · {m.stage}
            </option>
          ))}
        </select>
      </label>
      {model && (
        <RegistryOperations
          model={model}
          canEdit={registry.data!.canEdit}
          canDeploy={registry.data!.canDeploy}
          modes={registry.data!.scoreModes}
        />
      )}
      {model && (
        <Score
          key={model.id}
          model={model}
          stages={registry.data!.stages}
          canDeploy={registry.data!.canDeploy}
          refresh={() => registry.refetch()}
        />
      )}
    </>
  );
}
function Score({
  model,
  stages,
  canDeploy,
  refresh,
}: {
  model: Model;
  stages: string[];
  canDeploy: boolean;
  refresh: () => void;
}) {
  const [data, select] = useState<Dataset>({
      connectionId: model.trainedOn.connectionId,
      path: model.trainedOn.objectPath,
    }),
    [stage, setStage] = useState(model.stage);
  const [row, setRow] = useState(1);
  const explanation = useMutation({
    mutationFn: () =>
      api<{
        prediction: number;
        typical: number;
        label: string;
        method: string;
        contributions: { column: string; value: string; effect: number }[];
      }>(modelsUrl + "/" + model.id + "/explain-row", "POST", {
        ...data,
        row: row - 1,
      }),
  });
  const score = useMutation({
      mutationFn: () =>
        api<{
          rows: number;
          scored: number;
          columns: string[];
          preview: string[][];
          note: string;
          csv: string;
        }>(modelsUrl + "/" + model.id + "/score", "POST", data),
    }),
    update = useMutation({
      mutationFn: () =>
        api(modelsUrl + "/" + model.id + "/stage", "POST", {
          stage: stages.indexOf(stage),
        }),
      onSuccess: refresh,
    });
  return (
    <section className="surface">
      <h2>{model.name}</h2>
      <p>
        {model.algorithm} · {model.task} · {model.target}
      </p>
      <p>{model.watchSummary}</p>
      {canDeploy && (
        <div className="inline-form">
          <ColumnField
            label="Stage"
            value={stage}
            values={stages}
            optional={false}
            onChange={setStage}
          />
          <button
            className="btn"
            disabled={model.stage === stage || update.isPending}
            onClick={() => {
              if (confirm(t("Change model stage?"))) update.mutate();
            }}
          >
            {t("Change stage")}
          </button>
        </div>
      )}
      {update.error && <p role="alert">{update.error.message}</p>}
      <DatasetPicker
        selected={data}
        onSelect={(d) => {
          select(d);
          score.reset();
          explanation.reset();
          setRow(1);
        }}
      />
      <button
        className="btn primary"
        disabled={score.isPending}
        onClick={() => score.mutate()}
      >
        {t("Score dataset")}
      </button>
      {score.error && <p role="alert">{score.error.message}</p>}
      {score.data && (
        <>
          <p>
            {score.data.scored} / {score.data.rows} · {score.data.note}
          </p>
          <DataTable columns={score.data.columns} rows={score.data.preview} />
          <form
            className="inline-form"
            onSubmit={(e) => {
              e.preventDefault();
              explanation.mutate();
            }}
          >
            <label>
              {t("Row number")}
              <input
                type="number"
                min="1"
                max={score.data.rows}
                value={row}
                onChange={(e) => setRow(+e.target.value)}
              />
            </label>
            <button className="btn" disabled={explanation.isPending}>
              {t("Explain prediction")}
            </button>
          </form>
          {explanation.error && <p role="alert">{explanation.error.message}</p>}
          {explanation.data && (
            <>
              <p>
                {explanation.data.method} · {explanation.data.prediction}
              </p>
              <DataTable
                columns={["Feature", "Value", "Contribution"]}
                rows={explanation.data.contributions.map((c) => [
                  c.column,
                  c.value,
                  c.effect,
                ])}
              />
            </>
          )}
          <button
            className="btn"
            onClick={() => download("model-scores.csv", score.data!.csv)}
          >
            {t("Download CSV")}
          </button>
        </>
      )}
    </section>
  );
}
export function Predictions() {
  const [tab, setTab] = useState(
    new URLSearchParams(location.search).has("model")
      ? "Model registry"
      : "Forecast",
  );
  return (
    <>
      <div className="page-head">
        <h1>{t("Predictions")}</h1>
      </div>
      <div className="tabs">
        {["Forecast", "Model registry"].map((n) => (
          <button
            key={n}
            className={tab === n ? "active" : ""}
            onClick={() => setTab(n)}
          >
            {t(n)}
          </button>
        ))}
      </div>
      {tab === "Forecast" ? <Forecast /> : <Registry />}
    </>
  );
}
