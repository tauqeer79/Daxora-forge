import { PagedTable } from "../PagedTable";
import { useEffect, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, useConnections } from "../api";
import { t } from "../i18n";
import { Title, QueryState, useAction, when } from "./CatalogShared";

type ObjectInfo = {
  path: string;
  name: string;
  kind: string;
  container: string | null;
  columnCount: number | null;
  rowCount: number | null;
};
type Preview = {
  columns: { name: string; type: string }[];
  rows: unknown[][];
  masked: string[];
};
export function Discovery() {
  type Source = {
    id: string;
    name: string;
    connectorName: string;
    ownerName: string;
    capabilities: string;
    canPreview: boolean;
    fileName: string | null;
    uploadedAt: string | null;
  };
  const sources = useQuery({
      queryKey: ["discovery-sources"],
      queryFn: () =>
        api<{ canDiscover: boolean; items: Source[] }>(
          "/engineering/discovery",
        ),
    }),
    [source, src] = useState(
      new URLSearchParams(location.search).get("connection") ?? "",
    ),
    [request, load] = useState(""),
    [name, find] = useState(""),
    [kind, type] = useState(""),
    [container, scope] = useState(""),
    [selected, select] = useState(""),
    [count, more] = useState(500),
    [preview, pv] = useState<Preview>(),
    a = useAction();
  const q = useQuery({
    queryKey: ["objects", request],
    enabled: !!request,
    queryFn: () =>
      api<{ objects: ObjectInfo[]; truncated: boolean; note: string }>(
        "/connections/" + request + "/objects",
      ),
  });
  const rows = q.data?.objects ?? [],
    found = rows.filter(
      (o) =>
        (!kind || o.kind === kind) &&
        (!container || o.container === container) &&
        o.path.toLowerCase().includes(name.toLowerCase()),
    );
  const connection = sources.data?.items.find((c) => c.id === source);
  function browse() {
    find("");
    type("");
    scope("");
    select("");
    pv(undefined);
    more(500);
    if (request === source) void q.refetch();
    else load(source);
  }
  return (
    <>
      <Title
        name="Source discovery"
        text="Browse the objects and schemas available from a source connection."
      />
      <QueryState
        loading={q.isFetching}
        error={sources.error ?? q.error ?? a.error}
      />
      <section className="panel">
        <div className="toolbar">
          <label>
            {t("Source connection")}
            <select
              value={source}
              onChange={(e) => {
                src(e.target.value);
                load("");
                select("");
                pv(undefined);
                type("");
                scope("");
              }}
            >
              <option value="">{t("Choose")}</option>
              {sources.data?.items.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
          </label>
          {sources.data?.canDiscover ? (
            <button
              className="btn primary"
              disabled={!source || q.isFetching}
              onClick={browse}
            >
              {t(request === source && q.data ? "Refresh" : "Discover objects")}
            </button>
          ) : (
            sources.data && (
              <p className="muted">
                {t("Your role can view connections but cannot query them.")}
              </p>
            )
          )}
          <a className="btn" href="/profiling">
            {t("Profile objects")}
          </a>
          {!selected && (
            <a className="btn" href="/pipelines/new">
              {t("New pipeline")}
            </a>
          )}
        </div>
        {connection && (
          <p>
            <b>{connection.name}</b> · {connection.connectorName} · {t("Owner")}{" "}
            {connection.ownerName}
            {connection.fileName && " · " + connection.fileName}
            {connection.uploadedAt && " · " + when(connection.uploadedAt)}
            <br />
            <span className="muted small">{connection.capabilities}</span>
          </p>
        )}
        {sources.isSuccess && !sources.data?.items.length && (
          <a href="/data-sources?new=1">{t("Add a connection")}</a>
        )}
        {request && q.data && (
          <>
            <div className="toolbar">
              <input
                aria-label={t("Search objects")}
                type="search"
                placeholder={t("Search objects")}
                value={name}
                onChange={(e) => find(e.target.value)}
              />
              <select
                aria-label={t("Schema")}
                value={container}
                onChange={(e) => scope(e.target.value)}
              >
                <option value="">{t("All schemas")}</option>
                {[
                  ...new Set(
                    rows.flatMap((o) => (o.container ? [o.container] : [])),
                  ),
                ]
                  .sort()
                  .map((c) => (
                    <option key={c}>{c}</option>
                  ))}
              </select>
              <select
                aria-label={t("Object kind")}
                value={kind}
                onChange={(e) => type(e.target.value)}
              >
                <option value="">{t("All types")}</option>
                {[...new Set(rows.map((o) => o.kind))].sort().map((c) => (
                  <option key={c}>{c}</option>
                ))}
              </select>
              <span className="small muted">
                {found.length} {t("objects")}
              </span>
            </div>
            {q.data.note && <p>{q.data.note}</p>}
            <div className="designer-table">
              <PagedTable className="data">
                <thead>
                  <tr>
                    {["Object", "Schema", "Kind", "Columns", "Rows"].map(
                      (s) => (
                        <th key={s}>{t(s)}</th>
                      ),
                    )}
                  </tr>
                </thead>
                <tbody>
                  {found.slice(0, count).map((o) => (
                    <tr key={o.path}>
                      <td>
                        <button
                          className="btn ghost small"
                          aria-pressed={selected === o.path}
                          onClick={() => {
                            select(o.path);
                            pv(undefined);
                          }}
                        >
                          {o.path}
                        </button>
                      </td>
                      <td>{o.container}</td>
                      <td>{o.kind}</td>
                      <td>{o.columnCount}</td>
                      <td>{o.rowCount}</td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            </div>
            {found.length > count && (
              <button onClick={() => more(count + 500)}>
                {t("Show 500 more")}
              </button>
            )}
          </>
        )}
      </section>
      {selected && (
        <section className="panel">
          <h2>{selected}</h2>
          <div className="toolbar">
            <button
              disabled={a.busy || !connection?.canPreview}
              onClick={() =>
                a.run(async () =>
                  pv(
                    await api<Preview>(
                      "/engineering/discovery/" +
                        request +
                        "/preview?" +
                        new URLSearchParams({ path: selected }),
                    ),
                  ),
                )
              }
            >
              {t("Preview data")}
            </button>
            <a
              className="btn"
              href={
                "/models/new?" +
                new URLSearchParams({ c: request, o: selected })
              }
            >
              {t("Add to a model")}
            </a>
            <a
              className="btn"
              href={
                "/pipelines/new?" +
                new URLSearchParams({ c: request, o: selected })
              }
            >
              {t("New pipeline")}
            </a>
          </div>
          {preview && (
            <>
              <div className="panel-head">
                <h3>{t("Preview")}</h3>
                <button onClick={() => pv(undefined)}>{t("Close")}</button>
              </div>
              {preview.masked.length > 0 && (
                <p>
                  {t("Masked columns")} · {preview.masked.join(", ")}
                </p>
              )}
              <div className="designer-table">
                <PagedTable className="data">
                  <thead>
                    <tr>
                      {preview.columns.map((c) => (
                        <th key={c.name}>
                          {c.name}
                          <small> {c.type}</small>
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {preview.rows.map((r, i) => (
                      <tr key={i}>
                        {r.map((v, j) => (
                          <td key={j}>{v == null ? "NULL" : String(v)}</td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                </PagedTable>
              </div>
              <button onClick={() => pv(undefined)}>
                {t("Close preview")}
              </button>
            </>
          )}
        </section>
      )}
    </>
  );
}
type CatalogRow = {
  key: string;
  connectionId: string;
  connectionName: string;
  connectorKey: string;
  objectPath: string;
  name: string;
  description: string | null;
  tags: string[] | null;
  classification: number;
  certified: boolean;
  columns: number;
  sensitiveColumns: number;
  usedBy: number;
  freshness: string;
  qualityScore: number | null;
  profiled: string | null;
};
const itemLink = (r: { connectionId: string; objectPath: string }) =>
  "/catalog/item?" +
  new URLSearchParams({ c: r.connectionId, o: r.objectPath });
export function Catalog() {
  const q = useQuery({
      queryKey: ["engineering-catalog"],
      queryFn: () =>
        api<{
          canManage: boolean;
          classifications: string[];
          items: CatalogRow[];
        }>("/engineering/catalog"),
    }),
    con = useConnections(),
    a = useAction();
  const [text, search] = useState(""),
    [tag, tagged] = useState(""),
    [level, classification] = useState(""),
    [source, select] = useState(""),
    [cert, verified] = useState(false),
    [sensitive, restricted] = useState(false);
  const rows = q.data?.items ?? [],
    visible = rows.filter(
      (r) =>
        (!tag || r.tags?.includes(tag)) &&
        (level === "" || r.classification === Number(level)) &&
        (!cert || r.certified) &&
        (!sensitive || r.sensitiveColumns > 0) &&
        [
          r.name,
          r.objectPath,
          r.connectionName,
          r.description,
          ...(r.tags ?? []),
        ].some((v) => v?.toLowerCase().includes(text.toLowerCase())),
    );
  return (
    <>
      <Title
        name="Data catalog"
        text="Find data, its business meaning, quality and pipeline usage."
      />
      <QueryState
        loading={q.isLoading}
        error={q.error ?? con.error ?? a.error}
      />
      {a.message && <p role="status">{a.message}</p>}
      {q.data?.canManage && (
        <section className="panel">
          <div className="toolbar">
            <label>
              {t("Source connection")}
              <select value={source} onChange={(e) => select(e.target.value)}>
                <option value="">{t("Select a source")}</option>
                {con.data
                  ?.filter((c) => c.canRead)
                  .map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
              </select>
            </label>
            <button
              disabled={!source || a.busy}
              onClick={() =>
                a.run(async () => {
                  const v = await api<{ registered: number }>(
                    "/engineering/catalog/" + source + "/scan",
                    "POST",
                  );
                  await q.refetch();
                  a.notify(
                    t("Scan complete") +
                      " · " +
                      v.registered +
                      " " +
                      t("new objects"),
                  );
                })
              }
            >
              {t("Scan source")}
            </button>
          </div>
        </section>
      )}
      <section className="panel">
        <div className="toolbar">
          <input
            aria-label={t("Search catalog")}
            type="search"
            placeholder={t("Search catalog")}
            value={text}
            onChange={(e) => search(e.target.value)}
          />
          <select
            aria-label={t("Classification")}
            value={level}
            onChange={(e) => classification(e.target.value)}
          >
            <option value="">{t("Any classification")}</option>
            {q.data?.classifications.map((l, i) => (
              <option key={l} value={i}>
                {l}
              </option>
            ))}
          </select>
          <select
            aria-label={t("Tag")}
            value={tag}
            onChange={(e) => tagged(e.target.value)}
          >
            <option value="">{t("All tags")}</option>
            {[...new Set(rows.flatMap((r) => r.tags ?? []))].sort().map((s) => (
              <option key={s}>{s}</option>
            ))}
          </select>
          <label className="check">
            <input
              type="checkbox"
              checked={cert}
              onChange={(e) => verified(e.target.checked)}
            />
            {t("Certified only")}
          </label>
          <label className="check">
            <input
              type="checkbox"
              checked={sensitive}
              onChange={(e) => restricted(e.target.checked)}
            />
            {t("Sensitive only")}
          </label>
        </div>
        {!visible.length && q.isSuccess ? (
          <p>{t("No matching objects.")}</p>
        ) : (
          <div className="designer-table">
            <PagedTable className="data">
              <thead>
                <tr>
                  {[
                    "Object",
                    "Classification",
                    "Tags",
                    "Columns",
                    "Used by",
                    "Freshness",
                    "Quality",
                    "Profiled",
                  ].map((n) => (
                    <th key={n}>{t(n)}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {visible.map((r) => (
                  <tr key={r.key}>
                    <td>
                      <a href={itemLink(r)}>{r.name}</a>
                      <div className="muted small">
                        {r.connectionName} · {r.objectPath}
                        {r.certified ? " · " + t("Certified") : ""}
                      </div>
                    </td>
                    <td>{q.data?.classifications[r.classification]}</td>
                    <td>{r.tags?.join(", ")}</td>
                    <td>{r.columns}</td>
                    <td>{r.usedBy}</td>
                    <td>{r.freshness}</td>
                    <td>
                      {r.qualityScore == null
                        ? "—"
                        : r.qualityScore.toLocaleString()}
                    </td>
                    <td>{r.profiled ? when(r.profiled) : "—"}</td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
          </div>
        )}
      </section>
    </>
  );
}
type EditableColumn = {
  name: string;
  description: string;
  tags: string[];
  sensitive: boolean | null;
};
type Entry = {
  displayName: string;
  description: string;
  owner: string;
  tags: string[];
  classification: number;
  certified: boolean;
  columns: EditableColumn[];
  draftAt: string | null;
  draftDescription: string | null;
  draftColumns: EditableColumn[];
};
type CatalogDetail = {
  name: string;
  objectPath: string;
  connectionName: string;
  connectionId: string;
  profileId: string | null;
  freshness: string;
  entry: Entry | null;
  classifications: string[];
  canManage: boolean;
  columns: {
    name: string;
    type: string;
    nullPct: number | null;
    distinct: number | null;
    sensitive: boolean;
    sensitiveFromProfile: boolean;
    description: string;
    tags: string[];
  }[];
  usages: { id: string; name: string; usage: string }[];
  health: {
    rowCount: number | null;
    rowsLastLoad: number | null;
    qualityScore: number | null;
    relationships: { columns: string; otherObject: string; via: string }[];
  };
};
export function CatalogItem() {
  const args = new URLSearchParams(location.search),
    id = args.get("c"),
    objectPath = args.get("o") ?? "",
    path = "/engineering/catalog/" + id + "/item",
    qs = "?" + new URLSearchParams({ path: objectPath });
  const q = useQuery({
      queryKey: ["engineering-catalog-item", id, objectPath],
      enabled: !!id && !!objectPath,
      queryFn: () => api<CatalogDetail>(path + qs),
    }),
    a = useAction();
  const [draft, set] = useState<Entry | null>(null);
  useEffect(() => {
    const item = q.data;
    if (item)
      set({
        displayName: item.entry?.displayName ?? "",
        description: item.entry?.description ?? "",
        owner: item.entry?.owner ?? "",
        tags: item.entry?.tags ?? [],
        classification: item.entry?.classification ?? 0,
        certified: item.entry?.certified ?? false,
        draftAt: null,
        draftColumns: [],
        draftDescription: null,
        columns: item.columns.map((c) => ({
          name: c.name,
          description: c.description,
          tags: c.tags,
          sensitive:
            item.entry?.columns.find(
              (x) => x.name.toLowerCase() === c.name.toLowerCase(),
            )?.sensitive ?? null,
        })),
      });
  }, [q.data]);
  const item = q.data;
  if (!id || !objectPath)
    return (
      <p role="alert">
        {t("Select an object from the data catalog.")}{" "}
        <a href="/catalog">{t("Data catalog")}</a>
      </p>
    );
  if (!item || !draft)
    return <QueryState loading={q.isFetching} error={q.error} />;
  const edit = (values: Partial<Entry>) => set({ ...draft, ...values });
  const operation = (op: string) =>
    a.run(async () => {
      await api(path + "/" + op + qs, "POST");
      await q.refetch();
      a.notify(t("Catalog updated."));
    });
  return (
    <>
      <Title
        name={item.name}
        text={item.connectionName + " · " + item.objectPath}
      >
        <a className="btn" href="/catalog">
          {t("Data catalog")}
        </a>
        {item.profileId && (
          <a className="btn" href={"/profiling/" + item.profileId}>
            {t("Profile")}
          </a>
        )}
      </Title>
      <QueryState error={a.error ?? q.error} />
      {a.message && <p role="status">{a.message}</p>}
      <form
        onSubmit={(ev) => {
          ev.preventDefault();
          void a.run(async () => {
            await api(path + qs, "PUT", draft);
            await q.refetch();
            a.notify(t("Saved."));
          });
        }}
      >
        <section className="panel">
          <h2>{t("Business definition")}</h2>
          <fieldset
            disabled={!item.canManage || a.busy}
            className="designer-fields"
          >
            <label>
              {t("Display name")}
              <input
                value={draft.displayName}
                onChange={(e) => edit({ displayName: e.target.value })}
              />
            </label>
            <label>
              {t("Description")}
              <textarea
                value={draft.description}
                onChange={(e) => edit({ description: e.target.value })}
              />
            </label>
            <label>
              {t("Owner")}
              <input
                value={draft.owner}
                onChange={(e) => edit({ owner: e.target.value })}
              />
            </label>
            <label>
              {t("Tags")}
              <input
                value={draft.tags.join(",")}
                onChange={(e) => edit({ tags: e.target.value.split(",") })}
              />
            </label>
            <label>
              {t("Classification")}
              <select
                value={draft.classification}
                onChange={(e) =>
                  edit({ classification: Number(e.target.value) })
                }
              >
                {item.classifications.map((l, i) => (
                  <option key={l} value={i}>
                    {l}
                  </option>
                ))}
              </select>
            </label>
            <label className="check">
              <input
                type="checkbox"
                checked={draft.certified}
                onChange={(e) => edit({ certified: e.target.checked })}
              />
              {t("Certified")}
            </label>
          </fieldset>
        </section>
        <section className="panel">
          <h2>{t("Columns")}</h2>
          <div className="designer-table">
            <PagedTable className="data">
              <thead>
                <tr>
                  {[
                    "Column",
                    "Physical type",
                    "Description",
                    "Tags",
                    "Sensitive",
                  ].map((n) => (
                    <th key={n}>{t(n)}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {draft.columns.map((c, i) => {
                  const update = (v: Partial<EditableColumn>) =>
                    edit({
                      columns: draft.columns.map((x, j) =>
                        i === j ? { ...x, ...v } : x,
                      ),
                    });
                  return (
                    <tr key={c.name}>
                      <td>{c.name}</td>
                      <td>{item.columns[i]?.type}</td>
                      <td>
                        <input
                          aria-label={t("Description") + " " + c.name}
                          disabled={!item.canManage}
                          value={c.description}
                          onChange={(e) =>
                            update({ description: e.target.value })
                          }
                        />
                      </td>
                      <td>
                        <input
                          aria-label={t("Tags") + " " + c.name}
                          disabled={!item.canManage}
                          value={c.tags.join(",")}
                          onChange={(e) =>
                            update({ tags: e.target.value.split(",") })
                          }
                        />
                      </td>
                      <td>
                        <select
                          aria-label={t("Sensitive") + " " + c.name}
                          disabled={!item.canManage}
                          value={
                            c.sensitive == null ? "auto" : String(c.sensitive)
                          }
                          onChange={(e) =>
                            update({
                              sensitive:
                                e.target.value === "auto"
                                  ? null
                                  : e.target.value === "true",
                            })
                          }
                        >
                          <option value="auto">{t("Use profile")}</option>
                          <option value="true">{t("Yes")}</option>
                          <option value="false">{t("No")}</option>
                        </select>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </PagedTable>
          </div>
          {item.canManage && (
            <div className="toolbar">
              <button className="btn primary" disabled={a.busy}>
                {t("Save")}
              </button>
              <button
                type="button"
                disabled={a.busy}
                onClick={() => void operation("columns")}
              >
                {t("Refresh columns")}
              </button>
              <button
                type="button"
                disabled={a.busy}
                onClick={() => void operation("draft")}
              >
                {t("Draft descriptions with AI")}
              </button>
            </div>
          )}
        </section>
      </form>
      {item.entry?.draftAt && (
        <section className="panel">
          <h2>{t("Draft descriptions")}</h2>
          <p>{item.entry.draftDescription}</p>
          <ul>
            {item.entry.draftColumns.map((c) => (
              <li key={c.name}>
                {c.name} · {c.description}
              </li>
            ))}
          </ul>
          {item.canManage && (
            <>
              <button
                disabled={a.busy}
                onClick={() => void operation("publish")}
              >
                {t("Publish draft")}
              </button>
              <button
                disabled={a.busy}
                onClick={() => void operation("discard")}
              >
                {t("Discard draft")}
              </button>
            </>
          )}
        </section>
      )}
      <section className="panel">
        <h2>{t("Operational evidence")}</h2>
        <p>
          {item.freshness} · {t("Rows")} {item.health.rowCount ?? "—"} ·{" "}
          {t("Quality")} {item.health.qualityScore ?? "—"}
        </p>
        <h3>{t("Used by")}</h3>
        <ul>
          {item.usages.map((u) => (
            <li key={u.id + u.usage}>
              <a href={"/pipelines/" + u.id}>{u.name}</a> · {u.usage}
            </li>
          ))}
        </ul>
        <h3>{t("Relationships")}</h3>
        <ul>
          {item.health.relationships.map((r, i) => (
            <li key={i}>
              {r.columns} → {r.otherObject} · {r.via}
            </li>
          ))}
        </ul>
      </section>
    </>
  );
}
