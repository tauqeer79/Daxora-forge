import { PagedTable } from "../PagedTable";
import { useEffect, useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { zeroGuid } from "./types";
import {
  DatasetPicker,
  MultiColumns,
  ColumnField,
  type Dataset,
} from "./DataControls";
const url = "/analytics/features";
type Feature = {
  id: string;
  name: string;
  description: string;
  pipelineId: string;
  pipelineName: string;
  entityKeys: string[];
  features: string[];
  timestampColumn: string | null;
  owner: string;
  tags: string[];
  revision: number;
};
type View = {
  set: Feature;
  destination: string;
  connectionId: string;
  objectPath: string;
  lastLoadedAt: string | null;
  rowsWritten: number | null;
  problems: string[];
  canEdit: boolean;
  pointInTime: boolean;
};
type Choice = { id: string; name: string };
type Built = { id: string; name: string; version: number; notes: string[] };
export function FeatureStore() {
  const list = useQuery({
    queryKey: ["features"],
    queryFn: () => api<{ items: View[]; canEdit: boolean }>(url),
  });
  const [editor, edit] = useState<Feature | null>(null),
    [training, train] = useState(false);
  const options = useQuery({
    queryKey: ["feature-options"],
    queryFn: () =>
      api<{ pipelines: Choice[]; destinations: Choice[] }>(url + "/options"),
    enabled: !!editor || training,
  });
  const cols = useQuery({
    queryKey: ["feature-cols", editor?.pipelineId],
    queryFn: () =>
      api<{ name: string; type: string }[]>(
        url + "/output/" + editor!.pipelineId,
      ),
    enabled: !!editor && editor.pipelineId !== zeroGuid,
  });
  const save = useMutation({
    mutationFn: () => api(url, "POST", editor),
    onSuccess: async () => {
      edit(null);
      await list.refetch();
    },
  });
  const remove = useMutation({
    mutationFn: (id: string) => api(url + "/" + id, "DELETE"),
    onSuccess: () => list.refetch(),
  });
  const error =
    list.error ?? options.error ?? cols.error ?? save.error ?? remove.error;
  const patch = (v: Partial<Feature>) => edit((e) => (e ? { ...e, ...v } : e));
  const names = cols.data?.map((c) => c.name) ?? [],
    items = list.data?.items ?? [];
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t("Feature store")}</h1>
          <p className="muted">
            {t(
              "Register pipeline outputs as reusable features and build point-in-time training sets.",
            )}
          </p>
        </div>
        {list.data?.canEdit && (
          <div className="page-actions">
            <button
              className="btn"
              onClick={() => {
                train(false);
                edit({
                  id: zeroGuid,
                  name: "",
                  description: "",
                  pipelineId: zeroGuid,
                  pipelineName: "",
                  entityKeys: [],
                  features: [],
                  timestampColumn: null,
                  owner: "",
                  tags: [],
                  revision: 0,
                });
              }}
            >
              + {t("Register a feature set")}
            </button>
            <button
              className="btn ghost"
              disabled={!items.length}
              onClick={() => {
                edit(null);
                train(true);
              }}
            >
              {t("Build a training set")}
            </button>
          </div>
        )}
      </div>
      {error && <p role="alert">{error.message}</p>}
      {list.isLoading && <p role="status">{t("Loading…")}</p>}
      {editor && (
        <section className="panel">
          <h2>
            {t(
              editor.id === zeroGuid
                ? "Register a feature set"
                : "Edit feature set",
            )}
          </h2>
          <div className="form-grid">
            <label>
              {t("Name")}
              <input
                value={editor.name}
                onChange={(e) => patch({ name: e.target.value })}
              />
            </label>
            <label>
              {t("Description")}
              <input
                value={editor.description}
                onChange={(e) => patch({ description: e.target.value })}
              />
            </label>
            <label>
              {t("Pipeline")}
              <select
                aria-label={t("Pipeline")}
                value={editor.pipelineId}
                onChange={(e) =>
                  patch({
                    pipelineId: e.target.value,
                    entityKeys: [],
                    features: [],
                    timestampColumn: null,
                  })
                }
              >
                <option value={zeroGuid}>{t("Choose")}</option>
                {options.data?.pipelines.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t("Tags")}
              <input
                value={editor.tags.join(",")}
                onChange={(e) => patch({ tags: e.target.value.split(",") })}
              />
            </label>
          </div>
          {!!names.length && (
            <>
              <fieldset>
                <legend>{t("Entity keys")}</legend>
                <div className="toolbar">
                  {names.map((c) => (
                    <label className="check" key={c}>
                      <input
                        type="checkbox"
                        checked={editor.entityKeys.includes(c)}
                        onChange={(e) =>
                          patch({
                            entityKeys: e.target.checked
                              ? [...editor.entityKeys, c]
                              : editor.entityKeys.filter((n) => n !== c),
                            features: editor.features.filter((n) => n !== c),
                          })
                        }
                      />
                      {c}
                    </label>
                  ))}
                </div>
              </fieldset>
              <ColumnField
                label="Timestamp column"
                values={names}
                value={editor.timestampColumn ?? ""}
                onChange={(v) =>
                  patch({
                    timestampColumn: v || null,
                    features: editor.features.filter((n) => n !== v),
                  })
                }
              />
              <fieldset>
                <legend>{t("Features")}</legend>
                <div className="toolbar">
                  {names
                    .filter(
                      (c) =>
                        !editor.entityKeys.includes(c) &&
                        c !== editor.timestampColumn,
                    )
                    .map((c) => (
                      <label className="check" key={c}>
                        <input
                          type="checkbox"
                          checked={editor.features.includes(c)}
                          onChange={(e) =>
                            patch({
                              features: e.target.checked
                                ? [...editor.features, c]
                                : editor.features.filter((n) => n !== c),
                            })
                          }
                        />
                        {c}
                      </label>
                    ))}
                </div>
              </fieldset>
            </>
          )}
          <button
            className="btn primary"
            disabled={save.isPending || editor.pipelineId === zeroGuid}
            onClick={() => save.mutate()}
          >
            {t("Save")}
          </button>
          <button onClick={() => edit(null)}>{t("Cancel")}</button>
        </section>
      )}
      {training && (
        <Training
          views={items}
          destinations={options.data?.destinations ?? []}
          close={() => train(false)}
        />
      )}
      {list.data && !items.length && (
        <section className="empty-state">
          <h3>{t("No feature sets yet")}</h3>
        </section>
      )}
      {!!items.length && (
        <section className="panel">
          <div className="table-scroll">
            <PagedTable className="data">
              <thead>
                <tr>
                  {[
                    "Feature set",
                    "Source pipeline",
                    "Entity keys",
                    "Features",
                    "Last loaded",
                    "Status",
                    "Actions",
                  ].map((v) => (
                    <th key={v}>{t(v)}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {items.map((v) => (
                  <tr key={v.set.id}>
                    <td>
                      <b>{v.set.name}</b>
                      <div>{v.set.description}</div>
                      <div className="small muted">{v.set.tags.join(", ")}</div>
                    </td>
                    <td>
                      <a href={"/pipelines/" + v.set.pipelineId}>
                        {v.set.pipelineName}
                      </a>
                      <div>{v.destination}</div>
                    </td>
                    <td>
                      {v.set.entityKeys.join(", ")}
                      {v.pointInTime && <div>{v.set.timestampColumn}</div>}
                    </td>
                    <td>{v.set.features.join(", ")}</td>
                    <td>
                      {v.lastLoadedAt
                        ? new Date(v.lastLoadedAt).toLocaleString()
                        : "—"}
                      <div>
                        {v.rowsWritten ?? "—"} {t("rows")}
                      </div>
                    </td>
                    <td>
                      {v.problems.length ? v.problems.join("; ") : t("Ready")}
                    </td>
                    <td>
                      {v.canEdit && (
                        <>
                          <button
                            onClick={() => {
                              train(false);
                              edit(structuredClone(v.set));
                            }}
                          >
                            {t("Edit")}
                          </button>
                          <button
                            disabled={remove.isPending}
                            onClick={() => {
                              if (
                                confirm(
                                  t("Delete this feature set registration?"),
                                )
                              )
                                remove.mutate(v.set.id);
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
          </div>
        </section>
      )}
    </>
  );
}
function Training({
  views,
  destinations,
  close,
}: {
  views: View[];
  destinations: Choice[];
  close: () => void;
}) {
  const [source, select] = useState<Dataset>(),
    [date, setDate] = useState(""),
    [name, setName] = useState(""),
    [joins, setJoins] = useState<Record<string, string[]>>({}),
    [destination, dest] = useState(""),
    [schema, sch] = useState(""),
    [table, tbl] = useState("");
  const labels = useQuery({
    queryKey: ["feature-labels", source],
    queryFn: () =>
      api<string[]>(
        url +
          "/labels?" +
          new URLSearchParams({
            connectionId: source!.connectionId,
            path: source!.path,
          }),
      ),
    enabled: !!source,
  });
  useEffect(() => {
    if (labels.data) {
      setDate(labels.data.find((c) => /date|time/i.test(c)) ?? "");
      setJoins({});
    }
  }, [labels.data]);
  const build = useMutation({
    mutationFn: () =>
      api<Built>(url + "/training", "POST", {
        name,
        labelConnectionId: source?.connectionId,
        labelObjectPath: source?.path,
        eventDateColumn: date || null,
        joins: Object.entries(joins).map(([featureSetId, labelKeys]) => ({
          featureSetId,
          labelKeys,
        })),
        targetConnectionId: destination,
        targetSchema: schema,
        targetTable: table,
      }),
  });
  const error = labels.error ?? build.error;
  return (
    <section className="panel">
      <h2>{t("Build a training set")}</h2>
      <DatasetPicker selected={source} onSelect={select} />
      {error && <p role="alert">{error.message}</p>}
      {labels.data && (
        <>
          <ColumnField
            label="Label event date"
            values={labels.data}
            value={date}
            onChange={setDate}
          />
          {views.map((v) => (
            <fieldset key={v.set.id}>
              <legend>
                <label className="check">
                  <input
                    type="checkbox"
                    checked={!!joins[v.set.id]}
                    onChange={(e) => {
                      const next = { ...joins };
                      if (e.target.checked)
                        next[v.set.id] = v.set.entityKeys.map(
                          (k) =>
                            labels.data!.find(
                              (c) => c.toLowerCase() === k.toLowerCase(),
                            ) ?? labels.data![0],
                        );
                      else delete next[v.set.id];
                      setJoins(next);
                    }}
                  />
                  {v.set.name}
                </label>
              </legend>
              {joins[v.set.id]?.map((key, i) => (
                <ColumnField
                  key={i}
                  label={v.set.entityKeys[i]}
                  values={labels.data!}
                  value={key}
                  onChange={(value) =>
                    setJoins({
                      ...joins,
                      [v.set.id]: joins[v.set.id].map((k, j) =>
                        i === j ? value : k,
                      ),
                    })
                  }
                />
              ))}
            </fieldset>
          ))}
        </>
      )}
      <div className="form-grid">
        <label>
          {t("Pipeline name")}
          <input value={name} onChange={(e) => setName(e.target.value)} />
        </label>
        <label>
          {t("Destination")}
          <select
            aria-label={t("Destination")}
            value={destination}
            onChange={(e) => dest(e.target.value)}
          >
            <option value="">{t("Choose")}</option>
            {destinations.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t("Destination schema")}
          <input value={schema} onChange={(e) => sch(e.target.value)} />
        </label>
        <label>
          {t("Destination table")}
          <input value={table} onChange={(e) => tbl(e.target.value)} />
        </label>
      </div>
      <button
        className="btn primary"
        disabled={
          build.isPending ||
          !labels.data?.length ||
          !Object.keys(joins).length ||
          !destination
        }
        onClick={() => build.mutate()}
      >
        {t("Create the pipeline")}
      </button>
      <button onClick={close}>{t("Cancel")}</button>
      {build.data && (
        <div className="notice" role="status">
          <a href={"/pipelines/" + build.data.id}>
            {build.data.name} · v{build.data.version}
          </a>
          <ul>
            {build.data.notes.map((n, i) => (
              <li key={i}>{n}</li>
            ))}
          </ul>
        </div>
      )}
    </section>
  );
}
