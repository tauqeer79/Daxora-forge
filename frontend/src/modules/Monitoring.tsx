import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { Activity, Bell, Clock, Play, Server } from "lucide-react";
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
import { duration } from "./Runs";

type Attention = {
  level: string;
  area: string;
  title: string;
  link: string;
  action: string;
  detail: string;
  at: string;
};
function AttentionRow({ item: i }: { item: Attention }) {
  return (
    <div className="fix-row">
      <div>
        <span className="chip">{t(i.area)}</span> <b>{t(i.title)}</b>{" "}
        {i.at !== "—" && <small className="muted"> · {i.at}</small>}
        <div className="small">{i.detail}</div>
      </div>
      <a
        className={"btn small " + (i.action === "Fix it" ? "primary" : "")}
        href={i.link}
      >
        {t(i.action)}
      </a>
    </div>
  );
}
export function AttentionScreen() {
  const q = useScreen<Attention[]>("attention");
  const tips = useScreen<
    {
      area: string;
      title: string;
      evidence: string;
      link: string;
      action: string;
    }[]
  >("recommendations");
  return (
    <>
      <Heading
        title="Needs attention"
        subtitle="Everything that needs a person, in one list, each with where to act. The same list goes out in the daily summary email."
      >
        <button
          className="btn"
          disabled={q.isFetching || tips.isFetching}
          onClick={() => {
            void q.refetch();
            void tips.refetch();
          }}
        >
          ↻ {t("Refresh")}
        </button>
      </Heading>
      <ErrorNotice error={q.error} />
      <details
        className="panel fold"
        id="recommendations"
        open={!!tips.data?.length}
      >
        <summary>
          <h2 style={{ display: "inline" }}>
            {t("Recommendations")} <small>{tips.data?.length}</small>
          </h2>
        </summary>
        <p className="small muted">
          {t(
            "Improvements backed by measurements: each item opens where the change is reviewed, previewed and applied.",
          )}
        </p>
        <ErrorNotice error={tips.error} />
        {tips.isLoading && <Loading />}
        {tips.data?.length === 0 && <p>{t("No recommendations right now.")}</p>}
        {[...new Set(tips.data?.map((i) => i.area))].map((a) => (
          <div key={a}>
            <h3>{t(a)}</h3>
            {tips.data
              ?.filter((i) => i.area === a)
              .map((i, n) => (
                <div className="fix-row" key={n}>
                  <div>
                    <b>{i.title}</b>
                    <div className="small">{i.evidence}</div>
                  </div>
                  <a className="btn small" href={i.link}>
                    {t(i.action)}
                  </a>
                </div>
              ))}
          </div>
        ))}
      </details>
      {q.isLoading && <Loading />}
      {q.data?.length === 0 && (
        <div className="empty-state">
          <h3>{t("All good")}</h3>
          <p>
            {t(
              "No failed runs, stale tables, waiting approvals or unreviewed drift.",
            )}
          </p>
        </div>
      )}
      {[...new Set(q.data?.map((i) => i.level))].map((k) => (
        <section className="panel" key={k}>
          <h2>
            {t(
              k === "Problem"
                ? "Needs fixing"
                : k === "Waiting"
                  ? "Waiting for someone"
                  : "For information",
            )}{" "}
            <small>{q.data?.filter((i) => i.level === k).length}</small>
          </h2>
          {q.data
            ?.filter((i) => i.level === k)
            .map((i, n) => (
              <AttentionRow key={n} item={i} />
            ))}
        </section>
      ))}
    </>
  );
}
type Hub = {
  running: number;
  runsToday: number;
  failedToday: number;
  succeeded7d: number;
  finished7d: number;
  rowsWritten7d: number;
  pipelines: number;
  agentsOnline: number;
  agentsRegistered: number;
  problems: number;
  waiting: number;
  total: number;
  attention: Attention[];
  recent: {
    id: string;
    pipelineName: string;
    trigger: string;
    version: number;
    queued: string;
    status: string;
  }[];
};
export function MonitorHubScreen() {
  const q = useScreen<Hub>("monitor");
  const d = q.data;
  return (
    <>
      <Heading
        title="Operations"
        subtitle="Runs, failures, freshness and what needs a person, in one place. Open a tab above for the detail."
      >
        <button
          className="btn"
          disabled={q.isFetching}
          onClick={() => void q.refetch()}
        >
          ↻ {t("Refresh")}
        </button>
      </Heading>
      <ErrorNotice error={q.error} />
      {q.isLoading && <Loading />}
      {d && (
        <>
          <div className="kpis five">
            {[
              {
                href: "/runs?status=Running",
                label: "Running now",
                value: d.running,
                note: d.runsToday + " " + t("runs today"),
                icon: Play,
              },
              {
                href: "/runs?status=Failed",
                label: "Failed, 24 hours",
                value: d.failedToday,
                note:
                  d.succeeded7d +
                  " / " +
                  d.finished7d +
                  " " +
                  t("finished runs"),
                icon: Activity,
                warning: d.failedToday > 0,
              },
              {
                href: "/attention",
                label: "Needs attention",
                value: d.total,
                note:
                  d.problems +
                  " " +
                  t("to fix") +
                  " · " +
                  d.waiting +
                  " " +
                  t("waiting"),
                icon: Bell,
                warning: d.problems > 0,
              },
              {
                href: "/freshness",
                label: "Rows written, 7 days",
                value: d.rowsWritten7d,
                note: d.pipelines + " " + t("pipelines"),
                icon: Clock,
              },
              {
                href: "/diagnostics",
                label: "Runtime agents",
                value: d.agentsOnline + " / " + d.agentsRegistered,
                note: t("online / registered"),
                icon: Server,
                warning: d.agentsRegistered > 0 && d.agentsOnline === 0,
              },
            ].map(({ href, label, value, note, icon: Icon, warning }) => (
              <a
                key={href}
                className={"kpi kpi-i" + (warning ? " kpi-bad" : "")}
                href={href}
              >
                <Icon size={20} aria-hidden="true" />
                <span>{t(label)}</span>
                <b>{value.toLocaleString(document.documentElement.lang)}</b>
                <small>{note}</small>
              </a>
            ))}
          </div>
          <div className="two-col">
            <section className="panel">
              <div className="panel-head">
                <h2>{t("Needs attention")}</h2>
                <a href="/attention">{t("All")}</a>
              </div>
              {!d.attention.length ? (
                <p>{t("Nothing needs a person right now.")}</p>
              ) : (
                d.attention.map((i, n) => <AttentionRow key={n} item={i} />)
              )}
            </section>
            <section className="panel">
              <div className="panel-head">
                <h2>{t("Latest runs")}</h2>
                <a href="/runs">{t("All")}</a>
              </div>
              {!d.recent.length ? (
                <p>{t("No runs yet.")}</p>
              ) : (
                d.recent.map((r) => (
                  <div className="fix-row" key={r.id}>
                    <a href={"/runs/" + r.id}>
                      <b>{r.pipelineName}</b>
                      <small>
                        {" "}
                        · v{r.version} · {r.trigger} · {r.queued}
                      </small>
                    </a>
                    <Status value={r.status} />
                  </div>
                ))
              )}
            </section>
          </div>
        </>
      )}
    </>
  );
}
type Health = {
  id: string;
  name: string;
  projectId: string | null;
  deployedVersion: number | null;
  runs: number;
  succeeded: number;
  failed: number;
  successRate: number | null;
  average: number | null;
  longest: number | null;
  lastStatus: string | null;
  lastId: string | null;
  lastQueued: string | null;
  last: string;
  next: string;
  scheduled: boolean;
};
type Board = {
  queuedWaitingForAgent: number;
  projects: { id: string; name: string }[];
  scheduler: {
    isHealthy: boolean;
    standby: boolean;
    lastError: string;
    lastTick: string;
  };
  active: {
    id: string;
    pipelineName: string;
    trigger: string;
    version: number;
    status: string;
    rowsRead: number;
    rowsWritten: number;
    currentStep: string;
    agentName: string;
    elapsed: number;
    retryAt: string | null;
  }[];
  agents: {
    id: string;
    name: string;
    host: string;
    version: string;
    isOnline: boolean;
    lastSeen: string;
    current: string | null;
  }[];
  upcoming: {
    id: string;
    pipelineName: string;
    description: string;
    next: string;
  }[];
  health: Health[];
  failures: {
    id: string;
    pipelineName: string;
    version: number;
    trigger: string;
    attempt: number;
    maxAttempts: number;
    at: string;
    error: string;
  }[];
};
function Choices({
  label,
  value,
  choices,
  change,
}: {
  label: string;
  value: string;
  choices: Record<string, string>;
  change: (s: string) => void;
}) {
  return (
    <select
      aria-label={t(label)}
      value={value}
      onChange={(e) => change(e.target.value)}
    >
      {Object.entries(choices).map(([k, v]) => (
        <option key={k} value={k}>
          {t(v)}
        </option>
      ))}
    </select>
  );
}
export function MonitoringScreen() {
  const [days, period] = useState("7"),
    [search, find] = useState(""),
    [filter, show] = useState(""),
    [sort, order] = useState(""),
    [project, scope] = useState(""),
    [page, move] = useState(1),
    [size, resize] = useState(50);
  const q = useScreen<Board>("monitoring?days=" + days, () => 10000),
    d = q.data;
  let health = (d?.health ?? []).filter(
    (h) =>
      h.name.toLocaleLowerCase().includes(search.trim().toLocaleLowerCase()) &&
      (!project ||
        h.projectId === project ||
        (project === "none" && !h.projectId)) &&
      (!filter ||
        (filter === "problems"
          ? h.failed > 0 ||
            (h.successRate ?? 100) < 100 ||
            h.lastStatus === "Failed"
          : filter === "never"
            ? h.runs === 0
            : filter === "undeployed"
              ? !h.deployedVersion
              : filter === "scheduled"
                ? h.scheduled
                : true)),
  );
  if (filter === "slow")
    health = health
      .sort((a, b) => (b.average ?? 0) - (a.average ?? 0))
      .slice(0, 20);
  health.sort((a, b) =>
    sort === "name"
      ? a.name.localeCompare(b.name)
      : sort === "runs"
        ? b.runs - a.runs
        : sort === "avg"
          ? (b.average ?? 0) - (a.average ?? 0)
          : sort === "last"
            ? (b.lastQueued ?? "").localeCompare(a.lastQueued ?? "")
            : Number(b.lastStatus === "Failed") -
                Number(a.lastStatus === "Failed") ||
              (a.successRate ?? 101) - (b.successRate ?? 101) ||
              a.name.localeCompare(b.name),
  );
  const pages = Math.max(1, Math.ceil(health.length / size)),
    current = Math.min(page, pages);
  return (
    <>
      <Heading
        title="Monitoring"
        subtitle="Live view of runs, agents, schedules and pipeline health."
      >
        <Choices
          label="Period"
          value={days}
          choices={{ 1: "Last 24 hours", 7: "Last 7 days", 30: "Last 30 days" }}
          change={(x) => {
            period(x);
            move(1);
          }}
        />
      </Heading>
      <ErrorNotice error={q.error} />
      {q.isLoading && <Loading />}
      {d && (
        <>
          <Stats
            items={[
              [
                "Running now",
                d.active.filter((r) => r.status === "Running").length,
              ],
              [
                "Agents online",
                d.agents.filter((a) => a.isOnline).length +
                  " / " +
                  d.agents.length,
              ],
              [
                "Scheduler",
                t(
                  d.scheduler.isHealthy
                    ? d.scheduler.standby
                      ? "Standby"
                      : "Running"
                    : "Stopped",
                ),
              ],
              ["Runs in period", d.health.reduce((n, h) => n + h.runs, 0)],
              ["Upcoming (next)", d.upcoming[0]?.next ?? "—"],
            ]}
          />
          <p className="small muted">
            {d.active.filter((r) => r.status === "Queued").length} {t("queued")}{" "}
            · {d.queuedWaitingForAgent} {t("waiting for an agent")} ·{" "}
            {t("Last scheduler check")} {d.scheduler.lastTick} ·{" "}
            {d.health.reduce((n, h) => n + h.failed, 0)} {t("failed")}
          </p>
          {d.scheduler.lastError && (
            <div className="notice bad">{d.scheduler.lastError}</div>
          )}
          <section className="panel">
            <h2>{t("Active runs")}</h2>
            {!d.active.length ? (
              <p>{t("Nothing is queued or running.")}</p>
            ) : (
              <PagedTable className="data">
                <thead>
                  <tr>
                    {trHeaders([
                      "Pipeline",
                      "Status",
                      "Step",
                      "Read",
                      "Written",
                      "Elapsed",
                      "Agent",
                    ])}
                  </tr>
                </thead>
                <tbody>
                  {d.active.map((r) => (
                    <tr key={r.id}>
                      <td>
                        <a href={"/runs/" + r.id}>{r.pipelineName}</a>{" "}
                        <small>
                          v{r.version} · {r.trigger}
                        </small>
                      </td>
                      <td>
                        <Status value={r.status} />
                        {r.retryAt && (
                          <small>
                            {t("retry at")} {r.retryAt}
                          </small>
                        )}
                      </td>
                      <td>{r.currentStep}</td>
                      <td>{r.rowsRead}</td>
                      <td>{r.rowsWritten}</td>
                      <td>{duration(r.elapsed)}</td>
                      <td>{r.agentName || t("waiting")}</td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            )}
          </section>
          <div className="two-col">
            <section className="panel">
              <h2>{t("Runtime agents")}</h2>
              {!d.agents.length ? (
                <p>
                  {t("No agents registered.")}{" "}
                  <a href="/admin/runtime">{t("Runtime Settings")}</a>
                </p>
              ) : (
                <ul className="run-list">
                  {d.agents.map((a) => (
                    <li key={a.id}>
                      <span
                        className={"dot dot-" + (a.isOnline ? "ok" : "bad")}
                      />
                      <span>
                        <b>{a.name}</b>{" "}
                        <small>
                          {a.host} · v{a.version}
                        </small>
                        <div>
                          {a.current ?? (a.isOnline ? t("Idle") : a.lastSeen)}
                        </div>
                      </span>
                      <Status value={a.isOnline ? "Online" : "Offline"} />
                    </li>
                  ))}
                </ul>
              )}
            </section>
            <section className="panel">
              <div className="panel-head">
                <h2>{t("Upcoming scheduled runs")}</h2>
                <a href="/schedules">{t("Schedules")}</a>
              </div>
              {!d.upcoming.length ? (
                <p>{t("No active schedules.")}</p>
              ) : (
                <ul className="run-list">
                  {d.upcoming.map((s) => (
                    <li key={s.id}>
                      <div>
                        <b>{s.pipelineName}</b>
                        <div className="small">{s.description}</div>
                      </div>
                      <small>{s.next}</small>
                    </li>
                  ))}
                </ul>
              )}
            </section>
          </div>
          <section className="panel">
            <h2>{t("Pipeline health")}</h2>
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
              <Choices
                label="Show"
                value={filter}
                change={(v) => {
                  show(v);
                  move(1);
                }}
                choices={{
                  "": "All pipelines",
                  problems: "Problems (failed or below 100%)",
                  never: "No runs in this period",
                  undeployed: "Not deployed",
                  scheduled: "Scheduled",
                  slow: "Slowest 20",
                }}
              />
              {!!d.projects.length && (
                <select
                  aria-label={t("Project")}
                  value={project}
                  onChange={(e) => {
                    scope(e.target.value);
                    move(1);
                  }}
                >
                  <option value="">{t("All projects")}</option>
                  {d.projects.map((p) => (
                    <option value={p.id} key={p.id}>
                      {p.name}
                    </option>
                  ))}
                  <option value="none">{t("No project")}</option>
                </select>
              )}
              <Choices
                label="Sort"
                value={sort}
                choices={{
                  "": "Most urgent first",
                  name: "Pipeline name",
                  runs: "Most runs",
                  avg: "Longest average",
                  last: "Latest run",
                }}
                change={(v) => {
                  order(v);
                  move(1);
                }}
              />
              <span>
                {health.length} / {d.health.length}
              </span>
            </div>
            <div className="table-wrap">
              <PagedTable className="data">
                <thead>
                  <tr>
                    {trHeaders([
                      "Pipeline",
                      "Deployed",
                      "Last run",
                      "Runs",
                      "Success",
                      "Average",
                      "Longest",
                      "Next scheduled",
                    ])}
                  </tr>
                </thead>
                <tbody>
                  {health
                    .slice((current - 1) * size, current * size)
                    .map((h) => (
                      <tr key={h.id}>
                        <td>
                          <a href={"/pipelines/" + h.id}>{h.name}</a>
                          <small>
                            {d.projects.find((p) => p.id === h.projectId)?.name}
                          </small>
                        </td>
                        <td>
                          {h.deployedVersion ? "v" + h.deployedVersion : "—"}
                        </td>
                        <td>
                          {h.lastId && (
                            <a href={"/runs/" + h.lastId}>
                              <Status value={h.lastStatus ?? ""} /> {h.last}
                            </a>
                          )}
                        </td>
                        <td>
                          <a href={"/runs?pipeline=" + h.id}>{h.runs}</a>
                        </td>
                        <td>
                          {h.successRate === null
                            ? "—"
                            : h.successRate.toFixed(1) +
                              "% (" +
                              h.succeeded +
                              "/" +
                              (h.succeeded + h.failed) +
                              ")"}
                        </td>
                        <td>{duration(h.average)}</td>
                        <td>{duration(h.longest)}</td>
                        <td>{h.next}</td>
                      </tr>
                    ))}
                </tbody>
              </PagedTable>
            </div>
            <div className="actions">
              <button
                className="btn small"
                disabled={current <= 1}
                onClick={() => move(current - 1)}
              >
                {t("Previous")}
              </button>
              <span>
                {current} / {pages}
              </span>
              <button
                className="btn small"
                disabled={current >= pages}
                onClick={() => move(current + 1)}
              >
                {t("Next")}
              </button>
              <select
                aria-label={t("Rows per page")}
                value={size}
                onChange={(e) => {
                  resize(+e.target.value);
                  move(1);
                }}
              >
                {[25, 50, 100].map((v) => (
                  <option key={v}>{v}</option>
                ))}
              </select>
            </div>
          </section>
          {!!d.failures.length && (
            <section className="panel">
              <h2>{t("Recent failures")}</h2>
              <ul className="run-list">
                {d.failures.map((r) => (
                  <li key={r.id}>
                    <a href={"/runs/" + r.id}>
                      <b>{r.pipelineName}</b>
                      <small>
                        {" "}
                        v{r.version} · {r.trigger} · {r.at} · {r.attempt}/
                        {r.maxAttempts}
                      </small>
                    </a>
                    <span className="small bad-text">{r.error}</span>
                  </li>
                ))}
              </ul>
            </section>
          )}
        </>
      )}
    </>
  );
}
