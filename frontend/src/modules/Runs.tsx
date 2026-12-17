import { PagedTable } from "../PagedTable";
import { useEffect, useState } from "react";
import {
  ErrorNotice,
  Heading,
  Loading,
  Stats,
  Status,
  trHeaders,
  useScreen,
} from "./OperationUI";
import { t } from "../i18n";

type Run = {
  id: string;
  pipelineId: string;
  pipelineName: string;
  trigger: string;
  version: number;
  requestedBy: string;
  agentName: string;
  queuedAt: string;
  queuedDisplay: string;
  status: string;
  isFinished: boolean;
  attempt: number;
  maxAttempts: number;
  cancelRequested: boolean;
  currentStep: string;
  error: string;
  rowsRead: number;
  rowsWritten: number;
  rowsRejected: number;
  seconds: number | null;
};
export function duration(s: number | null) {
  if (s == null) return "—";
  if (s < 60) return s.toFixed(1) + " s";
  if (s < 3600)
    return (
      Math.floor(s / 60) +
      "m " +
      String(Math.floor(s % 60)).padStart(2, "0") +
      "s"
    );
  return (
    Math.floor(s / 3600) +
    "h " +
    String(Math.floor((s % 3600) / 60)).padStart(2, "0") +
    "m"
  );
}
export function RunsScreen() {
  const pipeline = new URLSearchParams(location.search).get("pipeline");
  const [search, setSearch] = useState(""),
    [debounced, setDebounced] = useState(""),
    [status, setStatus] = useState(
      new URLSearchParams(location.search).get("status") ?? "",
    ),
    [offset, setOffset] = useState(0);
  useEffect(() => {
    const timer = window.setTimeout(() => {
      setDebounced(search);
      setOffset(0);
    }, 200);
    return () => window.clearTimeout(timer);
  }, [search]);
  const params = new URLSearchParams({ offset: String(offset), limit: "100" });
  if (pipeline) params.set("pipeline", pipeline);
  if (status) params.set("status", status);
  if (debounced) params.set("search", debounced);
  const q = useScreen<{
    zone: string;
    statuses: string[];
    items: Run[];
    total: number;
  }>("runs?" + params, (data) =>
    data?.items.some((r) => !r.isFinished) ? 5000 : false,
  );
  const items = q.data?.items ?? [],
    total = q.data?.total ?? 0;
  const today = items.filter(
    (r) => Date.parse(r.queuedAt) > Date.now() - 86400000,
  );
  return (
    <>
      <Heading
        title="Runs"
        subtitle="Every execution with its version, agent, row counts and outcome. Refreshes while runs are active."
      />
      <ErrorNotice error={q.error} />
      {q.data && (
        <Stats
          items={[
            [
              "Queued / running on page",
              items.filter((r) => !r.isFinished).length,
            ],
            [
              "Succeeded today on page",
              today.filter((r) => r.status === "Succeeded").length,
            ],
            [
              "Failed today on page",
              today.filter((r) => r.status === "Failed").length,
            ],
            [
              "Rows written today on page",
              today.reduce((n, r) => n + r.rowsWritten, 0),
            ],
          ]}
        />
      )}
      <section className="panel">
        <div className="toolbar">
          <input
            type="search"
            aria-label={t("Pipeline, agent or requester")}
            placeholder={t("Pipeline, agent or requester")}
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              setOffset(0);
            }}
          />
          <select
            aria-label={t("Status")}
            value={status}
            onChange={(e) => {
              setStatus(e.target.value);
              setOffset(0);
            }}
          >
            <option value="">{t("All statuses")}</option>
            {q.data?.statuses.map((s) => (
              <option key={s} value={s}>
                {t(s)}
              </option>
            ))}
          </select>
          {pipeline && (
            <a href="/runs" className="btn small">
              {t("Clear pipeline filter")}
            </a>
          )}
          <span className="muted small push">
            {total} {t("runs")} · {q.data?.zone}
          </span>
        </div>
        {q.isLoading && <Loading />}
        {q.data && !items.length && (
          <p className="muted">
            {t("No runs yet. Start one from")}{" "}
            <a href="/pipelines">{t("Pipelines")}</a>.
          </p>
        )}
        {items.length > 0 && (
          <div style={{ overflowX: "auto" }}>
            <PagedTable className="data">
              <thead>
                <tr>
                  {trHeaders([
                    "Queued",
                    "Pipeline",
                    "Status",
                    "Step",
                    "Read",
                    "Written",
                    "Rejected",
                    "Duration",
                    "Agent",
                  ])}
                </tr>
              </thead>
              <tbody>
                {items.map((r) => (
                  <tr key={r.id}>
                    <td className="nowrap">
                      <a href={"/runs/" + r.id}>{r.queuedDisplay}</a>
                      <div className="small muted">
                        {r.trigger} · {r.requestedBy}
                      </div>
                    </td>
                    <td>
                      <a href={"/pipelines/" + r.pipelineId}>
                        {r.pipelineName}
                      </a>{" "}
                      <small>v{r.version}</small>
                    </td>
                    <td>
                      <Status value={r.status} />
                      {r.cancelRequested && !r.isFinished && t("cancelling")}
                      {r.maxAttempts > 1 && (
                        <div className="small muted">
                          {t("attempt")} {r.attempt}/{r.maxAttempts}
                        </div>
                      )}
                    </td>
                    <td>{r.isFinished ? r.error : r.currentStep}</td>
                    {[r.rowsRead, r.rowsWritten, r.rowsRejected].map((n, i) => (
                      <td className="right" key={i}>
                        {n.toLocaleString()}
                      </td>
                    ))}
                    <td className="right nowrap">{duration(r.seconds)}</td>
                    <td>{r.agentName}</td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
          </div>
        )}
        {total > 100 && (
          <nav className="actions" aria-label={t("Run history pages")}>
            <button
              className="btn small"
              disabled={offset === 0}
              onClick={() => setOffset(Math.max(0, offset - 100))}
            >
              {t("Previous")}
            </button>
            <span>
              {offset + 1}–{Math.min(offset + 100, total)} / {total}
            </span>
            <button
              className="btn small"
              disabled={offset + 100 >= total}
              onClick={() => setOffset(offset + 100)}
            >
              {t("Next")}
            </button>
          </nav>
        )}
      </section>
    </>
  );
}
