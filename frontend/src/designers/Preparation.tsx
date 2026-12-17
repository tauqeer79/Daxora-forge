import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { Title, QueryState, useAction } from "./CatalogShared";
import type { Document, Step } from "./pipelineGraph";

type Preview = {
  columns: {
    name: string;
    type: string;
    rows: number;
    empty: number;
    distinct: number;
    looksLike: string | null;
    top: { value: string; count: number }[];
  }[];
  rows: unknown[][];
  rejections: number;
  masked: string[];
  duplicates: number;
  actions: { group: string; label: string; step: Step }[];
};
export function Preparation({ id }: { id: string }) {
  const base = "/engineering/prepare/" + id,
    doc = useQuery({
      queryKey: ["designer-pipeline", id],
      queryFn: () => api<Document>("/designer/pipelines/" + id),
      refetchOnWindowFocus: false,
    });
  const [steps, append] = useState<Step[]>([]),
    [column, focus] = useState<number | null>(null),
    [row, sample] = useState<number | null>(null),
    [value, type] = useState(""),
    [replacement, withValue] = useState(""),
    a = useAction();
  const snapshot = doc.data?.design,
    canEdit = doc.data?.canEdit;
  const q = useQuery({
    queryKey: ["prepare", id, snapshot?.updatedAt, steps, column, row],
    enabled: !!snapshot,
    queryFn: () =>
      api<Preview>(base, "POST", {
        revision: snapshot!.updatedAt,
        steps,
        column,
        row,
      }),
    refetchOnWindowFocus: false,
  });
  const c = column === null ? null : q.data?.columns[column];
  function add(s: Step) {
    append([...steps, s]);
    focus(null);
    sample(null);
    type("");
    withValue("");
  }
  function action(kind: string) {
    void a.run(async () =>
      add(
        await api<Step>(base + "/action", "POST", {
          kind,
          column: c?.name ?? "",
          value,
          replacement,
        }),
      ),
    );
  }
  return (
    <>
      <Title name="Prepare data" text={snapshot?.name}>
        <a className="btn" href={"/pipelines/" + id}>
          {t("Pipeline designer")}
        </a>
      </Title>
      <QueryState
        loading={doc.isLoading || q.isFetching}
        error={doc.error ?? q.error ?? a.error}
      />
      {a.message && <p role="status">{a.message}</p>}
      <section className="panel">
        <div className="toolbar">
          <button
            disabled={!steps.length || a.busy}
            onClick={() => {
              append(steps.slice(0, -1));
              focus(null);
              sample(null);
            }}
          >
            {t("Undo last action")}
          </button>
          <button
            className="btn primary"
            disabled={!canEdit || !steps.length || a.busy || !q.isSuccess}
            onClick={() =>
              a.run(async () => {
                if (!snapshot) return;
                await api("/designer/pipelines/" + id, "PUT", {
                  revision: snapshot.updatedAt,
                  design: { ...snapshot, steps: [...snapshot.steps, ...steps] },
                });
                append([]);
                await doc.refetch();
                a.notify(t("Preparation steps saved."));
              })
            }
          >
            {t("Save preparation")}
          </button>
          <span>
            {steps.length} {t("unsaved steps")}
          </span>
        </div>
        {q.data && (
          <>
            <p>
              {q.data.rows.length} {t("preview rows")} · {q.data.duplicates}{" "}
              {t("duplicates")} · {q.data.rejections} {t("rejections")}
            </p>
            {q.data.masked.length > 0 && (
              <p>
                {t("Masked columns")} · {q.data.masked.join(", ")}
              </p>
            )}
            <div
              className="designer-table"
              style={{ maxHeight: 470, overflow: "auto" }}
            >
              <PagedTable className="data">
                <thead>
                  <tr>
                    {q.data.columns.map((c, i) => (
                      <th key={c.name}>
                        <button
                          className="btn small"
                          onClick={() => {
                            focus(i);
                            sample(null);
                          }}
                        >
                          {c.name}
                        </button>
                        <div className="small muted">{c.type}</div>
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {q.data.rows.map((r, i) => (
                    <tr key={i}>
                      {r.map((v, j) => (
                        <td key={j}>
                          <button
                            className="btn ghost small"
                            onClick={() => {
                              focus(j);
                              sample(i);
                            }}
                          >
                            {v == null ? "∅" : String(v)}
                          </button>
                        </td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            </div>
            {canEdit && q.data.duplicates > 0 && (
              <button onClick={() => action("deduplicate")}>
                {t("Remove duplicate rows")}
              </button>
            )}
          </>
        )}
      </section>
      {c && (
        <section className="panel">
          <h2>{c.name}</h2>
          <p>
            {c.empty} {t("empty")} · {c.distinct} {t("distinct")} ·{" "}
            {c.looksLike}
          </p>
          <ul>
            {c.top.map((v, i) => (
              <li key={i}>
                {v.value} ×{v.count}
              </li>
            ))}
          </ul>
          {canEdit && (
            <>
              <div className="toolbar">
                <label>
                  {t("Column name or text to find")}
                  <input value={value} onChange={(e) => type(e.target.value)} />
                </label>
                <button
                  disabled={!value || a.busy}
                  onClick={() => action("rename")}
                >
                  {t("Rename column")}
                </button>
                <label>
                  {t("Replacement")}
                  <input
                    value={replacement}
                    onChange={(e) => withValue(e.target.value)}
                  />
                </label>
                <button
                  disabled={!value || a.busy}
                  onClick={() => action("replace")}
                >
                  {t("Replace text")}
                </button>
              </div>
              {q.data?.actions.map((s, i) => (
                <div className="fix-row" key={i}>
                  <span>
                    {s.group} · {s.label}
                  </span>
                  <button disabled={a.busy} onClick={() => add(s.step)}>
                    {t("Apply to preview")}
                  </button>
                </div>
              ))}
            </>
          )}
        </section>
      )}
      {steps.length > 0 && (
        <section className="panel">
          <h2>{t("Pending changes")}</h2>
          <ol>
            {steps.map((s) => (
              <li key={s.id}>{s.name}</li>
            ))}
          </ol>
        </section>
      )}
    </>
  );
}
