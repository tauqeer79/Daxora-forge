import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { DataTable, number } from "./DataControls";
import { ComputedPlot } from "./ChartView";
type Parameter = {
  column: string;
  kind: number;
  description: string;
  allowedValues: string[];
};
type Definition = {
  id: string | null;
  name: string;
  description: string;
  exampleQuestions: string[];
  connectionId: string;
  objectPath: string;
  sql: string | null;
  parameters: Parameter[];
  sortColumn: string | null;
  sortDescending: boolean;
  defaultLimit: number;
  approved?: boolean;
  approvedBy?: string;
  createdBy?: string;
};
type Answer = {
  question: string;
  query: Definition | null;
  filters: Record<string, string>;
  columns: string[];
  rows: unknown[][];
  rowsRead: number;
  truncated: boolean;
  how: string;
  noMatch: string | null;
};
const endpoint = "/analytics/ask";
export function Ask() {
  const q = useQuery({
    queryKey: ["ask-questions"],
    queryFn: () =>
      api<{
        queries: Definition[];
        canManage: boolean;
        canApprove: boolean;
        sources: { id: string; name: string }[];
        filters: string[];
      }>(endpoint),
  });
  const [tab, switchTab] = useState("ask"),
    [question, setQuestion] = useState(""),
    [draft, setDraft] = useState<Definition | null>(null);
  const ask = useMutation({
    mutationFn: (text: string) =>
      api<Answer>(endpoint + "/answer", "POST", { text }),
  });
  const op = useMutation({
    mutationFn: async ({
      act,
      d,
    }: {
      act: "save" | "approve" | "delete";
      d: Definition;
    }) => {
      if (act === "save") await api(endpoint + "/queries", "POST", d);
      else
        await api(
          endpoint + "/queries/" + d.id + (act === "approve" ? "/approve" : ""),
          act === "approve" ? "POST" : "DELETE",
        );
    },
    onSuccess: async () => {
      setDraft(null);
      await q.refetch();
    },
  });
  const patch = (v: Partial<Definition>) =>
    setDraft((d) => (d ? { ...d, ...v } : d));
  const parameter = (i: number, v: Partial<Parameter>) => {
    if (draft)
      patch({
        parameters: draft.parameters.map((p, j) =>
          i === j ? { ...p, ...v } : p,
        ),
      });
  };
  const none: Definition = {
    id: null,
    name: "",
    description: "",
    exampleQuestions: [],
    connectionId: q.data?.sources[0]?.id ?? "",
    objectPath: "",
    sql: null,
    parameters: [],
    sortColumn: null,
    sortDescending: true,
    defaultLimit: 100,
  };
  const a = ask.data;
  const measure =
    a?.columns.reduce(
      (found, _, i) =>
        a.rows.some((r) => typeof r[i] === "number") ? i : found,
      -1,
    ) ?? -1;
  const labels =
    a?.columns
      .map((_, i) => i)
      .filter(
        (i) => i !== measure && a.rows.some((r) => typeof r[i] === "string"),
      )
      .slice(0, 2) ?? [];
  const graph =
    a &&
    a.rows.length > 1 &&
    a.rows.length <= 30 &&
    labels.length > 0 &&
    measure >= 0;
  const error = q.error ?? ask.error ?? op.error;
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t("Ask your data")}</h1>
          <p className="muted">
            {t(
              "Ask a question in plain language. Answers use approved read-only queries.",
            )}
          </p>
        </div>
      </div>
      <div className="toolbar">
        <button
          className={"btn " + (tab === "ask" ? "primary" : "ghost")}
          onClick={() => switchTab("ask")}
        >
          {t("Ask")}
        </button>
        <button
          className={"btn " + (tab === "manage" ? "primary" : "ghost")}
          onClick={() => switchTab("manage")}
        >
          {t("Manage questions")} ({q.data?.queries.length ?? 0})
        </button>
      </div>
      {error && <p role="alert">{error.message}</p>}
      {q.isLoading && <p role="status">{t("Loading…")}</p>}
      {tab === "ask" ? (
        <>
          <section className="panel">
            <form
              className="inline-form"
              onSubmit={(e) => {
                e.preventDefault();
                if (question.trim()) ask.mutate(question);
              }}
            >
              <label>
                {t("Question")}
                <input
                  value={question}
                  maxLength={500}
                  onChange={(e) => setQuestion(e.target.value)}
                />
              </label>
              <button
                className="btn primary"
                disabled={!question.trim() || ask.isPending}
              >
                {t("Ask")}
              </button>
            </form>
            <div className="chips">
              {q.data?.queries
                .filter((q) => q.approved)
                .flatMap((q) => q.exampleQuestions.slice(0, 2))
                .slice(0, 6)
                .map((x, i) => (
                  <button
                    className="chip-btn"
                    key={i}
                    disabled={ask.isPending}
                    onClick={() => {
                      setQuestion(x);
                      ask.mutate(x);
                    }}
                  >
                    {x}
                  </button>
                ))}
            </div>
            {q.data && !q.data.queries.some((v) => v.approved) && (
              <p className="small muted">
                {t(
                  "No approved queries yet. Open Manage questions to add one.",
                )}
              </p>
            )}
          </section>
          {a && (
            <section className="panel">
              <h2>{a.query?.name ?? t("Answer")}</h2>
              {a.noMatch ? (
                <p>{a.noMatch}</p>
              ) : (
                <>
                  <p>
                    {a.how} · {number(a.rowsRead)} {t("rows read")}
                    {a.truncated && " · " + t("Results truncated")}
                  </p>
                  <div className="chips">
                    {Object.entries(a.filters).map(([key, value]) => (
                      <span className="chip" key={key}>
                        {key}: {value}
                      </span>
                    ))}
                  </div>
                  {graph && (
                    <ComputedPlot
                      label={a.columns[measure]}
                      option={{
                        tooltip: { trigger: "axis", renderMode: "richText" },
                        grid: { left: 120, containLabel: true },
                        xAxis: { type: "value" },
                        yAxis: {
                          type: "category",
                          data: a.rows.map((r) =>
                            labels.map((i) => r[i]).join(" · "),
                          ),
                        },
                        series: [
                          { type: "bar", data: a.rows.map((r) => r[measure]) },
                        ],
                      }}
                    />
                  )}
                  <DataTable columns={a.columns} rows={a.rows.slice(0, 200)} />
                  {a.query && (
                    <details>
                      <summary>{t("The query that ran")}</summary>
                      <pre>
                        {a.query.sql || "SELECT * FROM " + a.query.objectPath}
                      </pre>
                    </details>
                  )}
                </>
              )}
            </section>
          )}
        </>
      ) : (
        <>
          {q.data?.canManage && !draft && (
            <button className="btn primary" onClick={() => setDraft(none)}>
              + {t("New approved query")}
            </button>
          )}
          {draft && (
            <form
              className="panel"
              onSubmit={(e) => {
                e.preventDefault();
                op.mutate({ act: "save", d: draft });
              }}
            >
              <div className="panel-head">
                <h2>{t(draft.id ? "Edit query" : "New query")}</h2>
                <button type="button" onClick={() => setDraft(null)}>
                  {t("Cancel")}
                </button>
              </div>
              <div className="form-grid">
                <label>
                  {t("Name")}
                  <input
                    required
                    value={draft.name}
                    onChange={(e) => patch({ name: e.target.value })}
                  />
                </label>
                <label>
                  {t("Description")}
                  <textarea
                    required
                    value={draft.description}
                    onChange={(e) => patch({ description: e.target.value })}
                  />
                </label>
                <label>
                  {t("Example questions (one per line)")}
                  <textarea
                    value={draft.exampleQuestions.join("\n")}
                    onChange={(e) =>
                      patch({ exampleQuestions: e.target.value.split("\n") })
                    }
                  />
                </label>
                <label>
                  {t("Connection")}
                  <select
                    aria-label={t("Connection")}
                    value={draft.connectionId}
                    onChange={(e) => patch({ connectionId: e.target.value })}
                  >
                    {q.data?.sources.map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.name}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  {t("Table, file or endpoint")}
                  <input
                    value={draft.objectPath}
                    onChange={(e) => patch({ objectPath: e.target.value })}
                  />
                </label>
                <label>
                  {t("Read-only SQL (optional)")}
                  <textarea
                    value={draft.sql ?? ""}
                    onChange={(e) => patch({ sql: e.target.value || null })}
                  />
                </label>
                <label>
                  {t("Sort column")}
                  <input
                    value={draft.sortColumn ?? ""}
                    onChange={(e) =>
                      patch({ sortColumn: e.target.value || null })
                    }
                  />
                </label>
                <label className="check">
                  <input
                    type="checkbox"
                    checked={draft.sortDescending}
                    onChange={(e) =>
                      patch({ sortDescending: e.target.checked })
                    }
                  />
                  {t("Descending")}
                </label>
                <label>
                  {t("Default rows")}
                  <input
                    type="number"
                    min={1}
                    max={1000}
                    value={draft.defaultLimit}
                    onChange={(e) => patch({ defaultLimit: +e.target.value })}
                  />
                </label>
              </div>
              <h3>{t("Filters the AI may set")}</h3>
              {draft.parameters.map((p, i) => (
                <div className="inline-form" key={i}>
                  <input
                    aria-label={t("Filter column")}
                    value={p.column}
                    onChange={(e) => parameter(i, { column: e.target.value })}
                  />
                  <select
                    aria-label={t("Filter kind")}
                    value={p.kind}
                    onChange={(e) => parameter(i, { kind: +e.target.value })}
                  >
                    {q.data?.filters.map((v, j) => (
                      <option key={v} value={j}>
                        {t(v)}
                      </option>
                    ))}
                  </select>
                  <input
                    aria-label={t("Allowed values")}
                    value={p.allowedValues.join(",")}
                    onChange={(e) =>
                      parameter(i, { allowedValues: e.target.value.split(",") })
                    }
                  />
                  <input
                    aria-label={t("Meaning")}
                    value={p.description}
                    onChange={(e) =>
                      parameter(i, { description: e.target.value })
                    }
                  />
                  <button
                    type="button"
                    aria-label={t("Remove filter")}
                    onClick={() =>
                      patch({
                        parameters: draft.parameters.filter((_, j) => j !== i),
                      })
                    }
                  >
                    ×
                  </button>
                </div>
              ))}
              <button
                type="button"
                onClick={() =>
                  patch({
                    parameters: [
                      ...draft.parameters,
                      {
                        column: "",
                        kind: 0,
                        description: "",
                        allowedValues: [],
                      },
                    ],
                  })
                }
              >
                + {t("Filter")}
              </button>
              <p className="small muted">
                {t(
                  "Saving changes clears approval. A second reviewer with deploy rights approves the query. Administrators may approve their own.",
                )}
              </p>
              <button className="btn primary" disabled={op.isPending}>
                {t("Save")}
              </button>
            </form>
          )}
          <section className="panel">
            {q.data?.queries.length === 0 ? (
              <p>{t("No queries yet.")}</p>
            ) : (
              <PagedTable className="data">
                <thead>
                  <tr>
                    {["Query", "Source", "Filters", "Status", "Actions"].map(
                      (h) => (
                        <th key={h}>{t(h)}</th>
                      ),
                    )}
                  </tr>
                </thead>
                <tbody>
                  {q.data?.queries.map((d) => (
                    <tr key={d.id}>
                      <td>
                        <b>{d.name}</b>
                        <div className="small muted">{d.description}</div>
                      </td>
                      <td>{d.objectPath || "SQL"}</td>
                      <td>{d.parameters.map((p) => p.column).join(", ")}</td>
                      <td>{t(d.approved ? "Approved" : "Draft")}</td>
                      <td>
                        {q.data.canApprove && !d.approved && (
                          <button
                            disabled={op.isPending}
                            onClick={() => op.mutate({ act: "approve", d })}
                          >
                            {t("Approve")}
                          </button>
                        )}
                        {q.data.canManage && (
                          <>
                            <button
                              onClick={() => setDraft(structuredClone(d))}
                            >
                              {t("Edit")}
                            </button>
                            <button
                              disabled={op.isPending}
                              onClick={() => {
                                if (confirm(t("Delete this approved query?")))
                                  op.mutate({ act: "delete", d });
                              }}
                            >
                              {t("Delete")}
                            </button>
                          </>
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
