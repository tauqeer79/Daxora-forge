import { PagedTable } from "../PagedTable";
import { Fragment, useState } from "react";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  Stats,
  Status,
  trHeaders,
  useScreen,
} from "./OperationUI";

type Row = {
  id: string;
  name: string;
  rules: number;
  breachedRuns30d: number;
  checkedRuns30d: number;
  last: null | {
    id: string;
    qualityScore: number | null;
    at: string;
    breaches: { name: string; detail: string; severity: string }[];
  };
  trend: { runId: string; score: number; at: string }[];
};
type History = {
  id: string;
  version: number;
  status: string;
  qualityScore: number | null;
  at: string;
  results: {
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
};
export function PageControls({
  page,
  pages,
  size,
  onPage,
  onSize,
}: {
  page: number;
  pages: number;
  size: number;
  onPage: (n: number) => void;
  onSize: (n: number) => void;
}) {
  return (
    <div className="actions">
      <button
        className="btn small"
        disabled={page <= 1}
        onClick={() => onPage(page - 1)}
      >
        {t("Previous")}
      </button>
      <span>
        {page} / {pages}
      </span>
      <button
        className="btn small"
        disabled={page >= pages}
        onClick={() => onPage(page + 1)}
      >
        {t("Next")}
      </button>
      <select
        aria-label={t("Rows per page")}
        value={size}
        onChange={(e) => {
          onSize(+e.target.value);
          onPage(1);
        }}
      >
        {[25, 50, 100, 200].map((n) => (
          <option key={n}>{n}</option>
        ))}
      </select>
    </div>
  );
}
function QualityHistory({ id }: { id: string }) {
  const q = useScreen<History[]>("quality/" + id + "/history");
  if (!q.data) return q.error ? <ErrorNotice error={q.error} /> : <Loading />;
  return !q.data.length ? (
    <p className="small muted">{t("No checked runs yet.")}</p>
  ) : (
    q.data.map((h, i) => (
      <details key={h.id} open={i === 0}>
        <summary>
          <a href={"/runs/" + h.id}>{h.at}</a> · v{h.version} · {t(h.status)} ·{" "}
          {t("score")} {h.qualityScore ?? "—"}%
        </summary>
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
            {h.results.map((r, n) => (
              <tr key={n}>
                <td>
                  {r.name} <small>{r.kind}</small>
                </td>
                <td>{r.severity}</td>
                <td>{r.checked.toLocaleString()}</td>
                <td>
                  {r.failed.toLocaleString()} (
                  {r.failedPercent.toLocaleString()}%)
                </td>
                <td>
                  <Status
                    value={
                      r.passed
                        ? "Passed"
                        : r.severity === "Fail"
                          ? "Failed"
                          : r.severity === "Reject"
                            ? "Rows rejected"
                            : r.severity === "Quarantine"
                              ? "Rows quarantined"
                              : "Warning"
                    }
                  />
                </td>
                <td>
                  {r.detail}
                  <div className="small muted">{r.samples.join(" · ")}</div>
                </td>
              </tr>
            ))}
          </tbody>
        </PagedTable>
      </details>
    ))
  );
}
export function QualityScreen() {
  const q = useScreen<Row[]>("quality"),
    [search, find] = useState(""),
    [filter, show] = useState(""),
    [opened, open] = useState(""),
    [page, move] = useState(1),
    [size, resize] = useState(25);
  const all = q.data ?? [],
    latest = all.filter((r) => r.last),
    term = search.trim().toLocaleLowerCase();
  const filtered = all
    .filter(
      (r) =>
        r.name.toLocaleLowerCase().includes(term) &&
        (!filter ||
          (filter === "breach"
            ? (r.last?.qualityScore ?? 100) < 100
            : filter === "norules"
              ? r.rules === 0
              : !r.last)),
    )
    .sort(
      (a, b) =>
        (a.last?.qualityScore ?? 101) - (b.last?.qualityScore ?? 101) ||
        a.name.localeCompare(b.name),
    );
  const pages = Math.max(1, Math.ceil(filtered.length / size)),
    current = Math.min(page, pages);
  return (
    <>
      <Heading
        title="Data Quality"
        subtitle="Rules each pipeline checks on the rows it writes, the score of every run, and what failed. Rules are edited in the pipeline designer (section 5)."
      />
      <ErrorNotice error={q.error} />
      {q.isLoading && <Loading />}
      {q.data && (
        <>
          <Stats
            items={[
              ["Pipelines with rules", all.filter((r) => r.rules > 0).length],
              [
                "Average latest score",
                latest.length
                  ? (
                      latest.reduce(
                        (n, r) => n + (r.last?.qualityScore ?? 0),
                        0,
                      ) / latest.length
                    ).toFixed(0) + "%"
                  : "—",
              ],
              [
                "Breached now",
                latest.filter((r) => r.last?.breaches.length).length,
              ],
              [
                "Runs with a breach, 30 days",
                all.reduce((n, r) => n + r.breachedRuns30d, 0),
              ],
            ]}
          />
          <p className="muted small">
            {all.reduce((n, r) => n + r.rules, 0)} {t("active rules")} ·{" "}
            {latest.length} {t("checked pipelines")} ·{" "}
            {all.reduce((n, r) => n + r.checkedRuns30d, 0)}{" "}
            {t("checked runs in 30 days")}
          </p>
          <section className="panel">
            {!all.length ? (
              <p>
                {t(
                  "No pipeline has quality rules yet. Open a pipeline and add rules in section 5; every run then reports a score here.",
                )}
              </p>
            ) : (
              <>
                <div className="toolbar">
                  <input
                    type="search"
                    aria-label={t("Search pipelines")}
                    placeholder={t("Search pipelines")}
                    value={search}
                    onChange={(e) => {
                      find(e.target.value);
                      move(1);
                    }}
                  />
                  <select
                    aria-label={t("Status")}
                    value={filter}
                    onChange={(e) => {
                      show(e.target.value);
                      move(1);
                    }}
                  >
                    {Object.entries({
                      "": "All pipelines",
                      breach: "Latest score below 100%",
                      norules: "No rules",
                      never: "Never checked",
                    }).map(([k, v]) => (
                      <option key={k} value={k}>
                        {t(v)}
                      </option>
                    ))}
                  </select>
                  <span className="small muted">
                    {filtered.length} / {all.length}
                  </span>
                </div>
                <div className="table-wrap">
                  <PagedTable className="data">
                    <thead>
                      <tr>
                        {trHeaders([
                          "Pipeline",
                          "Rules",
                          "Latest score",
                          "Trend",
                          "Breaches",
                          "",
                        ])}
                      </tr>
                    </thead>
                    <tbody>
                      {filtered
                        .slice((current - 1) * size, current * size)
                        .map((r) => (
                          <Fragment key={r.id}>
                            <tr>
                              <td>
                                <a href={"/pipelines/" + r.id}>{r.name}</a>
                              </td>
                              <td>{r.rules}</td>
                              <td>
                                {r.last?.qualityScore != null ? (
                                  <>
                                    <b>{r.last.qualityScore.toFixed(0)}%</b>{" "}
                                    <small>{r.last.at}</small>
                                  </>
                                ) : (
                                  t("Not run since rules were added")
                                )}
                              </td>
                              <td>
                                <div
                                  className="spark"
                                  title={t(
                                    "Quality score per run, oldest to newest",
                                  )}
                                >
                                  {r.trend.map((p) => (
                                    <a
                                      key={p.runId}
                                      href={"/runs/" + p.runId}
                                      title={p.at + ": " + p.score + "%"}
                                      aria-label={p.at + ": " + p.score + "%"}
                                      className={
                                        p.score >= 100
                                          ? "s-ok"
                                          : p.score >= 80
                                            ? "s-warn"
                                            : "s-bad"
                                      }
                                      style={{
                                        height: Math.max(6, p.score) + "%",
                                      }}
                                    />
                                  ))}
                                </div>
                              </td>
                              <td>
                                {r.last?.breaches.map((b, i) => (
                                  <div key={i}>
                                    <span
                                      className={
                                        b.severity === "Fail"
                                          ? "bad-text"
                                          : "warn-text"
                                      }
                                    >
                                      {b.name}
                                    </span>{" "}
                                    <small>{b.detail}</small>
                                  </div>
                                ))}
                              </td>
                              <td>
                                <button
                                  className="btn small ghost"
                                  aria-expanded={opened === r.id}
                                  onClick={() =>
                                    open(opened === r.id ? "" : r.id)
                                  }
                                >
                                  {t("History")}
                                </button>
                              </td>
                            </tr>
                            {opened === r.id && (
                              <tr>
                                <td colSpan={6}>
                                  <QualityHistory id={r.id} />
                                </td>
                              </tr>
                            )}
                          </Fragment>
                        ))}
                    </tbody>
                  </PagedTable>
                </div>
                <PageControls
                  page={current}
                  pages={pages}
                  size={size}
                  onPage={move}
                  onSize={resize}
                />
              </>
            )}
          </section>
        </>
      )}
    </>
  );
}
type CostReport = {
  days: number;
  totalAgentHours: number;
  totalRuns: number;
  failedRuns: number;
  failedAgentHours: number;
  rowsRead: number;
  minutesByHour: number[];
  queueByHour: number[];
  timeZone: string;
  tips: { pipeline: string; pipelineId: string; text: string }[];
  pipelines: {
    pipelineId: string;
    name: string;
    kind: string;
    runs: number;
    failed: number;
    agentMinutes: number;
    avgMinutes: number;
    rowsRead: number;
    rowsWritten: number;
    sharePercent: number;
    queueMinutes: number;
    loadMode: string;
  }[];
};
export function CostScreen() {
  const [days, setDays] = useState(30);
  const q = useScreen<CostReport>("cost?days=" + days);
  const d = q.data;
  const mins = (m: number) =>
    m < 1
      ? Math.round(m * 60) + " s"
      : m < 120
        ? m.toFixed(1) + " min"
        : (m / 60).toFixed(1) + " h";
  return (
    <>
      <Heading
        title="Cost & capacity"
        subtitle="Where agent time goes: the heaviest pipelines, the busiest hours of the day, wasted failed runs, and what to change. Worked out from run history."
      >
        <select
          aria-label={t("Period")}
          value={days}
          onChange={(e) => setDays(+e.target.value)}
        >
          {[7, 30, 90].map((n) => (
            <option key={n} value={n}>
              {t("Last " + n + " days")}
            </option>
          ))}
        </select>
      </Heading>
      <ErrorNotice error={q.error} />
      {q.isLoading && <Loading />}
      {d && (
        <>
          <Stats
            items={[
              ["agent hours", d.totalAgentHours.toFixed(1)],
              ["runs", d.totalRuns],
              [
                "hours on failed runs",
                d.failedAgentHours.toFixed(1) + " (" + d.failedRuns + ")",
              ],
              ["rows read", d.rowsRead],
            ]}
          />
          {!!d.tips.length && (
            <section className="panel">
              <h2>{t("Suggestions")}</h2>
              <ul className="cost-tips">
                {d.tips.map((v, i) => (
                  <li key={i}>
                    {v.pipelineId !==
                      "00000000-0000-0000-0000-000000000000" && (
                      <a href={"/pipelines/" + v.pipelineId}>{v.pipeline} · </a>
                    )}
                    {v.text}
                  </li>
                ))}
              </ul>
            </section>
          )}
          <section className="panel">
            <h2>
              {t("Busy hours")} ({d.timeZone})
            </h2>
            <p className="small muted">
              {t(
                "Agent minutes in each hour of the day over the period. Hatched: minutes runs waited in the queue for a free agent.",
              )}
            </p>
            <div className="cost-hours">
              {d.minutesByHour.map((m, h) => {
                const max = Math.max(1, ...d.minutesByHour, ...d.queueByHour);
                return (
                  <div
                    className="cost-hour"
                    key={h}
                    title={
                      String(h).padStart(2, "0") +
                      ":00 · " +
                      m.toFixed(0) +
                      " min running, " +
                      d.queueByHour[h].toFixed(0) +
                      " min waiting"
                    }
                  >
                    <span
                      className="run"
                      style={{ height: (m / max) * 100 + "%" }}
                    />
                    <span
                      className="queue"
                      style={{ height: (d.queueByHour[h] / max) * 100 + "%" }}
                    />
                    <small>{h}</small>
                  </div>
                );
              })}
            </div>
          </section>
          <section className="panel">
            <h2>{t("Pipelines by agent time")}</h2>
            {!d.pipelines.length ? (
              <p>{t("No runs in this period.")}</p>
            ) : (
              <PagedTable className="data">
                <thead>
                  <tr>
                    {trHeaders([
                      "Pipeline",
                      "Kind",
                      "Load mode",
                      "Runs",
                      "Failed",
                      "Agent time",
                      "Average",
                      "Rows read",
                      "Share",
                    ])}
                  </tr>
                </thead>
                <tbody>
                  {d.pipelines.map((p) => (
                    <tr key={p.pipelineId}>
                      <td>
                        <a href={"/pipelines/" + p.pipelineId}>{p.name}</a>
                      </td>
                      <td>{p.kind}</td>
                      <td>{p.loadMode}</td>
                      <td>{p.runs}</td>
                      <td>{p.failed}</td>
                      <td>{mins(p.agentMinutes)}</td>
                      <td>{mins(p.avgMinutes)}</td>
                      <td>{p.rowsRead.toLocaleString()}</td>
                      <td>
                        <div className="cost-share">
                          <span
                            style={{ width: Math.max(1, p.sharePercent) + "%" }}
                          />
                          <small>{p.sharePercent.toFixed(1)}%</small>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            )}
          </section>
        </>
      )}
    </>
  );
}
