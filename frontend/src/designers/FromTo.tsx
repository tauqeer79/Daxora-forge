import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { ArrowDownToLine, ArrowUpFromLine } from "lucide-react";
import { api, useConnections } from "../api";
import { t } from "../i18n";
import { useAction, SourcePicker, type Picked } from "./CatalogShared";
import type { Design, Document, Mapping } from "./pipelineGraph";

export function FromTo({
  design,
  edit,
  editable,
  doc,
}: {
  design: Design;
  doc: Document;
  edit: (fn: (d: Design) => void) => void;
  editable: boolean;
}) {
  const q = useConnections(),
    a = useAction(),
    [source, src] = useState(design.source.connectionId),
    [path, object] = useState(design.source.objectPath),
    [query, sql] = useState(design.source.query ?? ""),
    [isQuery, mode] = useState(!!design.source.query),
    [browse, showBrowser] = useState(false),
    [picked, pick] = useState<Picked[]>([]),
    [missing, lost] = useState<string[]>([]),
    [preview, setPreview] = useState<{
      columns: string[];
      rows: unknown[][];
      masked: string[];
    }>();
  const raw = {
    connectionId: source,
    objectPath: isQuery ? "(query)" : path,
    query: isQuery ? query : null,
  };
  const same =
    design.source.connectionId === source &&
    design.source.objectPath === raw.objectPath &&
    (design.source.query ?? null) === raw.query;
  const allowed = !!source && (isQuery ? !!query.trim() : !!path.trim());
  const target = design.target;
  return (
    <>
      <section className="panel">
        <div className="designer-fields">
          <label>
            {t("Pipeline name")}
            <input
              disabled={!editable}
              value={design.name}
              onChange={(e) =>
                edit((d) => {
                  d.name = e.target.value;
                })
              }
            />
          </label>
          <label>
            {t("Description")}
            <input
              disabled={!editable}
              value={design.description}
              onChange={(e) =>
                edit((d) => {
                  d.description = e.target.value;
                })
              }
            />
          </label>
        </div>
      </section>
      <div className="designer-from-to">
        <section className="panel designer-source">
          <h2>
            <ArrowDownToLine size={18} /> {t("From")}{" "}
            <small>{t("Source")}</small>
          </h2>
          <label>
            {t("Source connection")}
            <select
              aria-label={t("Source connection")}
              value={source}
              disabled={!editable}
              onChange={(e) => {
                src(e.target.value);
                object("");
                sql("");
                pick([]);
                setPreview(undefined);
              }}
            >
              {(q.data ?? [])
                .filter((c) => c.canRead)
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name} ({c.connectorKey})
                  </option>
                ))}
            </select>
          </label>
          <div className="designer-fields">
            <label>
              {t("Read from")}
              <select
                disabled={!editable}
                value={isQuery ? "query" : "object"}
                onChange={(e) => {
                  mode(e.target.value === "query");
                  setPreview(undefined);
                }}
              >
                <option value="object">{t("A table, view or dataset")}</option>
                <option value="query">{t("Read-only SQL query")}</option>
              </select>
            </label>
            {!isQuery && (
              <label>
                {t("Table, view, sheet or file")}
                <input
                  disabled={!editable}
                  value={path}
                  onChange={(e) => {
                    object(e.target.value);
                    setPreview(undefined);
                  }}
                />
              </label>
            )}
          </div>
          {isQuery && (
            <label>
              {t("Read-only SQL query")}
              <textarea
                className="designer-code"
                value={query}
                disabled={!editable}
                onChange={(e) => {
                  sql(e.target.value);
                  setPreview(undefined);
                }}
              />
            </label>
          )}
          {editable && !isQuery && (
            <button type="button" onClick={() => showBrowser(!browse)}>
              {t("Discover")}
            </button>
          )}
          {browse && !isQuery && (
            <SourcePicker
              source={source}
              setSource={src}
              selected={picked}
              choose={(objects) => {
                pick(objects);
                if (objects.length) {
                  object(objects[0].path);
                  showBrowser(false);
                  setPreview(undefined);
                }
              }}
              single
            />
          )}
          <div className="toolbar">
            <button
              disabled={!allowed || a.busy}
              onClick={() =>
                a.run(async () => {
                  setPreview(
                    await api(
                      "/designer/pipelines/source/preview",
                      "POST",
                      raw,
                    ),
                  );
                })
              }
            >
              {t("Preview source rows")}
            </button>
            <button
              disabled={!allowed || a.busy || !editable}
              onClick={() =>
                a.run(async () => {
                  const v = await api<{
                    columns: Mapping[];
                    missing: string[];
                  }>("/designer/pipelines/source/columns", "POST", {
                    ...raw,
                    existing: same ? design.columns : [],
                  });
                  edit((d) => {
                    d.source = raw;
                    d.columns = v.columns;
                  });
                  lost(v.missing);
                  a.notify(t("Source columns loaded."));
                })
              }
            >
              {t(
                same
                  ? "Refresh columns from source"
                  : "Use source and load columns",
              )}
            </button>
          </div>
          {!same && (
            <p>
              {t(
                "Load the source columns to apply this source to the pipeline.",
              )}
            </p>
          )}
          {!!missing.length && (
            <p role="alert">
              {t("Source columns no longer available")} · {missing.join(", ")}
            </p>
          )}
          {a.error && <p role="alert">{a.error.message}</p>}
          {a.message && <p role="status">{a.message}</p>}
          {preview && (
            <div className="designer-table">
              <p>
                {preview.rows.length} {t("preview rows")}
                {preview.masked.length > 0 &&
                  " · " + t("Masked columns") + " " + preview.masked.join(", ")}
              </p>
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
                        <td key={j}>{v == null ? "NULL" : String(v)}</td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
              <button onClick={() => setPreview(undefined)}>
                {t("Close preview")}
              </button>
            </div>
          )}
        </section>
        <section className="panel designer-destination">
          <h2>
            <ArrowUpFromLine size={18} /> {t("To")}{" "}
            <small>{t("Destination")}</small>
          </h2>
          <label>
            {t("Destination connection")}
            <select
              aria-label={t("Destination connection")}
              disabled={!editable}
              value={String(target.connectionId ?? "")}
              onChange={(e) =>
                edit((d) => {
                  d.target.connectionId = e.target.value;
                })
              }
            >
              {(q.data ?? [])
                .filter((c) => c.canWrite)
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name} ({c.connectorKey})
                  </option>
                ))}
            </select>
          </label>
          <div className="designer-fields">
            <label>
              {t("Write mode")}
              <select
                disabled={!editable}
                value={target.writeMode}
                onChange={(e) =>
                  edit((d) => {
                    d.target.writeMode = Number(e.target.value);
                  })
                }
              >
                {doc.writeModes.map((v, i) => (
                  <option key={v} value={i}>
                    {t(v)}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t("Main destination schema")}
              <input
                disabled={!editable}
                value={target.schema}
                onChange={(e) =>
                  edit((d) => {
                    d.target.schema = e.target.value;
                  })
                }
              />
            </label>
            <label>
              {t("Main destination table")}
              <input
                disabled={!editable}
                value={target.table}
                onChange={(e) =>
                  edit((d) => {
                    d.target.table = e.target.value;
                  })
                }
              />
            </label>
          </div>
          <label>
            <input
              type="checkbox"
              disabled={!editable}
              checked={target.createIfMissing !== false}
              onChange={(e) =>
                edit((d) => {
                  d.target.createIfMissing = e.target.checked;
                })
              }
            />
            {t("Create the table if it does not exist")}
          </label>
        </section>
      </div>
    </>
  );
}
