import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation } from "@tanstack/react-query";
import {
  ErrorNotice,
  Heading,
  Loading,
  Stats,
  Status,
  ops,
  trHeaders,
  useAction,
  useScreen,
} from "./OperationUI";
import { duration } from "./Runs";
import { t } from "../i18n";

type Fix = {
  id: string;
  title: string;
  explanation: string;
  change: string;
  link: string | null;
  canApply: boolean;
};
type Metrics = {
  totalSeconds: number;
  executionLocation: string;
  stages: {
    name: string;
    kind: string;
    location: string;
    rowsIn: number;
    rowsOut: number;
    rowsRejected: number;
    seconds: number;
    heldRows: number;
    note: string;
  }[];
  summary: string[];
  bytesReadEstimate: number;
  bytesWrittenEstimate: number;
  agentPeakMemoryMb: number;
  agentProcessors: number;
  agentMemoryMb: number;
  batchSize: number;
  batches: number;
};
type Detail = {
  id: string;
  pipelineId: string;
  pipelineName: string;
  version: number;
  trigger: string;
  requestedBy: string;
  queued: string;
  zone: string;
  status: string;
  isFinished: boolean;
  cancelRequested: boolean;
  currentStep: string;
  rowsRead: number;
  rowsWritten: number;
  rowsRejected: number;
  rowsInserted: number;
  rowsUpdated: number;
  seconds: number | null;
  error: string;
  agentName: string;
  attempt: number;
  maxAttempts: number;
  retryOfRunId: string | null;
  startsAfter: string | null;
  watermarkColumn: string | null;
  watermarkFrom: string | null;
  watermarkTo: string | null;
  started: string;
  ended: string;
  canRun: boolean;
  canEdit: boolean;
  explanation: {
    tone: string;
    head: string;
    points: { tone: string; text: string }[];
  };
  fixes: Fix[];
  reconciliation: string[] | null;
  reconcilePassed: boolean | null;
  qualityScore: number | null;
  drift: { breaking: boolean; text: string }[];
  quality: {
    name: string;
    kind: string;
    severity: string;
    checked: number;
    failed: number;
    failedPercent: number;
    passed: boolean;
    detail: string;
    samples: string[];
  }[];
  metrics: Metrics | null;
  log: { at: string; level: string; message: string }[];
};
function MetricsPanel({ m }: { m: Metrics }) {
  return (
    <section className="panel">
      <div className="panel-head">
        <h2>
          {t("Execution plan")}{" "}
          <small className="muted">{t("measured by the agent")}</small>
        </h2>
        <span>
          {duration(m.totalSeconds)} · {m.executionLocation}
        </span>
      </div>
      <ul className="plan-summary">
        {m.summary.map((v, i) => (
          <li key={i}>{v}</li>
        ))}
      </ul>
      <div className="table-wrap">
        <PagedTable className="data plan">
          <thead>
            <tr>
              {trHeaders([
                "Stage",
                "Where",
                "Rows in",
                "Rows out",
                "Time",
                "Held in memory",
                "Note",
              ])}
            </tr>
          </thead>
          <tbody>
            {m.stages.map((s, i) => (
              <tr key={i} className={s.kind === "Failed" ? "bad-text" : ""}>
                <td>
                  {s.name} <span className="chip">{s.kind}</span>
                </td>
                <td>{s.location}</td>
                <td>
                  {["Prepare", "Commit"].includes(s.kind)
                    ? ""
                    : s.rowsIn.toLocaleString()}
                </td>
                <td>
                  {s.kind === "Prepare" ? "" : s.rowsOut.toLocaleString()}{" "}
                  {s.rowsRejected > 0 &&
                    "(" + s.rowsRejected + " " + t("rejected") + ")"}
                </td>
                <td>{duration(s.seconds)}</td>
                <td>
                  {s.heldRows > 0
                    ? s.heldRows.toLocaleString() + " " + t("rows")
                    : ""}
                </td>
                <td>{s.note}</td>
              </tr>
            ))}
          </tbody>
        </PagedTable>
      </div>
      <dl className="status-list">
        <dt>{t("Data read")}</dt>
        <dd>≈ {m.bytesReadEstimate.toLocaleString()} B</dd>
        {m.bytesWrittenEstimate > 0 && (
          <>
            <dt>{t("Data written")}</dt>
            <dd>≈ {m.bytesWrittenEstimate.toLocaleString()} B</dd>
          </>
        )}
        <dt>{t("Agent memory")}</dt>
        <dd>
          {m.agentPeakMemoryMb} MB {t("peak")} · {m.agentProcessors}{" "}
          {t("CPU cores")} · {m.agentMemoryMb} MB {t("available")}
        </dd>
        {m.batchSize > 0 && m.executionLocation === "Agent" && (
          <>
            <dt>{t("Batches")}</dt>
            <dd>
              {m.batches} × {m.batchSize}
            </dd>
          </>
        )}
      </dl>
      <p className="small muted">
        {t(
          "Times are measured on the agent. Reading, the steps and writing run at the same time, so their times overlap and add up to more than the run.",
        )}
      </p>
    </section>
  );
}
export function RunDetailScreen({ id }: { id: string }) {
  const q = useScreen<Detail>("runs/" + id, (d) =>
    d && !d.isFinished ? 2000 : false,
  );
  const cancel = useAction();
  const retry = useMutation({
    mutationFn: () => ops<{ id: string }>("runs/" + id + "/retry", "POST"),
    onSuccess: (r) => location.assign("/runs/" + r.id),
  });
  const preview = useMutation({
    mutationFn: (fix: string) =>
      ops<{ columns: string[]; rows: unknown[][]; masked: string[] }>(
        "runs/" + id + "/fix-preview",
        "POST",
        { fix },
      ),
    gcTime: 0,
  });
  const [info, report] = useState("");
  const apply = useMutation({
    mutationFn: (fix: string) =>
      ops<{ message: string; runId: string | null }>(
        "runs/" + id + "/fix",
        "POST",
        { fix },
      ),
    onSuccess: (r) => {
      if (r.runId) location.assign("/runs/" + r.runId);
      else {
        report(r.message);
        void q.refetch();
      }
    },
  });
  const r = q.data;
  if (!r) return q.error ? <ErrorNotice error={q.error} /> : <Loading />;
  return (
    <>
      <Heading
        title={r.pipelineName + " · " + t("run")}
        subtitle={
          "v" +
          r.version +
          " · " +
          r.trigger +
          " · " +
          r.requestedBy +
          " · " +
          r.queued +
          " " +
          r.zone
        }
      >
        <a className="btn" href={"/pipelines/" + r.pipelineId}>
          {t("Open pipeline")}
        </a>
        {r.canRun && ["Failed", "Cancelled"].includes(r.status) && (
          <button
            className="btn"
            disabled={retry.isPending}
            onClick={() => retry.mutate()}
          >
            {t("Retry")}
          </button>
        )}
        {r.canRun && !r.isFinished && (
          <button
            className="btn danger"
            disabled={cancel.isPending || r.cancelRequested}
            onClick={() => cancel.mutate({ path: "runs/" + id + "/cancel" })}
          >
            {t(r.cancelRequested ? "Cancelling…" : "Cancel run")}
          </button>
        )}
      </Heading>
      <ErrorNotice
        error={q.error ?? cancel.error ?? retry.error ?? apply.error}
      />
      {info && <p role="status">{info}</p>}
      <section
        className={"panel explain explain-" + r.explanation.tone.toLowerCase()}
      >
        <h2>{t("What happened")}</h2>
        <p className="explain-head">{r.explanation.head}</p>
        <ul>
          {r.explanation.points.map((p, i) => (
            <li key={i} className={"tone-" + p.tone.toLowerCase()}>
              {p.text}
            </li>
          ))}
        </ul>
        <p className="small muted">
          {t(
            "Worked out from this run’s numbers, its log and the pipeline’s recent runs (no AI).",
          )}
        </p>
      </section>
      {!!r.fixes.length && (
        <section className="panel fix-panel">
          <h2>{t("Suggested fixes")}</h2>
          <p>{t("Applying saves a new version, deploys it and re-runs")}</p>
          {r.fixes.map((f) => (
            <div key={f.id}>
              <div className="fix-row">
                <div>
                  <b>{f.title}</b>
                  <div>{f.explanation}</div>
                  <small>{f.change}</small>
                </div>
                {f.canApply ? (
                  <div className="actions">
                    <button
                      className="btn small"
                      disabled={
                        !r.canEdit || preview.isPending || apply.isPending
                      }
                      onClick={() => preview.mutate(f.id)}
                    >
                      {t("Preview")}
                    </button>
                    <button
                      className="btn small primary"
                      disabled={
                        !r.canEdit || preview.isPending || apply.isPending
                      }
                      onClick={() => apply.mutate(f.id)}
                    >
                      {t("Apply & re-run")}
                    </button>
                  </div>
                ) : (
                  f.link && (
                    <a className="btn small" href={f.link}>
                      {t("Open")}
                    </a>
                  )
                )}
              </div>
              {preview.variables === f.id && (
                <div className="fix-preview">
                  <ErrorNotice error={preview.error} />
                  {preview.isPending && <Loading />}
                  {preview.data && (
                    <>
                      <p>
                        {preview.data.rows.length} {t("preview rows")}
                      </p>
                      <div className="table-wrap">
                        <PagedTable className="data compact">
                          <thead>
                            <tr>
                              {preview.data.columns.map((c, i) => (
                                <th key={i}>{c}</th>
                              ))}
                            </tr>
                          </thead>
                          <tbody>
                            {preview.data.rows.map((row, i) => (
                              <tr key={i}>
                                {row.map((v, j) => (
                                  <td key={j}>
                                    {v == null ? "NULL" : String(v)}
                                  </td>
                                ))}
                              </tr>
                            ))}
                          </tbody>
                        </PagedTable>
                      </div>
                    </>
                  )}
                </div>
              )}
            </div>
          ))}
        </section>
      )}
      {r.status === "Queued" &&
        new URLSearchParams(location.search).get("noagent") === "1" && (
          <div className="notice bad">
            {t("No Runtime agent is online, so this run waits in the queue.")}{" "}
            <a href="/admin/runtime">{t("Runtime Settings")}</a>
          </div>
        )}
      <Stats
        items={[
          ["Status", t(r.status)],
          ["Rows read", r.rowsRead],
          ["Rows written", r.rowsWritten],
          ["Rows rejected", r.rowsRejected],
          ["Duration", duration(r.seconds)],
        ]}
      />
      {!r.isFinished && r.currentStep && <p>{r.currentStep}</p>}
      {(r.rowsUpdated > 0 ||
        (r.rowsInserted > 0 && r.rowsInserted !== r.rowsWritten)) && (
        <p>
          {r.rowsInserted} {t("inserted")} · {r.rowsUpdated} {t("updated")}
        </p>
      )}
      {r.error && <div className="notice bad">{r.error}</div>}
      <section className="panel">
        <h2>{t("Execution")}</h2>
        <dl className="status-list">
          <dt>{t("Run ID")}</dt>
          <dd className="mono">{id}</dd>
          <dt>{t("Agent")}</dt>
          <dd>{r.agentName || t("not yet assigned")}</dd>
          <dt>{t("Attempt")}</dt>
          <dd>
            {r.attempt} / {r.maxAttempts}{" "}
            {r.retryOfRunId && (
              <a href={"/runs/" + r.retryOfRunId}>
                {t("retry of")} {r.retryOfRunId.slice(0, 8)}
              </a>
            )}{" "}
            {r.startsAfter && t("starts after") + " " + r.startsAfter}
          </dd>
          {r.watermarkColumn && (
            <>
              <dt>{t("Watermark")}</dt>
              <dd>
                {r.watermarkColumn}: {r.watermarkFrom ?? t("none")} →{" "}
                {r.watermarkTo ?? (r.isFinished ? t("unchanged") : "…")}
              </dd>
            </>
          )}
          <dt>{t("Started")}</dt>
          <dd>{r.started}</dd>
          <dt>{t("Ended")}</dt>
          <dd>{r.ended}</dd>
        </dl>
      </section>
      {r.metrics ? (
        <MetricsPanel m={r.metrics} />
      ) : (
        r.isFinished &&
        r.status !== "Cancelled" &&
        r.started !== "—" && (
          <p className="muted">
            {t("No agent stage metrics recorded for this run.")}
          </p>
        )
      )}
      {!!r.drift.length && (
        <section className="panel">
          <div className="panel-head">
            <h2>{t("Source schema changes")}</h2>
            <a href="/schema-drift">{t("Schema Drift")}</a>
          </div>
          <ul>
            {r.drift.map((d, i) => (
              <li key={i} className={d.breaking ? "bad-text" : ""}>
                {d.text}
              </li>
            ))}
          </ul>
        </section>
      )}
      {!!r.reconciliation?.length && (
        <section className="panel">
          <h2>
            {t("Reconciliation")}{" "}
            <span className={"pill " + (r.reconcilePassed ? "ok" : "bad")}>
              {t(r.reconcilePassed ? "Matched" : "Difference found")}
            </span>
          </h2>
          <p className="small muted">
            {t("Destination measured before the load and again before commit")}
          </p>
          <ul>
            {r.reconciliation.map((line, i) => (
              <li
                key={i}
                className={line.includes("MISMATCH") ? "bad-text" : ""}
              >
                {line}
              </li>
            ))}
          </ul>
        </section>
      )}
      {!!r.quality.length && (
        <section className="panel">
          <div className="panel-head">
            <h2>
              {t("Data quality")} <small>{r.qualityScore ?? "—"}%</small>
            </h2>
            <a href="/data-quality">{t("Data Quality")}</a>
          </div>
          <PagedTable className="data">
            <thead>
              <tr>
                {trHeaders([
                  "Rule",
                  "Severity",
                  "Checked",
                  "Failed",
                  "Result",
                  "Detail",
                ])}
              </tr>
            </thead>
            <tbody>
              {r.quality.map((q, i) => (
                <tr key={i}>
                  <td>
                    {q.name} <small>{q.kind}</small>
                  </td>
                  <td>{q.severity}</td>
                  <td>{q.checked.toLocaleString()}</td>
                  <td>
                    {q.failed.toLocaleString()} (
                    {q.failedPercent.toLocaleString()}%)
                  </td>
                  <td>
                    <Status
                      value={
                        q.passed
                          ? "Passed"
                          : q.severity === "Fail"
                            ? "Failed"
                            : q.severity === "Reject"
                              ? "Rows rejected"
                              : q.severity === "Quarantine"
                                ? "Rows quarantined"
                                : "Warning"
                      }
                    />
                  </td>
                  <td>
                    {q.detail}
                    <div className="small muted">{q.samples.join(" · ")}</div>
                  </td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
        </section>
      )}
      <section className="panel">
        <h2>
          {t("Log")}{" "}
          <small>
            {r.log.length} {t("entries")}
          </small>
        </h2>
        <PagedTable className="data log">
          <tbody>
            {r.log.map((e, i) => (
              <tr key={i} className={"log-" + e.level.toLowerCase()}>
                <td className="mono">{e.at}</td>
                <td>{e.level}</td>
                <td>{e.message}</td>
              </tr>
            ))}
          </tbody>
        </PagedTable>
      </section>
    </>
  );
}
