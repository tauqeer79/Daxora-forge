import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  Stats,
  Status,
  ops,
  trHeaders,
  useScreen,
} from "./OperationUI";

type FreshRow = {
  pipelineId: string;
  pipeline: string;
  destination: string;
  target: string | null;
  lastSuccessAt: string | null;
  lastSuccess: string;
  lastSuccessRunId: string | null;
  lastRowsWritten: number;
  ago: string | null;
  lastReconcilePassed: boolean | null;
  lastStatus: string | null;
  lastRunId: string | null;
  state: string;
  note: string;
};
const labels: Record<string, string> = {
  Stale: "Stale",
  Due: "Due soon",
  Never: "Never loaded",
  Fresh: "Fresh",
  NoTarget: "No target",
};
export function FreshnessScreen() {
  const q = useScreen<{ canRun: boolean; items: FreshRow[] }>(
    "freshness",
    () => 60000,
  );
  const [search, find] = useState(""),
    [state, filter] = useState(""),
    [sort, order] = useState(""),
    [page, move] = useState(1),
    [size, resize] = useState(50);
  const run = useMutation({
    mutationFn: (id: string) =>
      ops<{ id: string; warning: string | null }>(
        "pipelines/" + id + "/run",
        "POST",
      ),
    onSuccess: (r) =>
      location.assign("/runs/" + r.id + (r.warning ? "?noagent=1" : "")),
  });
  const rows = q.data?.items ?? [];
  const shown = rows.filter(
    (r) =>
      (!state ||
        (state === "problems"
          ? ["Stale", "Due"].includes(r.state)
          : r.state === state)) &&
      [r.pipeline, r.destination].some((v) =>
        v.toLocaleLowerCase().includes(search.trim().toLocaleLowerCase()),
      ),
  );
  const urgency = Object.keys(labels);
  shown.sort((a, b) =>
    sort === "name"
      ? a.destination.localeCompare(b.destination)
      : (sort === "old"
          ? 0
          : urgency.indexOf(a.state) - urgency.indexOf(b.state)) ||
        (a.lastSuccessAt ?? "").localeCompare(b.lastSuccessAt ?? ""),
  );
  const pages = Math.max(1, Math.ceil(shown.length / size)),
    current = Math.min(page, pages);
  return (
    <>
      <Heading
        title="Data freshness"
        subtitle="Is every destination table up to date? Each pipeline's last successful load against its freshness target. Set the target in the pipeline under Load policy."
      >
        <button
          className="btn"
          disabled={q.isFetching}
          onClick={() => void q.refetch()}
        >
          ↻ {t("Refresh")}
        </button>
      </Heading>
      <ErrorNotice error={q.error ?? run.error} />
      {q.isLoading && <Loading />}
      {q.data && (
        <>
          <Stats
            items={Object.entries(labels).map(([key, title]) => [
              title,
              rows.filter((r) => r.state === key).length,
            ])}
          />
          <section className="panel">
            {rows.length === 0 ? (
              <div className="empty-state">
                <h3>{t("No pipelines yet")}</h3>
                <p>
                  {t(
                    "Create a pipeline, give it a freshness target, and it appears here.",
                  )}
                </p>
              </div>
            ) : (
              <>
                <div className="toolbar">
                  <input
                    type="search"
                    aria-label={t("Search table or pipeline")}
                    placeholder={t("Search table or pipeline")}
                    value={search}
                    onChange={(e) => {
                      find(e.target.value);
                      move(1);
                    }}
                  />
                  <select
                    aria-label={t("Status")}
                    value={state}
                    onChange={(e) => {
                      filter(e.target.value);
                      move(1);
                    }}
                  >
                    {Object.entries({
                      "": "All",
                      problems: "Stale or due soon",
                      ...labels,
                    }).map(([k, v]) => (
                      <option value={k} key={k}>
                        {t(v)}
                      </option>
                    ))}
                  </select>
                  <select
                    aria-label={t("Sort")}
                    value={sort}
                    onChange={(e) => order(e.target.value)}
                  >
                    {Object.entries({
                      "": "Most urgent first",
                      old: "Oldest load first",
                      name: "Destination",
                    }).map(([k, v]) => (
                      <option key={k} value={k}>
                        {t(v)}
                      </option>
                    ))}
                  </select>
                  <span className="small muted">
                    {shown.length} / {rows.length}
                  </span>
                </div>
                <div className="table-wrap">
                  <PagedTable className="data">
                    <thead>
                      <tr>
                        {trHeaders([
                          "",
                          "Destination",
                          "Pipeline",
                          "Target",
                          "Last successful load",
                          "Rows",
                          "Reconciled",
                          "Status",
                          "Actions",
                        ])}
                      </tr>
                    </thead>
                    <tbody>
                      {shown
                        .slice((current - 1) * size, current * size)
                        .map((r) => (
                          <tr
                            key={r.pipelineId}
                            className={"fresh-" + r.state.toLowerCase()}
                          >
                            <td>
                              <span
                                className={
                                  "dot dot-" +
                                  ({
                                    Stale: "bad",
                                    Never: "bad",
                                    Due: "warn",
                                    Fresh: "ok",
                                  }[r.state] ?? "muted")
                                }
                              />
                            </td>
                            <td className="mono small">{r.destination}</td>
                            <td>
                              <a href={"/pipelines/" + r.pipelineId}>
                                {r.pipeline}
                              </a>
                            </td>
                            <td>{r.target ? "every " + r.target : "—"}</td>
                            <td>
                              {r.lastSuccessAt ? (
                                <>
                                  <a href={"/runs/" + r.lastSuccessRunId}>
                                    {r.lastSuccess}
                                  </a>
                                  <div className="small muted">
                                    {r.ago} {t("ago")}
                                  </div>
                                </>
                              ) : (
                                t("never")
                              )}
                            </td>
                            <td>
                              {r.lastSuccessAt
                                ? r.lastRowsWritten.toLocaleString()
                                : "—"}
                            </td>
                            <td>
                              {r.lastReconcilePassed === null
                                ? "—"
                                : r.lastReconcilePassed
                                  ? "✓ " + t("matched")
                                  : "⚠ " + t("difference")}
                            </td>
                            <td>
                              <Status value={labels[r.state]} />
                              <div>{r.note}</div>
                              {r.lastStatus === "Failed" && r.lastRunId && (
                                <a href={"/runs/" + r.lastRunId}>
                                  {t("open last run")}
                                </a>
                              )}
                            </td>
                            <td>
                              {q.data.canRun && (
                                <button
                                  className="btn small primary"
                                  disabled={run.isPending}
                                  onClick={() => run.mutate(r.pipelineId)}
                                >
                                  {t("Run")}
                                </button>
                              )}{" "}
                              <a
                                className="btn small"
                                href={
                                  "/pipelines/" + r.pipelineId + "#load-policy"
                                }
                              >
                                {t(r.target ? "Change target" : "Set target")}
                              </a>
                              {r.lastRunId && (
                                <a
                                  className="btn small ghost"
                                  href={"/runs/" + r.lastRunId}
                                >
                                  {t("Last run")}
                                </a>
                              )}
                            </td>
                          </tr>
                        ))}
                    </tbody>
                  </PagedTable>
                </div>
                <div className="actions">
                  <button
                    className="btn"
                    disabled={current === 1}
                    onClick={() => move(current - 1)}
                  >
                    {t("Previous")}
                  </button>
                  <span>
                    {current} / {pages}
                  </span>
                  <button
                    className="btn"
                    disabled={current >= pages}
                    onClick={() => move(current + 1)}
                  >
                    {t("Next")}
                  </button>
                  <label>
                    {t("Rows per page")}
                    <select
                      value={size}
                      onChange={(e) => {
                        resize(+e.target.value);
                        move(1);
                      }}
                    >
                      {[25, 50, 100].map((n) => (
                        <option key={n}>{n}</option>
                      ))}
                    </select>
                  </label>
                </div>
              </>
            )}
          </section>
        </>
      )}
    </>
  );
}
type NotificationPage = {
  zone: string;
  isAdministrator: boolean;
  kinds: string[];
  policy: {
    isConfigured: boolean;
    recipients: string;
    notifyOnFailure: boolean;
    notifyOnSuccess: boolean;
    notifyAfterRetries: number;
    notifyOnRuntimeOffline: boolean;
  };
  items: {
    at: string;
    kind: string;
    subject: string;
    runId: string | null;
    recipients: string;
    sent: boolean;
    error: string;
  }[];
};
export function NotificationsScreen() {
  const q = useScreen<NotificationPage>("notifications");
  const [kind, filter] = useState(""),
    [failed, onlyFailed] = useState(false);
  const d = q.data,
    s = d?.policy;
  const items =
    d?.items.filter(
      (n) => (!kind || n.kind === kind) && (!failed || !n.sent),
    ) ?? [];
  return (
    <>
      <Heading
        title="Notifications"
        subtitle="Every alert the platform tried to send, and whether the mail server accepted it."
      />
      <ErrorNotice error={q.error} />
      {q.isLoading && <Loading />}
      {d && s && (
        <>
          <section className="panel">
            <h2>{t("What sends an alert")}</h2>
            {!s.isConfigured ? (
              <div className="notice warn">
                {t("SMTP is not configured, so no alerts are sent.")}{" "}
                {d.isAdministrator ? (
                  <a href="/admin/email">{t("Configure Email Settings")}</a>
                ) : (
                  t("Ask an administrator to configure Email Settings.")
                )}
              </div>
            ) : (
              <>
                <dl className="status-list">
                  <dt>{t("Recipients")}</dt>
                  <dd>
                    {s.recipients || t("none set")}{" "}
                    <small>
                      {t("plus each pipeline's own alert recipients")}
                    </small>
                  </dd>
                  <dt>{t("Failed runs")}</dt>
                  <dd>
                    {s.notifyOnFailure
                      ? s.notifyAfterRetries > 0
                        ? t("On, also after") +
                          " " +
                          s.notifyAfterRetries +
                          " " +
                          t("retries")
                        : t("On, when retries are used up")
                      : t("Off")}
                  </dd>
                  <dt>{t("Successful runs")}</dt>
                  <dd>{t(s.notifyOnSuccess ? "On" : "Off")}</dd>
                  <dt>{t("Agent offline")}</dt>
                  <dd>
                    {t(
                      s.notifyOnRuntimeOffline
                        ? "On, after 3 minutes without contact"
                        : "Off",
                    )}
                  </dd>
                </dl>
                {d.isAdministrator && (
                  <a className="btn small" href="/admin/email">
                    {t("Change in Email Settings")}
                  </a>
                )}
              </>
            )}
          </section>
          <section className="panel">
            <div className="toolbar">
              <select
                aria-label={t("Kind")}
                value={kind}
                onChange={(e) => filter(e.target.value)}
              >
                <option value="">{t("All kinds")}</option>
                {d.kinds.map((k) => (
                  <option key={k} value={k}>
                    {t(k)}
                  </option>
                ))}
              </select>
              <label className="check">
                <input
                  type="checkbox"
                  checked={failed}
                  onChange={(e) => onlyFailed(e.target.checked)}
                />
                {t("Not sent only")}
              </label>
              <span className="small muted">
                {items.length} {t("alerts")} · {d.zone}
              </span>
            </div>
            {!items.length ? (
              <p>{t("No alerts yet.")}</p>
            ) : (
              <PagedTable className="data">
                <thead>
                  <tr>
                    {trHeaders(["When", "Kind", "Subject", "To", "Result"])}
                  </tr>
                </thead>
                <tbody>
                  {items.map((n, i) => (
                    <tr key={i}>
                      <td>{n.at}</td>
                      <td>
                        <span className="chip">{n.kind}</span>
                      </td>
                      <td>
                        {n.subject}{" "}
                        {n.runId && <a href={"/runs/" + n.runId}>{t("run")}</a>}
                      </td>
                      <td>{n.recipients}</td>
                      <td>
                        <Status value={n.sent ? "Sent" : "Not sent"} />
                        {!n.sent && (
                          <div className="bad-text small">{n.error}</div>
                        )}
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
