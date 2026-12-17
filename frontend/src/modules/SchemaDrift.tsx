import { PagedTable } from "../PagedTable";
import { Fragment, useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import {
  ErrorNotice,
  Heading,
  Loading,
  ops,
  trHeaders,
  useScreen,
} from "./OperationUI";
import { t } from "../i18n";

type Change = {
  kind: string;
  column: string;
  expected: string;
  actual: string;
  mapped: boolean;
  key: boolean;
  breaking: boolean;
};
type Event = {
  id: string;
  pipelineId: string;
  pipelineName: string;
  version: number;
  runId: string | null;
  connectionName: string;
  objectPath: string;
  stoppedRun: boolean;
  acknowledged: boolean;
  acknowledgedBy: string;
  acknowledgedAt: string;
  note: string;
  detectedBy: string;
  occurrences: number;
  last: string;
  lastSeenAt: string;
  changes: Change[];
};
const breaking = (e: Event) =>
  e.stoppedRun || e.changes.some((c) => c.breaking);
type Check = {
  id: string;
  name: string;
  error: string | null;
  changes: string[];
  wouldStop: boolean;
};
export function DriftScreen() {
  const [reviewed, include] = useState(false),
    [search, find] = useState(""),
    [kind, filter] = useState(""),
    [expanded, setExpanded] = useState<string[]>([]),
    [notes, setNotes] = useState<Record<string, string>>({});
  const [page, move] = useState(1),
    [size, resize] = useState(50),
    [message, report] = useState("");
  const client = useQueryClient();
  const q = useScreen<{ canAck: boolean; canCheck: boolean; items: Event[] }>(
    "drift?reviewed=" + reviewed,
  );
  const reload = () => client.invalidateQueries({ queryKey: ["operations"] });
  const checks = useMutation({
    mutationFn: () => ops<Check[]>("drift/check", "POST"),
    onSuccess: reload,
  });
  const ack = useMutation({
    mutationFn: async (inputs: { id: string; note: string }[]) => {
      let completed = 0;
      try {
        for (const input of inputs) {
          await ops("drift/" + input.id + "/acknowledge", "POST", {
            note: input.note,
          });
          completed++;
        }
      } finally {
        report(t("Acknowledged") + " " + completed + " / " + inputs.length);
        await reload();
      }
    },
  });
  const term = search.trim().toLocaleLowerCase();
  const shown = (q.data?.items ?? [])
    .filter(
      (e) =>
        (!kind || (kind === "breaking") === breaking(e)) &&
        [e.pipelineName, e.objectPath, ...e.changes.map((c) => c.column)].some(
          (s) => s.toLocaleLowerCase().includes(term),
        ),
    )
    .sort(
      (a, b) =>
        Number(breaking(b)) - Number(breaking(a)) ||
        b.lastSeenAt.localeCompare(a.lastSeenAt),
    );
  const pending = shown.filter((e) => !e.acknowledged && !breaking(e));
  const pages = Math.max(1, Math.ceil(shown.length / size)),
    current = Math.min(page, pages);
  return (
    <>
      <Heading
        title="Schema Drift"
        subtitle="Source columns that were added, removed or changed type since a pipeline was compiled. Found by every run before it reads rows, or by a check from here."
      >
        {q.data?.canCheck && (
          <button
            className="btn"
            disabled={checks.isPending}
            onClick={() => checks.mutate()}
          >
            {t(checks.isPending ? "Checking…" : "Check all now")}
          </button>
        )}
      </Heading>
      <ErrorNotice error={q.error ?? checks.error ?? ack.error} />
      {message && <p role="status">{message}</p>}
      {checks.data && (
        <section className="panel">
          <div className="panel-head">
            <h2>{t("Check results")}</h2>
            <button className="btn small ghost" onClick={() => checks.reset()}>
              {t("Close")}
            </button>
          </div>
          <PagedTable className="data">
            <thead>
              <tr>{trHeaders(["Pipeline", "Result"])}</tr>
            </thead>
            <tbody>
              {checks.data.map((c) => (
                <tr key={c.id}>
                  <td>
                    <a href={"/pipelines/" + c.id}>{c.name}</a>
                  </td>
                  <td>
                    {c.error ? (
                      <span className="warn-text">{c.error}</span>
                    ) : !c.changes.length ? (
                      <span className="pill ok">{t("No changes")}</span>
                    ) : (
                      <>
                        <span
                          className={"pill " + (c.wouldStop ? "bad" : "warn")}
                        >
                          {t(c.wouldStop ? "Next run will stop" : "Changes")}
                        </span>
                        <span>{c.changes.join("; ")}</span>
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
        </section>
      )}
      <section className="panel">
        <div className="toolbar">
          <label className="check">
            <input
              type="checkbox"
              checked={reviewed}
              onChange={(e) => {
                include(e.target.checked);
                move(1);
              }}
            />
            {t("Show acknowledged")}
          </label>
          <span className="small muted">
            {q.data?.items.length ?? 0} {t("events")}
          </span>
        </div>
        {q.isLoading && <Loading />}
        {q.data &&
          (!q.data.items.length ? (
            <p>
              {t(
                reviewed
                  ? "No schema changes have been recorded."
                  : "No open schema changes. Every source matches the columns its pipeline was compiled against.",
              )}
            </p>
          ) : (
            <>
              <div className="toolbar">
                <input
                  type="search"
                  aria-label={t("Search pipeline, table or column")}
                  placeholder={t("Search pipeline, table or column")}
                  value={search}
                  onChange={(e) => {
                    find(e.target.value);
                    move(1);
                  }}
                />
                <select
                  aria-label={t("Impact")}
                  value={kind}
                  onChange={(e) => {
                    filter(e.target.value);
                    move(1);
                  }}
                >
                  <option value="">{t("Any impact")}</option>
                  <option value="breaking">{t("Breaking")}</option>
                  <option value="nonbreaking">{t("Non-breaking")}</option>
                </select>
                {q.data.canAck && pending.length > 0 && (
                  <button
                    className="btn small"
                    disabled={ack.isPending}
                    onClick={() =>
                      ack.mutate(
                        pending.map((e) => ({
                          id: e.id,
                          note: "Non-breaking: new or unused columns only.",
                        })),
                      )
                    }
                  >
                    {t("Acknowledge all non-breaking")} ({pending.length})
                  </button>
                )}
              </div>
              <div className="table-wrap">
                <PagedTable className="data">
                  <thead>
                    <tr>
                      {trHeaders([
                        "",
                        "Pipeline",
                        "Source table",
                        "What changed",
                        "Impact",
                        "Last seen",
                        "Actions",
                      ])}
                    </tr>
                  </thead>
                  <tbody>
                    {shown
                      .slice((current - 1) * size, current * size)
                      .map((e) => {
                        const open = expanded.includes(e.id);
                        const byKind = [
                          ...new Set(e.changes.map((c) => c.kind)),
                        ].map((k) => {
                          const list = e.changes.filter((c) => c.kind === k);
                          return (
                            list.length +
                            " " +
                            k +
                            (list.length <= 2
                              ? " (" +
                                list.map((c) => c.column).join(", ") +
                                ")"
                              : "")
                          );
                        });
                        return (
                          <Fragment key={e.id}>
                            <tr
                              className={e.acknowledged ? "row-disabled" : ""}
                            >
                              <td>
                                <button
                                  className="btn small ghost"
                                  aria-label={t("Show the columns")}
                                  aria-expanded={open}
                                  onClick={() =>
                                    setExpanded(
                                      open
                                        ? expanded.filter((id) => id !== e.id)
                                        : [...expanded, e.id],
                                    )
                                  }
                                >
                                  {open ? "▾" : "▸"}
                                </button>
                              </td>
                              <td>
                                <a href={"/pipelines/" + e.pipelineId}>
                                  {e.pipelineName}
                                </a>{" "}
                                <small>v{e.version}</small>
                              </td>
                              <td>
                                {e.connectionName} · {e.objectPath}
                              </td>
                              <td>{byKind.join(", ")}</td>
                              <td>
                                <span
                                  className={
                                    "pill " + (breaking(e) ? "bad" : "warn")
                                  }
                                >
                                  {t(
                                    e.stoppedRun
                                      ? "Stopped a run"
                                      : breaking(e)
                                        ? "Breaking"
                                        : "Non-breaking",
                                  )}
                                </span>
                              </td>
                              <td>
                                {e.last}{" "}
                                {e.occurrences > 1 &&
                                  "· " + e.occurrences + "×"}
                              </td>
                              <td>
                                <a
                                  className="btn small"
                                  href={"/pipelines/" + e.pipelineId}
                                >
                                  {t("Fix in pipeline")}
                                </a>
                                {!e.acknowledged && q.data.canAck && (
                                  <button
                                    className="btn small ghost"
                                    disabled={ack.isPending}
                                    onClick={() =>
                                      ack.mutate([
                                        { id: e.id, note: notes[e.id] ?? "" },
                                      ])
                                    }
                                  >
                                    {t("Acknowledge")}
                                  </button>
                                )}
                                {e.runId && (
                                  <a
                                    className="btn small ghost"
                                    href={"/runs/" + e.runId}
                                  >
                                    {t("Run")}
                                  </a>
                                )}
                              </td>
                            </tr>
                            {open && (
                              <tr className="sc-detail">
                                <td />
                                <td colSpan={6}>
                                  <PagedTable className="data compact">
                                    <thead>
                                      <tr>
                                        {trHeaders([
                                          "Change",
                                          "Column",
                                          "Was",
                                          "Now",
                                          "Read by the pipeline",
                                        ])}
                                      </tr>
                                    </thead>
                                    <tbody>
                                      {e.changes.map((c, i) => (
                                        <tr key={i}>
                                          <td>{c.kind}</td>
                                          <td>{c.column}</td>
                                          <td>{c.expected}</td>
                                          <td>{c.actual}</td>
                                          <td>
                                            {c.key
                                              ? t("Business key")
                                              : t(c.mapped ? "Yes" : "No")}
                                          </td>
                                        </tr>
                                      ))}
                                    </tbody>
                                  </PagedTable>
                                  <p className="small muted">
                                    {t("Detected by")} {e.detectedBy}
                                  </p>
                                  {e.acknowledged ? (
                                    <p>
                                      {t("Acknowledged")} {e.acknowledgedBy} ·{" "}
                                      {e.acknowledgedAt} {e.note}
                                    </p>
                                  ) : (
                                    q.data.canAck && (
                                      <div className="inline-form">
                                        <input
                                          placeholder={t(
                                            "Note (what was done)",
                                          )}
                                          value={notes[e.id] ?? ""}
                                          onChange={(x) =>
                                            setNotes({
                                              ...notes,
                                              [e.id]: x.target.value,
                                            })
                                          }
                                        />
                                        <button
                                          className="btn small primary"
                                          disabled={ack.isPending}
                                          onClick={() =>
                                            ack.mutate([
                                              {
                                                id: e.id,
                                                note: notes[e.id] ?? "",
                                              },
                                            ])
                                          }
                                        >
                                          {t("Acknowledge with note")}
                                        </button>
                                      </div>
                                    )
                                  )}
                                </td>
                              </tr>
                            )}
                          </Fragment>
                        );
                      })}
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
                <select
                  aria-label={t("Rows per page")}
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
              </div>
            </>
          ))}
      </section>
    </>
  );
}
