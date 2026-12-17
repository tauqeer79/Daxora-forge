import { PagedTable } from "../PagedTable";
import { ComputedPlot } from "./ChartView";
import { useState, useMemo } from "react";
import { useQuery, useMutation } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import {
  DatasetPicker,
  ColumnField,
  EnumField,
  NumberField,
  MultiColumns,
  DataTable,
  useDatasetMenu,
  download,
  iqBase,
  number,
  type Dataset,
} from "./DataControls";
type Col = {
  name: string;
  kind: string;
  count: number;
  missing: number;
  missingPct: number;
  unparsed: number;
  distinct: number;
  mean: number | null;
  std: number | null;
  min: number | null;
  median: number | null;
  max: number | null;
  outliers: number;
  first?: string;
  last?: string;
  top: { value: string; count: number }[];
};
type View = {
  rows: number;
  sourceRows: number;
  sampled: boolean;
  columns: Col[];
  histograms: Record<string, { from: number; to: number; count: number }[]>;
  correlationNames: string[];
  correlation: (number | null)[][];
};
type Explanation = { text: string; unverifiedNumbers: string[] };
type Point = { period: string; value: number; rows: number };
type Sample = {
  description: string;
  rows: number;
  columns: string[];
  preview: unknown[][];
  csv: string;
};
type Scan = {
  rows: {
    kind: string;
    column: string;
    where: string;
    value: number;
    expected: number;
    score: number;
    explanation: string;
  }[];
  explanation: Explanation | null;
};
type ScanRows = {
  rows: number;
  flagged: number;
  columns: string[];
  settings: string;
  top: {
    row: number;
    score: number;
    values: string[];
    reasons: { column: string; why: string }[];
  }[];
};
type Segments = {
  k: number;
  silhouette: number | null;
  noise: number;
  settings: string;
  algorithm: string;
  profiles: {
    segment: number;
    size: number;
    share: number;
    distinctive: {
      feature: string;
      mean: number;
      overall: number;
      lift: number;
    }[];
  }[];
  tried: { k: number; score: number }[];
  explanation: Explanation | null;
};
export function DataIq() {
  const [dataset, select] = useState<Dataset>();
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t("Data IQ")}</h1>
          <p className="muted">
            {t(
              "Explore curated data: statistics, sampling, anomalies and segments. Every number is computed here; the AI only explains them.",
            )}
          </p>
        </div>
      </div>
      <section className="panel">
        <DatasetPicker selected={dataset} onSelect={select} />
      </section>
      {dataset && (
        <Analysis key={dataset.connectionId + dataset.path} dataset={dataset} />
      )}
    </>
  );
}
function Explain({ result }: { result: Explanation | null | undefined }) {
  return result ? (
    <section className="panel">
      <h3>{t("AI explanation")}</h3>
      <p style={{ whiteSpace: "pre-wrap" }}>{result.text}</p>
      {!!result.unverifiedNumbers.length && (
        <p className="warn-text">
          {t("Unverified numbers")}: {result.unverifiedNumbers.join(", ")}
        </p>
      )}
    </section>
  ) : null;
}
function Analysis({ dataset }: { dataset: Dataset }) {
  const menu = useDatasetMenu(),
    view = useQuery({
      queryKey: ["iq-explore", dataset],
      queryFn: () => api<View>(iqBase + "/explore", "POST", dataset),
    });
  const [tab, setTab] = useState("Explore"),
    [hist, setHist] = useState(""),
    [date, setDate] = useState(""),
    [measure, setMeasure] = useState(""),
    [agg, setAgg] = useState(0),
    [grain, setGrain] = useState(2);
  const [method, setMethod] = useState(0),
    [size, setSize] = useState(1000),
    [seed, setSeed] = useState(42),
    [sampleCol, setCol] = useState(""),
    [descending, sort] = useState(true),
    [from, setFrom] = useState(""),
    [to, setTo] = useState("");
  const [scanMode, mode] = useState("columns"),
    [threshold, setThreshold] = useState(3.5),
    [rowLimit, rowThreshold] = useState(0.6),
    [anomalyDate, setAnomalyDate] = useState(""),
    [anomalyGrain, setAnomalyGrain] = useState(0),
    [features, pick] = useState<string[]>([]),
    [segCols, pickSeg] = useState<string[]>([]),
    [k, setK] = useState(0),
    [algorithm, setAlgo] = useState("KMeans"),
    [page, setPage] = useState(1);
  const summary = useMutation({
    mutationFn: () => api<Explanation>(iqBase + "/explain", "POST", dataset),
  });
  const series = useMutation({
    mutationFn: () =>
      api<{
        points: Point[];
        trend: {
          direction: string;
          slope: number;
          r2: number;
          changePct: number;
        };
      }>(iqBase + "/series", "POST", {
        ...dataset,
        dateColumn: date,
        measure: measure || null,
        agg,
        grain,
      }),
  });
  const sample = useMutation({
    mutationFn: () =>
      api<Sample>(iqBase + "/sample", "POST", {
        ...dataset,
        spec: {
          method,
          size,
          seed,
          column: sampleCol || null,
          descending,
          from: from || null,
          to: to || null,
        },
      }),
  });
  const scan = useMutation({
    mutationFn: (explain: boolean) =>
      api<Scan>(iqBase + "/anomalies", "POST", {
        ...dataset,
        dateColumn: anomalyDate || null,
        grain: anomalyGrain,
        threshold,
        explain,
      }),
  });
  const rows = useMutation({
    mutationFn: () =>
      api<ScanRows>(iqBase + "/row-anomalies", "POST", {
        ...dataset,
        columns: features,
        threshold: rowLimit,
        seed,
      }),
    onSuccess: () => setPage(1),
  });
  const segments = useMutation({
    mutationFn: (explain: boolean) =>
      api<Segments>(iqBase + "/segments", "POST", {
        ...dataset,
        columns: segCols,
        k: k || null,
        algorithm,
        seed,
        explain,
      }),
  });
  if (view.error) return <p role="alert">{view.error.message}</p>;
  if (!view.data || !menu.data)
    return <p role="status">{t("Profiling data…")}</p>;
  const v = view.data,
    cols = v.columns.map((c) => c.name),
    dates = v.columns.filter((c) => c.kind === "Date").map((c) => c.name),
    nums = v.columns.filter((c) => c.kind === "Numeric").map((c) => c.name);
  const bins = v.histograms[hist || nums[0]] ?? [];
  const failure =
    summary.error ??
    series.error ??
    sample.error ??
    scan.error ??
    rows.error ??
    segments.error;
  return (
    <>
      <p className="small muted">
        {dataset.path} · {number(v.rows)} {t("rows in memory")} ·{" "}
        {number(v.columns.length)} {t("columns")}
        {v.sampled && " · " + t("Sampled from") + " " + number(v.sourceRows)}
      </p>
      <nav className="tabs" aria-label={t("Data IQ tools")}>
        {["Explore", "Sampling", "Anomalies", "Segments"].map((x) => (
          <button
            key={x}
            className={"tab " + (x === tab ? "on" : "")}
            onClick={() => setTab(x)}
          >
            {t(x)}
          </button>
        ))}
      </nav>
      {failure && <p role="alert">{failure.message}</p>}
      {tab === "Explore" && (
        <>
          <section className="panel">
            <div className="panel-head">
              <h2>{t("Column profile")}</h2>
              <button
                disabled={summary.isPending}
                onClick={() => summary.mutate()}
              >
                {t("Explain profile")}
              </button>
            </div>
            <div className="table-scroll">
              <PagedTable className="data compact">
                <thead>
                  <tr>
                    {[
                      "Column",
                      "Type",
                      "Missing",
                      "Distinct",
                      "Mean",
                      "Std",
                      "Min",
                      "Median",
                      "Max",
                      "Outliers",
                      "Top values / range",
                    ].map((x) => (
                      <th key={x}>{t(x)}</th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {v.columns.map((c) => (
                    <tr key={c.name}>
                      <td>
                        {c.kind === "Numeric" ? (
                          <button
                            className="btn small ghost"
                            onClick={() => setHist(c.name)}
                          >
                            {c.name}
                          </button>
                        ) : (
                          c.name
                        )}
                      </td>
                      <td>
                        <span className="chip">{t(c.kind)}</span>
                      </td>
                      <td>
                        {number(c.missingPct)}%
                        {c.unparsed
                          ? " · " + c.unparsed + " " + t("unparsed")
                          : ""}
                      </td>
                      {[
                        c.distinct,
                        c.mean,
                        c.std,
                        c.min,
                        c.median,
                        c.max,
                        c.outliers,
                      ].map((n, i) => (
                        <td key={i}>{number(n)}</td>
                      ))}
                      <td>
                        {c.top
                          .map((x) => x.value + " (" + x.count + ")")
                          .join(", ") ||
                          (c.first && c.last
                            ? c.first.slice(0, 10) + " – " + c.last.slice(0, 10)
                            : "")}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            </div>
          </section>
          <Explain result={summary.data} />
          <div className="two-col">
            <section className="panel">
              <h2>{t("Distribution")}</h2>
              <ColumnField
                label="Numeric column"
                values={nums}
                value={hist || nums[0] || ""}
                onChange={setHist}
                optional={false}
              />
              {!!bins.length && (
                <div className="hist">
                  {bins.map((b, i) => (
                    <div
                      key={i}
                      title={
                        number(b.from) + " – " + number(b.to) + ": " + b.count
                      }
                      style={{
                        height:
                          Math.max(
                            1,
                            (100 * b.count) /
                              Math.max(...bins.map((n) => n.count)),
                          ) + "%",
                      }}
                    />
                  ))}
                </div>
              )}
            </section>
            <section className="panel">
              <h2>{t("Correlation")}</h2>
              {v.correlationNames.length > 1 ? (
                <DataTable
                  columns={["", ...v.correlationNames]}
                  rows={v.correlation.map((r, i) => [
                    v.correlationNames[i],
                    ...r,
                  ])}
                />
              ) : (
                <p>{t("Needs two or more numeric columns.")}</p>
              )}
            </section>
          </div>
          <section className="panel">
            <h2>{t("Time series")}</h2>
            <div className="toolbar">
              <ColumnField
                label="Date column"
                values={dates}
                value={date}
                onChange={setDate}
              />
              <ColumnField
                label="Measure"
                values={nums}
                value={measure}
                onChange={setMeasure}
              />
              <EnumField
                label="Aggregation"
                values={menu.data.aggregations}
                value={agg}
                onChange={setAgg}
              />
              <EnumField
                label="Grain"
                values={menu.data.grains}
                value={grain}
                onChange={setGrain}
              />
              <button
                disabled={!date || series.isPending}
                onClick={() => series.mutate()}
              >
                {t("Build series")}
              </button>
            </div>
            {series.data && (
              <>
                <ComputedPlot
                  label={t("Time series")}
                  option={{
                    tooltip: { trigger: "axis" },
                    xAxis: {
                      type: "category",
                      data: series.data.points.map((p) =>
                        p.period.slice(0, 10),
                      ),
                    },
                    yAxis: { type: "value", scale: true },
                    series: [
                      {
                        type: "line",
                        name: measure || t("Rows"),
                        data: series.data.points.map((p) => p.value),
                      },
                    ],
                  }}
                />
                <p>
                  {t("Trend")}: {series.data.trend.direction} · R²{" "}
                  {number(series.data.trend.r2)} ·{" "}
                  {number(series.data.trend.changePct)}%
                </p>
                <DataTable
                  columns={["Period", "Value", "Rows"]}
                  rows={series.data.points.map((p) => [
                    p.period.slice(0, 10),
                    p.value,
                    p.rows,
                  ])}
                />
              </>
            )}
          </section>
        </>
      )}
      {tab === "Sampling" && (
        <section className="panel">
          <h2>{t("Sampling")}</h2>
          <div className="form-grid">
            <EnumField
              label="Method"
              values={menu.data.methods}
              value={method}
              onChange={setMethod}
            />
            <NumberField
              label="Sample size"
              value={size}
              onChange={setSize}
              min={1}
            />
            <NumberField label="Seed" value={seed} onChange={setSeed} />
            {[1, 3, 4, 5].includes(method) && (
              <ColumnField
                label="Column"
                values={method === 4 ? dates : cols}
                value={sampleCol}
                onChange={setCol}
              />
            )}
            {method === 3 && (
              <label className="check">
                <input
                  type="checkbox"
                  checked={descending}
                  onChange={(e) => sort(e.target.checked)}
                />
                {t("Descending")}
              </label>
            )}
            {method === 4 && (
              <>
                <label>
                  {t("From")}
                  <input
                    type="date"
                    value={from}
                    onChange={(e) => setFrom(e.target.value)}
                  />
                </label>
                <label>
                  {t("To")}
                  <input
                    type="date"
                    value={to}
                    onChange={(e) => setTo(e.target.value)}
                  />
                </label>
              </>
            )}
          </div>
          <button
            className="btn primary"
            disabled={sample.isPending}
            onClick={() => sample.mutate()}
          >
            {t("Take sample")}
          </button>
          {sample.data && (
            <>
              <p>
                {sample.data.rows} {t("rows")} · {sample.data.description}
              </p>
              <button onClick={() => download("sample.csv", sample.data!.csv)}>
                {t("Download CSV")}
              </button>
              <DataTable
                columns={sample.data.columns}
                rows={sample.data.preview.slice(0, 50)}
              />
            </>
          )}
        </section>
      )}
      {tab === "Anomalies" && (
        <section className="panel">
          <h2>{t("Anomalies")}</h2>
          <div className="toolbar">
            <button
              className={scanMode === "columns" ? "btn primary" : "btn"}
              onClick={() => mode("columns")}
            >
              {t("Column anomalies")}
            </button>
            <button
              className={scanMode === "rows" ? "btn primary" : "btn"}
              onClick={() => mode("rows")}
            >
              {t("Row anomalies")}
            </button>
          </div>
          {scanMode === "columns" ? (
            <>
              <div className="form-grid">
                <ColumnField
                  label="Date column"
                  values={dates}
                  value={anomalyDate}
                  onChange={setAnomalyDate}
                />
                <EnumField
                  label="Grain"
                  values={menu.data.grains}
                  value={anomalyGrain}
                  onChange={setAnomalyGrain}
                />
                <NumberField
                  label="Threshold"
                  value={threshold}
                  onChange={setThreshold}
                  min={1}
                  step={0.1}
                />
              </div>
              <button
                disabled={scan.isPending}
                onClick={() => scan.mutate(false)}
              >
                {t("Find anomalies")}
              </button>
              {scan.data && (
                <>
                  <p>
                    {scan.data.rows.length} {t("findings")}
                  </p>
                  <DataTable
                    columns={[
                      "Kind",
                      "Column",
                      "Where",
                      "Value",
                      "Expected",
                      "Score",
                      "Explanation",
                    ]}
                    rows={scan.data.rows.map((a) => [
                      a.kind,
                      a.column,
                      a.where,
                      a.value,
                      a.expected,
                      a.score,
                      a.explanation,
                    ])}
                  />
                  <button
                    disabled={scan.isPending}
                    onClick={() => scan.mutate(true)}
                  >
                    {t("Explain anomalies")}
                  </button>
                  <Explain result={scan.data.explanation} />
                </>
              )}
            </>
          ) : (
            <>
              <MultiColumns names={cols} selected={features} set={pick} />
              <NumberField
                label="Threshold"
                value={rowLimit}
                onChange={rowThreshold}
                min={0}
                max={1}
                step={0.01}
              />
              <NumberField label="Seed" value={seed} onChange={setSeed} />
              <button disabled={rows.isPending} onClick={() => rows.mutate()}>
                {t("Find row anomalies")}
              </button>
              {rows.data && (
                <>
                  <p>
                    {rows.data.flagged} / {rows.data.rows} ·{" "}
                    {rows.data.settings}
                  </p>
                  <DataTable
                    columns={["Row", "Score", "Reasons", ...rows.data.columns]}
                    rows={rows.data.top
                      .slice((page - 1) * 25, page * 25)
                      .map((r) => [
                        r.row,
                        r.score,
                        r.reasons
                          .map((a) => a.column + ": " + a.why)
                          .join(", "),
                        ...r.values,
                      ])}
                  />
                  <button
                    disabled={page === 1}
                    onClick={() => setPage(page - 1)}
                  >
                    {t("Previous")}
                  </button>
                  <button
                    disabled={page * 25 >= rows.data.top.length}
                    onClick={() => setPage(page + 1)}
                  >
                    {t("Next")}
                  </button>
                </>
              )}
            </>
          )}
        </section>
      )}
      {tab === "Segments" && (
        <section className="panel">
          <h2>{t("Segments")}</h2>
          <MultiColumns names={cols} selected={segCols} set={pickSeg} />
          <div className="form-grid">
            <ColumnField
              label="Algorithm"
              values={menu.data.algorithms}
              value={algorithm}
              onChange={setAlgo}
              optional={false}
            />
            <NumberField
              label="Clusters (0 = automatic)"
              value={k}
              onChange={setK}
              min={0}
            />
            <NumberField label="Seed" value={seed} onChange={setSeed} />
          </div>
          <button
            disabled={segments.isPending}
            onClick={() => segments.mutate(false)}
          >
            {t("Find segments")}
          </button>
          {segments.data && (
            <>
              <p>
                {segments.data.algorithm} · {segments.data.k} {t("segments")} ·{" "}
                {t("Silhouette")} {number(segments.data.silhouette)} ·{" "}
                {t("Noise")} {segments.data.noise}
              </p>
              <p className="muted">{segments.data.settings}</p>
              <DataTable
                columns={["Segment", "Size", "Share", "Distinctive features"]}
                rows={segments.data.profiles.map((p) => [
                  p.segment,
                  p.size,
                  number(100 * p.share) + "%",
                  p.distinctive
                    .map(
                      (x) =>
                        x.feature +
                        " " +
                        number(x.mean) +
                        " / " +
                        number(x.overall),
                    )
                    .join(", "),
                ])}
              />
              {segments.data.tried.length > 0 && (
                <DataTable
                  columns={["Candidate K", "Silhouette"]}
                  rows={segments.data.tried.map((x) => [x.k, x.score])}
                />
              )}
              <button
                disabled={segments.isPending}
                onClick={() => segments.mutate(true)}
              >
                {t("Explain segments")}
              </button>
              <Explain result={segments.data.explanation} />
            </>
          )}
        </section>
      )}
    </>
  );
}
