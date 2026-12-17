import { PagedTable } from "../PagedTable";
import { useCopilotPage } from "../CopilotContext";
import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { Title, QueryState, useAction } from "./CatalogShared";
import { Canvas } from "./Canvas";
type NodeInfo = {
  id: string;
  label: string;
  detail: string;
  status: string;
  role: string;
  kind: string;
  pipelineId: string | null;
  connectionId: string | null;
  objectPath: string | null;
  lastRunId: string | null;
  rows: number | null;
  groupId: string | null;
  note: string;
};
type Flow = {
  scope: string;
  caps: { canRun: boolean; canEdit: boolean; canPreview: boolean };
  prefs: {
    offsets: Record<string, { x: number; y: number }>;
    collapsed: string[];
  };
  groups: { id: string; name: string; count: number; collapsed: boolean }[];
  nodes: NodeInfo[];
  links: { from: string; to: string; kind: string }[];
};
type Detail = {
  title: string;
  status: string;
  facts: { label: string; value: string }[];
  columns: { name: string; type: string; note: string }[];
  operations: string[];
  inputs: { id: string; label: string; kind: string }[];
  outputs: { id: string; label: string; kind: string }[];
  quality: string[];
  notes: string[];
  explanation: string | null;
};
export function FlowScreen() {
  const q = useQuery({
      queryKey: ["engineering-flow"],
      queryFn: () => api<Flow>("/engineering/flow"),
      refetchInterval: (q) =>
        q.state.data?.nodes.some((n) =>
          ["Queued", "Running"].includes(n.status),
        )
          ? 5000
          : false,
    }),
    a = useAction();
  const [selected, pick] = useState(""),
    [role, filter] = useState(""),
    [question, ask] = useState(""),
    [answer, show] = useState<string[]>([]),
    [preview, pv] = useState<{
      columns: string[];
      rows: unknown[][];
      masked: string[];
    }>(),
    [present, display] = useState(false),
    [reset, key] = useState(0);
  useCopilotPage(
    { route: "/flow" },
    {
      question: async (question) =>
        (
          await api<{ text: string | null }>(
            "/operations/copilot/flow",
            "POST",
            { question, selectedId: selected || null },
          )
        ).text,
    },
  );

  const choose = (id: string) => {
    pick(id);
    pv(undefined);
    show([]);
  };
  const all = q.data,
    n = all?.nodes.find((n) => n.id === selected),
    detail = useQuery({
      queryKey: ["flow-detail", selected],
      enabled: !!n,
      queryFn: () =>
        api<Detail>(
          "/engineering/flow/detail?" + new URLSearchParams({ node: selected }),
        ),
    });
  const graph = useMemo(() => {
    const nodes = all?.nodes.filter((n) => !role || n.role === role) ?? [],
      ids = new Set(nodes.map((n) => n.id));
    return {
      cards: nodes.map((n) => ({
        id: n.id,
        title: n.label,
        detail: [n.status, n.detail].filter(Boolean).join(" · "),
        kind: n.role,
      })),
      links: (all?.links ?? [])
        .filter((e) => ids.has(e.from) && ids.has(e.to))
        .map((e, i) => ({
          id: String(i),
          source: e.from,
          target: e.to,
          label: e.kind,
        })),
    };
  }, [all, role]);
  async function collapse(ids: string[]) {
    await a.run(async () => {
      await api("/engineering/flow/collapse", "POST", { groups: ids });
      choose("");
      await q.refetch();
    });
  }
  return (
    <>
      <Title name="Flow" text={all?.scope}>
        <button onClick={() => void q.refetch()}>{t("Refresh")}</button>
        <button aria-pressed={present} onClick={() => display(!present)}>
          {t(present ? "Show controls" : "Presentation mode")}
        </button>
      </Title>
      <QueryState
        loading={q.isLoading}
        error={q.error ?? a.error ?? detail.error}
      />
      {a.message && <p role="status">{a.message}</p>}
      {all && (
        <>
          {!present && (
            <div className="toolbar">
              <label>
                {t("Role")}
                <select value={role} onChange={(e) => filter(e.target.value)}>
                  <option value="">{t("All roles")}</option>
                  {[...new Set(all.nodes.map((n) => n.role))].map((r) => (
                    <option key={r}>{r}</option>
                  ))}
                </select>
              </label>
              <button
                onClick={() => void collapse(all.groups.map((g) => g.id))}
              >
                {t("Collapse all")}
              </button>
              <button onClick={() => void collapse([])}>
                {t("Expand all")}
              </button>
              {all.groups.length > 0 && (
                <details>
                  <summary>
                    {t("Groups")} ({all.groups.length})
                  </summary>
                  {all.groups.map((g) => (
                    <label key={g.id} className="check">
                      <input
                        type="checkbox"
                        checked={!g.collapsed}
                        onChange={(e) =>
                          void collapse(
                            e.target.checked
                              ? all.prefs.collapsed.filter((k) => k !== g.id)
                              : [...all.prefs.collapsed, g.id],
                          )
                        }
                      />
                      {g.name} ({g.count})
                    </label>
                  ))}
                </details>
              )}
            </div>
          )}
          {graph.cards.length ? (
            <Canvas
              key={reset}
              {...graph}
              offsets={all.prefs.offsets}
              selected={selected}
              onSelect={choose}
              onMove={(id, dx, dy) =>
                void a.run(async () => {
                  await api("/engineering/flow/position", "POST", {
                    id,
                    dx,
                    dy,
                  });
                  await q.refetch();
                })
              }
              onReset={() =>
                void a.run(async () => {
                  await api("/engineering/flow/reset", "POST");
                  await q.refetch();
                  key((v) => v + 1);
                })
              }
            />
          ) : (
            <section className="panel">
              <p>{t("No flow nodes for this selection.")}</p>
            </section>
          )}
          {!present && (
            <>
              <section className="panel">
                <label>
                  {t("Ask about this flow")}
                  <input
                    value={question}
                    onChange={(e) => ask(e.target.value)}
                  />
                </label>
                <button
                  disabled={!question.trim() || a.busy}
                  onClick={() =>
                    a.run(async () => {
                      const r = await api<{ points: string[] | null }>(
                        "/engineering/flow/explain",
                        "POST",
                        { text: question, selected: selected || null },
                      );
                      show(r.points ?? [t("No answer available.")]);
                    })
                  }
                >
                  {t("Explain")}
                </button>
                <ul>
                  {answer.map((s, i) => (
                    <li key={i}>{s}</li>
                  ))}
                </ul>
              </section>
              {n && detail.data && (
                <section className="panel">
                  <h2>{detail.data.title}</h2>
                  <div className="toolbar">
                    {n.pipelineId && (
                      <>
                        <a className="btn" href={"/pipelines/" + n.pipelineId}>
                          {t("Pipeline designer")}
                        </a>
                        {all.caps.canRun && (
                          <>
                            <button
                              disabled={a.busy}
                              onClick={() =>
                                a.run(async () => {
                                  const run = await api<{ id: string }>(
                                    "/designer/pipelines/" +
                                      n.pipelineId +
                                      "/execute",
                                    "POST",
                                    {},
                                  );
                                  a.notify(t("Run queued") + " · " + run.id);
                                  await q.refetch();
                                })
                              }
                            >
                              {t("Run now")}
                            </button>
                            <button
                              disabled={a.busy}
                              onClick={() =>
                                a.run(async () => {
                                  const r = await api<{
                                    name: string;
                                    steps: number;
                                  }>(
                                    "/engineering/flow/" +
                                      n.pipelineId +
                                      "/rebuild",
                                    "POST",
                                  );
                                  a.notify(
                                    r.name + " · " + r.steps + " " + t("steps"),
                                  );
                                  await q.refetch();
                                })
                              }
                            >
                              {t("Rebuild downstream")}
                            </button>
                          </>
                        )}
                      </>
                    )}
                    {n.lastRunId && (
                      <a href={"/runs/" + n.lastRunId}>{t("Last run")}</a>
                    )}
                    {n.connectionId && n.objectPath && (
                      <a
                        href={
                          "/catalog/item?" +
                          new URLSearchParams({
                            c: n.connectionId,
                            o: n.objectPath,
                          })
                        }
                      >
                        {t("Catalog")}
                      </a>
                    )}
                    {all.caps.canPreview &&
                      n.connectionId &&
                      n.objectPath &&
                      !n.pipelineId && (
                        <button
                          disabled={a.busy}
                          onClick={() =>
                            a.run(async () =>
                              pv(
                                await api(
                                  "/engineering/flow/preview?" +
                                    new URLSearchParams({ node: n.id }),
                                  "POST",
                                ),
                              ),
                            )
                          }
                        >
                          {t("Preview data")}
                        </button>
                      )}
                  </div>
                  <dl>
                    {detail.data.facts.map((f, i) => (
                      <div key={i}>
                        <dt>{f.label}</dt>
                        <dd>{f.value}</dd>
                      </div>
                    ))}
                  </dl>
                  {detail.data.columns.length > 0 && (
                    <details>
                      <summary>
                        {t("Columns")} ({detail.data.columns.length})
                      </summary>
                      <ul>
                        {detail.data.columns.map((c, i) => (
                          <li key={i}>
                            {c.name} · {c.type} · {c.note}
                          </li>
                        ))}
                      </ul>
                    </details>
                  )}
                  {(
                    [
                      ["Operations", detail.data.operations],
                      ["Quality", detail.data.quality],
                      ["Notes", detail.data.notes],
                    ] as [string, string[]][]
                  ).map(
                    ([label, values]) =>
                      values.length > 0 && (
                        <details key={label}>
                          <summary>{t(label)}</summary>
                          <ul>
                            {values.map((v, i) => (
                              <li key={i}>{v}</li>
                            ))}
                          </ul>
                        </details>
                      ),
                  )}
                  {detail.data.explanation && <p>{detail.data.explanation}</p>}
                  {[...detail.data.inputs, ...detail.data.outputs].map(
                    (v, i) => (
                      <button
                        className="btn small"
                        key={i}
                        onClick={() => choose(v.id)}
                      >
                        {v.label} · {v.kind}
                      </button>
                    ),
                  )}
                  {preview && (
                    <div className="designer-table">
                      <PagedTable className="data">
                        <thead>
                          <tr>
                            {preview.columns.map((c) => (
                              <th key={c}>{c}</th>
                            ))}
                          </tr>
                        </thead>
                        <tbody>
                          {preview.rows.map((r, i) => (
                            <tr key={i}>
                              {r.map((v, j) => (
                                <td key={j}>
                                  {v == null ? "NULL" : String(v)}
                                </td>
                              ))}
                            </tr>
                          ))}
                        </tbody>
                      </PagedTable>
                    </div>
                  )}
                </section>
              )}
            </>
          )}
        </>
      )}
    </>
  );
}
