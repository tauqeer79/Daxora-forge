import { PagedTable } from "../PagedTable";
import { t } from "../i18n";
import { Workflow, Sparkles } from "lucide-react";
import { WarehousePolicies, ColumnPolicies } from "./WarehousePolicies";
import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, useConnections, type Review } from "../api";
import { Canvas, type Card, type Link } from "./Canvas";

type WarehouseReview = Omit<Review, "loads"> & {
  dependencies: string[];
  qualityConcerns: string[];
  loads: (Review["loads"][number] & {
    checks: string[];
    transformations: string[];
  })[];
};

type Member = { source: string; target: string };
export type Column = {
  aggregation: number;
  confirmedRowAmount?: boolean;
  include: boolean;
  sourceName: string;
  friendlyName: string;
  semantic: number;
  description: string;
  measurementContext?: string;
};
export type Entity = {
  refresh: number;
  watermarkSource: string | null;
  keepHistory: boolean;
  historyReason?: string;
  refreshReason?: string;
  id: string;
  objectPath: string;
  friendlyName: string;
  description: string;
  role: number;
  grain: string;
  roleReason: string;
  aiReasoning?: string;
  columns: Column[];
  profileFindings: {
    kind: string;
    count: number;
    countUnit: string;
    recommendedAction: string;
  }[];
};
type Relation = {
  origin: number;
  id: string;
  fromEntityId: string;
  toEntityId: string;
  fromColumn: string;
  toColumn: string;
  joinColumns: Member[];
  status: number;
  aiReasoning?: string;
  evidence?: { summary: string; cardinality: number };
};
type Composite = {
  id: string;
  source: string;
  target: string;
  columns: Member[];
  orphanRows: number | null;
  status: number;
  comparedRows: number;
  distinctTuples: number;
  matchedTuples: number;
  reviewBasis: string;
  canAccept: boolean;
};
export type Contract = {
  currentRecommendation?: { style: string; reason: string };
  styles: string[];
  orphans: string[];
  textPolicies: string[];
  refreshModes: string[];
  aggregations: string[];
  model: {
    styleReason: string;
    aiStyle?: string;
    aiStyleReasoning?: string;
    aiAnalyzedAt?: string;
    aiModel?: string;
    aiNotes: string[];
    ownerName: string;
    style: number;
    orphanPolicy: number | null;
    textPolicy: number | null;
    includeCalendar: boolean;
    id: string;
    name: string;
    description: string;
    entities: Entity[];
    relationships: Relation[];
    qualityConcerns: string[];
    updatedAt: string;
  };
  roles: string[];
  semantics: string[];
  statuses: string[];
  cardinalities: string[];
  canEdit: boolean;
  composites: Composite[];
};
type EditJoin = {
  id?: string;
  source: string;
  target: string;
  sourceColumn: string;
  targetColumn: string;
};

export function WarehouseDesigner({ id }: { id: string }) {
  const path = "/designer/models/" + id;
  const q = useQuery({
    queryKey: ["designer-model", id],
    queryFn: () => api<Contract>(path),
    refetchOnWindowFocus: false,
  });
  if (q.error) return <p role="alert">{q.error.message}</p>;
  if (!q.data) return <p role="status">{t("Loading warehouse model…")}</p>;
  return (
    <Warehouse
      key={id}
      data={q.data}
      path={path}
      reload={async () => {
        await q.refetch();
      }}
    />
  );
}
function Warehouse({
  data,
  path,
  reload,
}: {
  data: Contract;
  path: string;
  reload: () => Promise<void>;
}) {
  const [deleteConfirm, confirmDelete] = useState(false);
  const [removeJoin, confirmRemoval] = useState("");
  const { model } = data;
  const requested = new URLSearchParams(location.search).get("relationship");
  const initialJoin = model.relationships.find((r) => r.id === requested);
  const initialComposite = data.composites.find((r) => r.id === requested);
  const [node, select] = useState(
      initialJoin?.fromEntityId ??
        model.entities.find((e) => e.objectPath === initialComposite?.source)
          ?.id ??
        model.entities[0]?.id ??
        "",
    ),
    [edge, pick] = useState(initialJoin?.id ?? initialComposite?.id ?? "");
  const [newJoin, join] = useState<EditJoin>(),
    [reason, explain] = useState("");
  const [busy, working] = useState(false),
    [problem, fail] = useState(""),
    [message, notify] = useState("");
  const [target, setTarget] = useState(
      new URLSearchParams(location.search).get("target") ?? "",
    ),
    [schema, setSchema] = useState(
      new URLSearchParams(location.search).get("schema") ?? "",
    ),
    [agg, aggregate] = useState(false),
    [review, setReview] = useState<WarehouseReview>();
  const [view, switchView] = useState<"source" | "business" | "destination">(
    "business",
  );
  const connections = useConnections();
  const from = (id: string) => model.entities.find((e) => e.id === id);
  const byPath = (path: string) =>
    model.entities.find((e) => e.objectPath === path);
  const entity = from(node);
  type Physical = {
    rowsScanned: number;
    isComplete: boolean;
    coverage: string | null;
    columns: {
      name: string;
      sourceType: string;
      type: string;
      primary: boolean;
      foreign: boolean;
      nulls: number;
      distinct: number;
      distinctCapped: boolean;
    }[];
  };
  const technical = useQuery({
    queryKey: ["model-physical", idForEntity()],
    enabled: !!entity,
    queryFn: () =>
      api<Physical>(path + "/entities/" + entity!.id + "/physical"),
  });
  function idForEntity() {
    return path + "/" + (entity?.id ?? "");
  }
  const relationship = model.relationships.find((r) => r.id === edge),
    composite = data.composites.find((c) => c.id === edge);
  const graph = useMemo(() => {
    if (view === "destination" && review) {
      const cards: Card[] = review.loads.map((l) => ({
        id: l.source,
        title: l.schema + "." + l.table,
        kind: l.role,
        detail: l.grain,
        columns: l.columns.map(
          (c) => (c.key ? "Key · " : "") + c.target + " · " + c.type,
        ),
      }));
      const links: Link[] = review.loads.flatMap((l) =>
        l.relationships.map((r, i) => ({
          id: l.source + "/" + r.targetSource + "/" + i,
          source: l.source,
          target: r.targetSource,
          label: r.cardinality,
        })),
      );
      return { cards, links };
    }
    const cards: Card[] = model.entities.map((e) => ({
      id: e.id,
      title: view === "source" ? e.objectPath : e.friendlyName,
      kind: data.roles[e.role],
      detail: [
        view === "source" ? e.friendlyName : e.grain,
        e.profileFindings?.length ? e.profileFindings.length + " " + t("Quality findings") : "",
      ].filter(Boolean).join(" · "),
      columns: e.columns.map((c) => {
        const col =
          e.id === entity?.id
            ? technical.data?.columns.find((p) => p.name === c.sourceName)
            : undefined;
        const tag = col?.primary ? "PK · " : col?.foreign ? "FK · " : "";
        return (
          tag +
          (view === "source" ? c.sourceName : c.friendlyName) +
          (col ? " · " + col.sourceType : "")
        );
      }),
    }));
    const links: Link[] = model.relationships.map((r) => ({
      id: r.id,
      status: data.statuses[r.status],
      source: r.fromEntityId,
      target: r.toEntityId,
      label: [
        data.statuses[r.status],
        r.evidence && data.cardinalities[r.evidence.cardinality],
      ]
        .filter(Boolean)
        .join(" · "),
    }));
    for (const c of data.composites) {
      const from = model.entities.find((e) => e.objectPath === c.source),
        to = model.entities.find((e) => e.objectPath === c.target);
      if (from && to)
        links.push({
          id: c.id,
          source: from.id,
          target: to.id,
          label: c.columns.length + " columns · " + data.statuses[c.status],
        });
    }
    return { cards, links };
  }, [model, data, review, view, entity, technical.data]);
  async function action(fn: () => Promise<void>) {
    working(true);
    fail("");
    notify("");
    try {
      await fn();
    } catch (e) {
      fail(e instanceof Error ? e.message : String(e));
    } finally {
      working(false);
    }
  }
  async function reloadDesign() {
    setReview(undefined);
    switchView("business");
    await reload();
  }
  function chooseNode(id: string) {
    const e = view === "destination" ? byPath(id) : from(id);
    if (e) select(e.id);
    pick("");
    join(undefined);
  }
  function chooseEdge(id: string) {
    pick(id);
    join(undefined);
    explain("");
    fail("");
    notify("");
  }
  function startJoin(source: string, target: string) {
    const a = from(source),
      b = from(target);
    if (!a || !b) return;
    pick("");
    join({
      source,
      target,
      sourceColumn: a.columns[0]?.sourceName ?? "",
      targetColumn: b.columns[0]?.sourceName ?? "",
    });
  }
  return (
    <div className="designer-page warehouse-studio">
      <div className="page-head">
        <div className="ph-title">
          <span className="ph-ico">
            <Workflow size={22} />
          </span>
          <div>
            <h1>{model.name}</h1>
            <p className="muted">
              {model.entities.length} {t("entities ·")}{" "}
              {
                model.relationships.filter(
                  (r) => data.statuses[r.status] === "Accepted",
                ).length
              }{" "}
              {t("accepted /")}{" "}
              {
                model.relationships.filter(
                  (r) => data.statuses[r.status] === "Proposed",
                ).length
              }{" "}
              {t("proposed relationships · owner")} {model.ownerName}
            </p>
            {model.description && <p>{model.description}</p>}
          </div>
        </div>
        {data.canEdit && (
          <div className="page-actions">
            <button onClick={() => confirmDelete(true)}>
              {t("Delete model")}
            </button>
          </div>
        )}
      </div>
      {deleteConfirm && (
        <section className="panel">
          <p>{t("Delete this model definition?")}</p>
          <button
            disabled={busy}
            onClick={() =>
              action(async () => {
                await api(path, "DELETE");
                location.assign("/models");
              })
            }
          >
            {t("Confirm model deletion")}{" "}
          </button>
          <button onClick={() => confirmDelete(false)}>{t("Cancel")}</button>
        </section>
      )}
      <div className="toolbar warehouse-views">
        <button
          aria-pressed={view === "source"}
          onClick={() => switchView("source")}
        >
          {t("Source relationships")}{" "}
        </button>
        <button
          aria-pressed={view === "business"}
          onClick={() => switchView("business")}
        >
          {t("Business model")}{" "}
        </button>
        {review && (
          <button
            aria-pressed={view === "destination"}
            onClick={() => switchView("destination")}
          >
            {t("Destination design")}{" "}
          </button>
        )}
        <span className="muted push">
          {graph.cards.length} {t("Tables")} · {graph.links.length} {t("Relationships")}
        </span>
      </div>
      {problem && <p role="alert">{problem}</p>}
      {message && <p role="status">{message}</p>}
      <Canvas
        storageKey={"daxora.designer.layout.model." + model.id + "." + view}
        {...graph}
        selected={view === "destination" ? (entity?.objectPath ?? "") : node}
        onSelect={chooseNode}
        onEdge={view === "destination" ? undefined : chooseEdge}
        onConnect={
          data.canEdit && view !== "destination"
            ? (c) => {
                if (c.source && c.target) startJoin(c.source, c.target);
              }
            : undefined
        }
      />
      <div className="designer-from-to">
        <WarehousePolicies
          key={model.updatedAt}
          data={data}
          path={path}
          saved={reloadDesign}
        />
        <section className="panel">
          <h2>
            <Sparkles size={18} /> {t("AI analysis")}{" "}
          </h2>
          {model.aiAnalyzedAt && (
            <p>
              {model.aiModel} · {new Date(model.aiAnalyzedAt).toLocaleString()}
            </p>
          )}
          {model.aiStyle && (
            <p>
              <b>
                {t("Suggested")} {model.aiStyle}
              </b>{" "}
              · {model.aiStyleReasoning}
            </p>
          )}
          {model.aiNotes.length > 0 && (
            <details>
              <summary>
                {t("Validation findings (")}
                {model.aiNotes.length})
              </summary>
              <ul>
                {model.aiNotes.map((n, i) => (
                  <li key={i}>{n}</li>
                ))}
              </ul>
            </details>
          )}
          {data.canEdit && (
            <div className="toolbar">
              <button
                disabled={busy}
                onClick={() =>
                  action(async () => {
                    const job = await api<{ id: string }>(
                      "/models/" + model.id + "/analysis",
                      "POST",
                      { shareSamples: false },
                    );
                    location.assign("/workspace#/job/" + job.id);
                  })
                }
              >
                {t("Analyze with AI")}{" "}
              </button>
              {model.aiAnalyzedAt && (
                <button
                  disabled={busy}
                  onClick={() =>
                    action(async () => {
                      const result = await api<{ applied: number }>(
                        path + "/suggestions",
                        "POST",
                        { expected: model.updatedAt },
                      );
                      await reloadDesign();
                      notify(result.applied + " suggestions applied.");
                    })
                  }
                >
                  {t("Apply suggestions ≥ 70%")}{" "}
                </button>
              )}
            </div>
          )}
        </section>
      </div>
      {view !== "destination" && (
        <section className="panel">
          <h2>{t("Relationships")}</h2>
          <div className="toolbar">
            <select
              aria-label={t("Select a relationship")}
              value={edge}
              onChange={(e) => chooseEdge(e.target.value)}
            >
              <option value="">{t("Choose a relationship")}</option>
              {graph.links.map((l) => (
                <option key={l.id} value={l.id}>
                  {from(l.source)?.objectPath} → {from(l.target)?.objectPath} ·{" "}
                  {l.label}
                </option>
              ))}
            </select>
            {data.canEdit && model.entities.length > 0 && (
              <button
                onClick={() =>
                  startJoin(
                    node,
                    model.entities.find((e) => e.id !== node)?.id ?? node,
                  )
                }
              >
                {t("Add relationship")}{" "}
              </button>
            )}
          </div>
          {(relationship || composite) && (
            <>
              <p>
                {relationship?.evidence?.summary ??
                  (composite
                    ? composite.comparedRows +
                      " compared rows · " +
                      (composite.orphanRows ?? "Unknown") +
                      " orphans"
                    : "Evidence unavailable")}
              </p>
              <ul>
                {(
                  composite?.columns ??
                  (relationship?.joinColumns?.length
                    ? relationship.joinColumns
                    : [
                        {
                          source: relationship?.fromColumn,
                          target: relationship?.toColumn,
                        },
                      ])
                ).map((m, i) => (
                  <li key={i}>
                    {m.source} → {m.target}
                  </li>
                ))}
              </ul>
              {composite && <p>{t(composite.reviewBasis)} · {composite.matchedTuples}/{composite.distinctTuples} {t("distinct tuples matched")}</p>}
              {relationship?.aiReasoning && <p>{relationship.aiReasoning}</p>}
              {data.canEdit && (
                <>
                  <label>
                    {t("Review justification")}{" "}
                    <input
                      value={reason}
                      onChange={(e) => explain(e.target.value)}
                    />
                  </label>
                  <div className="toolbar">
                    {[true, false].map((accept) => (
                      <button
                        key={String(accept)}
                        disabled={busy || (accept && composite?.canAccept === false)}
                        onClick={() =>
                          action(async () => {
                            const answer = await api<{
                              accepted: boolean;
                              message: string;
                            }>(path + "/relationships/" + edge, "POST", {
                              revision: model.updatedAt,
                              accept,
                              reason,
                            });
                            if (accept && !answer.accepted)
                              throw Error(answer.message);
                            await reloadDesign();
                            notify(answer.message);
                          })
                        }
                      >
                        {accept ? "Accept relationship" : "Reject relationship"}
                      </button>
                    ))}
                    {relationship && (
                      <button
                        onClick={() =>
                          join({
                            id: relationship.id,
                            source: relationship.fromEntityId,
                            target: relationship.toEntityId,
                            sourceColumn: relationship.fromColumn,
                            targetColumn: relationship.toColumn,
                          })
                        }
                      >
                        {t("Edit join columns")}{" "}
                      </button>
                    )}
                  </div>
                </>
              )}
            </>
          )}
          {data.canEdit && relationship?.origin === 2 && (
            <div className="toolbar">
              <button
                disabled={busy}
                onClick={() => confirmRemoval(relationship.id)}
              >
                {t("Delete manual relationship")}
              </button>
              {removeJoin === relationship.id && (
                <>
                  <button
                    disabled={busy}
                    onClick={() =>
                      action(async () => {
                        await api(
                          path + "/joins/" + relationship.id + "/delete",
                          "POST",
                          { expected: model.updatedAt },
                        );
                        confirmRemoval("");
                        pick("");
                        await reloadDesign();
                        notify(t("Manual relationship deleted."));
                      })
                    }
                  >
                    {t("Confirm relationship deletion")}
                  </button>
                  <button onClick={() => confirmRemoval("")}>
                    {t("Cancel")}
                  </button>
                </>
              )}
            </div>
          )}
          {newJoin && (
            <form
              onSubmit={(e) => {
                e.preventDefault();
                void action(async () => {
                  await api(
                    path + "/joins" + (newJoin.id ? "/" + newJoin.id : ""),
                    newJoin.id ? "PUT" : "POST",
                    { ...newJoin, revision: model.updatedAt },
                  );
                  join(undefined);
                  await reloadDesign();
                  notify(
                    "Join saved. Review the recomputed relationship evidence.",
                  );
                });
              }}
            >
              <div className="designer-fields">
                {(["source", "target"] as const).map((side) => {
                  const column =
                    side === "source" ? "sourceColumn" : "targetColumn";
                  return (
                    <div key={side}>
                      <label>
                        {side} {t("table")}{" "}
                        <select
                          value={newJoin[side]}
                          disabled={side === "source" && !!newJoin.id}
                          onChange={(e) =>
                            join({
                              ...newJoin,
                              [side]: e.target.value,
                              [column]:
                                from(e.target.value)?.columns[0]?.sourceName ??
                                "",
                            })
                          }
                        >
                          {model.entities.map((e) => (
                            <option key={e.id} value={e.id}>
                              {e.objectPath}
                            </option>
                          ))}
                        </select>
                      </label>
                      <label>
                        {side} {t("column")}{" "}
                        <select
                          required
                          value={newJoin[column]}
                          onChange={(e) =>
                            join({ ...newJoin, [column]: e.target.value })
                          }
                        >
                          {from(newJoin[side])?.columns.map((c) => (
                            <option key={c.sourceName}>{c.sourceName}</option>
                          ))}
                        </select>
                      </label>
                    </div>
                  );
                })}
              </div>
              <button disabled={busy}>
                {t("Save join and measure evidence")}
              </button>
              <button type="button" onClick={() => join(undefined)}>
                {t("Cancel")}{" "}
              </button>
            </form>
          )}
        </section>
      )}
      {entity && (
        <EntityPanel
          key={"definition:" + entity.id + model.updatedAt}
          entity={entity}
          data={data}
          busy={busy}
          save={(fields) =>
            action(async () => {
              await api(path + "/entities/" + entity.id, "PUT", {
                revision: model.updatedAt,
                ...fields,
              });
              await reloadDesign();
              notify("Business definition saved.");
            })
          }
        />
      )}
      {data.canEdit && entity && (
        <ColumnPolicies
          key={"policies:" + entity.id + model.updatedAt}
          data={data}
          path={path}
          entity={entity}
          saved={reloadDesign}
        />
      )}
      {entity && (
        <section className="panel">
          <details>
            <summary>
              {t("Physical schema and key evidence ·")} {entity.objectPath}
            </summary>
            {technical.isFetching && (
              <p role="status">{t("Loading technical evidence…")}</p>
            )}
            {technical.error && <p role="alert">{technical.error.message}</p>}
            {technical.data && (
              <>
                <p>
                  {technical.data.rowsScanned} {t("profiled rows ·")}{" "}
                  {technical.data.isComplete
                    ? "Full profile"
                    : "Sampled profile"}{" "}
                  ·{" "}
                  {technical.data.coverage ?? "Constraint coverage unavailable"}
                </p>
                <div className="designer-table">
                  <PagedTable className="data">
                    <thead>
                      <tr>
                        {[
                          "Source column",
                          "Physical type",
                          "Canonical type",
                          "Declared key",
                          "Distinct",
                          "Nulls",
                        ].map((k) => (
                          <th key={k}>{k}</th>
                        ))}
                      </tr>
                    </thead>
                    <tbody>
                      {technical.data.columns.map((c) => (
                        <tr key={c.name}>
                          <td>{c.name}</td>
                          <td>{c.sourceType}</td>
                          <td>{c.type}</td>
                          <td>
                            {[c.primary ? "PK" : "", c.foreign ? "FK" : ""]
                              .filter(Boolean)
                              .join(", ")}
                          </td>
                          <td>
                            {c.distinctCapped ? "≥" : ""}
                            {c.distinct}
                          </td>
                          <td>{c.nulls}</td>
                        </tr>
                      ))}
                    </tbody>
                  </PagedTable>
                </div>
              </>
            )}
          </details>
        </section>
      )}
      {model.qualityConcerns.length > 0 && (
        <section className="panel">
          <h2>{t("Model quality findings")}</h2>
          <ul>
            {model.qualityConcerns.map((c, i) => (
              <li key={i}>{c}</li>
            ))}
          </ul>
        </section>
      )}
      {data.canEdit && (
        <section className="panel">
          <h2>{t("Generated destination design")}</h2>
          <div className="designer-fields">
            <label>
              {t("Destination connection")}{" "}
              <select
                value={target}
                onChange={(e) => {
                  setTarget(e.target.value);
                  setReview(undefined);
                  switchView("business");
                }}
              >
                <option value="">{t("Select a destination")}</option>
                {connections.data
                  ?.filter((c) => c.canWrite)
                  .map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
              </select>
            </label>
            <label>
              {t("Destination schema")}{" "}
              <input
                value={schema}
                onChange={(e) => {
                  setSchema(e.target.value);
                  setReview(undefined);
                  switchView("business");
                }}
              />
            </label>
          </div>
          <label>
            <input
              type="checkbox"
              checked={agg}
              onChange={(e) => {
                aggregate(e.target.checked);
                setReview(undefined);
                switchView("business");
              }}
            />{" "}
            {t("Include aggregates")}{" "}
          </label>
          <button
            disabled={!target || busy}
            onClick={() =>
              action(async () => {
                setReview(
                  await api<WarehouseReview>(
                    "/models/" +
                      model.id +
                      "/review?" +
                      new URLSearchParams({
                        target,
                        schema,
                        aggregates: String(agg),
                      }),
                  ),
                );
                switchView("destination");
              })
            }
          >
            {t("Generate design preview")}{" "}
          </button>
          {review && data.canEdit && (
            <button
              disabled={busy}
              onClick={() =>
                action(async () => {
                  const job = await api<{ id: string }>(
                    path + "/drafts",
                    "POST",
                    {
                      revision: review.revision,
                      target,
                      schema,
                      aggregates: agg,
                    },
                  );
                  location.assign("/workspace#/job/" + job.id);
                })
              }
            >
              {t("Queue editable drafts")}
            </button>
          )}
          {review && data.canEdit && (
            <button
              disabled={busy}
              onClick={() =>
                action(async () => {
                  const job = await api<{ id: string }>(
                    "/models/" + model.id + "/approval",
                    "POST",
                    {
                      revision: review.revision,
                      target,
                      schema,
                      aggregates: agg,
                    },
                  );
                  location.assign("/workspace#/job/" + job.id);
                })
              }
            >
              {t("Approve and publish reviewed warehouse")}{" "}
            </button>
          )}
          {review && (
            <div className="designer-table">
              <PagedTable className="data">
                <thead>
                  <tr>
                    <th>{t("Source")}</th>
                    <th>{t("Destination")}</th>
                    <th>{t("Role")}</th>
                    <th>{t("Grain")}</th>
                    <th>{t("Load mode")}</th>
                  </tr>
                </thead>
                <tbody>
                  {review.loads.map((l, i) => (
                    <tr key={i}>
                      <td>{l.source}</td>
                      <td>
                        {l.schema}.{l.table}
                      </td>
                      <td>{l.role}</td>
                      <td>{l.grain}</td>
                      <td>{l.loadMode}</td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            </div>
          )}
          {review && (
            <>
              <h3>{t("Proposed warehouse loads")}</h3>
              {review.loads.map((load) => (
                <details key={load.schema + "." + load.table}>
                  <summary>
                    {load.schema}.{load.table} · {load.role} · {load.writeMode}
                  </summary>
                  <p>
                    {load.source} · {load.grain} · {load.loadMode}
                  </p>
                  <div className="designer-table">
                    <PagedTable className="data">
                      <thead>
                        <tr>
                          {[
                            "Source",
                            "Destination",
                            "Physical type",
                            "Key",
                            "Trim",
                          ].map((k) => (
                            <th key={k}>{t(k)}</th>
                          ))}
                        </tr>
                      </thead>
                      <tbody>
                        {load.columns.map((c) => (
                          <tr key={c.source + "." + c.target}>
                            <td>{c.source}</td>
                            <td>{c.target}</td>
                            <td>{c.type}</td>
                            <td>{c.key ? "✓" : ""}</td>
                            <td>{c.trim ? "✓" : ""}</td>
                          </tr>
                        ))}
                      </tbody>
                    </PagedTable>
                  </div>
                  <ul>
                    {load.transformations.map((s, i) => (
                      <li key={i}>{s}</li>
                    ))}
                  </ul>
                  <ul>
                    {load.checks.map((s, i) => (
                      <li key={i}>{s}</li>
                    ))}
                  </ul>
                  <ul>
                    {load.relationships.map((r, i) => (
                      <li key={i}>
                        {r.targetSource} · {r.cardinality} ·{" "}
                        {r.members
                          .map((c) => c.source + " → " + c.target)
                          .join(", ")}
                      </li>
                    ))}
                  </ul>
                </details>
              ))}
              {review.dependencies?.length ? (
                <>
                  <h3>{t("Load dependencies")}</h3>
                  <ul>
                    {review.dependencies.map((x) => (
                      <li key={x}>{x}</li>
                    ))}
                  </ul>
                </>
              ) : null}
            </>
          )}
        </section>
      )}
    </div>
  );
}

type EditEntity = {
  name: string;
  description: string;
  role: number;
  grain: string;
};
export function EntityPanel({
  entity: e,
  data,
  busy,
  save,
}: {
  entity: Entity;
  data: Contract;
  busy: boolean;
  save: (fields: EditEntity) => Promise<void>;
}) {
  const [fields, update] = useState<EditEntity>({
    name: e.friendlyName,
    description: e.description,
    role: e.role,
    grain: e.grain,
  });
  return (
    <section className="panel">
      <h2>{e.objectPath}</h2>
      <form
        onSubmit={(ev) => {
          ev.preventDefault();
          void save(fields);
        }}
      >
        <fieldset disabled={!data.canEdit || busy} className="designer-fields">
          <label>
            {t("Business name")}{" "}
            <input
              required
              value={fields.name}
              onChange={(ev) => update({ ...fields, name: ev.target.value })}
            />
          </label>
          <label>
            {t("Table role")}{" "}
            <select
              value={fields.role}
              onChange={(ev) =>
                update({ ...fields, role: Number(ev.target.value) })
              }
            >
              {data.roles.map((r, i) => (
                <option key={r} value={i}>
                  {r}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t("Business grain")}{" "}
            <input
              value={fields.grain}
              onChange={(ev) => update({ ...fields, grain: ev.target.value })}
            />
          </label>
          <label>
            {t("Description")}{" "}
            <textarea
              value={fields.description}
              onChange={(ev) =>
                update({ ...fields, description: ev.target.value })
              }
            />
          </label>
        </fieldset>
        {data.canEdit && (
          <button disabled={busy}>{t("Save business definition")}</button>
        )}
      </form>
      {e.roleReason && <p>{e.roleReason}</p>}
      {e.aiReasoning && (
        <details>
          <summary>{t("AI explanation")}</summary>
          <p>{e.aiReasoning}</p>
        </details>
      )}
      <details>
        <summary>
          {t("Columns (")}
          {e.columns.length})
        </summary>
        <div className="designer-table">
          <PagedTable className="data">
            <thead>
              <tr>
                <th>{t("Original")}</th>
                <th>{t("Business name")}</th>
                <th>{t("Semantic role")}</th>
                <th>{t("Description")}</th>
                <th>{t("Measurement context")}</th>
              </tr>
            </thead>
            <tbody>
              {e.columns.map((c) => (
                <tr key={c.sourceName}>
                  <td>{c.sourceName}</td>
                  <td>{c.friendlyName}</td>
                  <td>{data.semantics[c.semantic]}</td>
                  <td>{c.description}</td>
                  <td>{c.measurementContext}</td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
        </div>
      </details>
      {e.profileFindings.length > 0 && (
        <details>
          <summary>
            {t("Quality findings (")}
            {e.profileFindings.length})
          </summary>
          <ul>
            {e.profileFindings.map((f, i) => (
              <li key={i}>
                {f.kind} · {f.count} {f.countUnit} · {f.recommendedAction}
              </li>
            ))}
          </ul>
        </details>
      )}
    </section>
  );
}
