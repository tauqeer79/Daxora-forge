import { PagedTable } from "../PagedTable";
import "./localization";
import { useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, useConnections } from "../api";
import { t } from "../i18n";

export function Title({
  name,
  text,
  children,
}: {
  name: string;
  text?: string;
  children?: ReactNode;
}) {
  return (
    <div className="page-head">
      <div className="ph-title">
        <div>
          <h1>{t(name)}</h1>
          {text && <p className="muted">{t(text)}</p>}
        </div>
      </div>
      <div className="page-actions">{children}</div>
    </div>
  );
}
export function QueryState({
  loading,
  error,
}: {
  loading?: boolean;
  error?: Error | null;
}) {
  if (error)
    return (
      <p role="alert" className="error">
        {error.message}
      </p>
    );
  return loading ? <p role="status">{t("Loading…")}</p> : null;
}
export function useAction() {
  const [busy, working] = useState(false),
    [error, fail] = useState<Error | null>(null),
    [message, notify] = useState("");
  const run = async (fn: () => Promise<void>) => {
    fail(null);
    notify("");
    working(true);
    try {
      await fn();
    } catch (e) {
      fail(e instanceof Error ? e : new Error(String(e)));
    } finally {
      working(false);
    }
  };
  return { busy, error, message, run, notify };
}
export type Picked = {
  connectionId: string;
  connectionName: string;
  path: string;
};
export function SourcePicker({
  source,
  setSource,
  selected,
  choose,
  single = false,
}: {
  source: string;
  setSource: (s: string) => void;
  selected: Picked[];
  choose: (s: Picked[]) => void;
  single?: boolean;
}) {
  const connections = useConnections(),
    [search, filter] = useState(""),
    [schema, scope] = useState("");
  const q = useQuery({
    queryKey: ["objects", source],
    enabled: !!source,
    queryFn: () =>
      api<{
        objects: { path: string; container: string | null; kind: string }[];
        truncated: boolean;
        note: string | null;
      }>("/connections/" + source + "/objects"),
  });
  const objects = q.data?.objects ?? [],
    visible = objects.filter(
      (o) =>
        (!schema || o.container === schema) &&
        o.path.toLowerCase().includes(search.toLowerCase()),
    );
  const label = connections.data?.find((c) => c.id === source)?.name ?? "";
  const picked = (path: string) =>
    selected.some((s) => s.connectionId === source && s.path === path);
  function add(paths: string[]) {
    const added = paths
      .filter((p) => !picked(p))
      .map((path) => ({ connectionId: source, connectionName: label, path }));
    choose(single ? added.slice(0, 1) : [...selected, ...added]);
  }
  return (
    <>
      <div className="designer-fields">
        <label>
          {t("Source connection")}
          <select
            value={source}
            onChange={(e) => {
              setSource(e.target.value);
              scope("");
              filter("");
            }}
          >
            <option value="">{t("Select a source")}</option>
            {connections.data
              ?.filter((c) => c.canRead)
              .map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
          </select>
        </label>
        <label>
          {t("Schema")}
          <select value={schema} onChange={(e) => scope(e.target.value)}>
            <option value="">{t("All schemas")}</option>
            {[
              ...new Set(
                objects.map((o) => o.container).filter((v): v is string => !!v),
              ),
            ]
              .sort()
              .map((s) => (
                <option key={s}>{s}</option>
              ))}
          </select>
        </label>
        <label>
          {t("Find tables")}
          <input
            type="search"
            value={search}
            onChange={(e) => filter(e.target.value)}
          />
        </label>
      </div>
      <QueryState loading={q.isFetching} error={connections.error ?? q.error} />
      {q.data?.note && <p className="muted">{q.data.note}</p>}
      {!!source && (
        <>
          {!single && (
            <div className="toolbar">
              <button
                type="button"
                disabled={!visible.some((o) => !picked(o.path))}
                onClick={() => add(visible.map((o) => o.path))}
              >
                {t("Select visible tables")}
              </button>
              <button
                type="button"
                disabled={!visible.some((o) => picked(o.path))}
                onClick={() =>
                  choose(
                    selected.filter(
                      (s) =>
                        s.connectionId !== source ||
                        !visible.some((o) => o.path === s.path),
                    ),
                  )
                }
              >
                {t("Clear visible selection")}
              </button>
            </div>
          )}
          <div className="objects" style={{ maxHeight: 290, overflow: "auto" }}>
            {visible.map((o) => (
              <label key={o.path} className="check">
                <input
                  type={single ? "radio" : "checkbox"}
                  name={single ? "sourceObject" : undefined}
                  checked={picked(o.path)}
                  onChange={(e) => {
                    if (e.target.checked) add([o.path]);
                    else
                      choose(
                        selected.filter(
                          (s) => s.connectionId !== source || s.path !== o.path,
                        ),
                      );
                  }}
                />
                {o.path} <small className="muted">{o.kind}</small>
              </label>
            ))}
          </div>
          {q.isSuccess && !visible.length && <p>{t("No matching objects.")}</p>}
        </>
      )}
    </>
  );
}
export type Job = {
  id: string;
  modelId: string | null;
  modelName: string | null;
  submitted: string;
  status: string;
  progress: string;
  error: string;
  profileIds: string[];
  paths: string[];
  generatedPipelines: string[];
  targetConnectionId: string;
  targetSchema: string;
  scenarioId: string | null;
  generation: boolean;
  analysis: boolean;
  published: boolean;
  refreshable: boolean;
};
export const active = (j: Job) =>
  j.status === "Running" || j.status === "Queued";
export const when = (s: string) =>
  new Date(s).toLocaleString(document.documentElement.lang || "en");
export function Jobs({
  jobs,
  refresh,
  canManage = false,
}: {
  jobs: Job[];
  canManage?: boolean;
  refresh: () => Promise<unknown>;
}) {
  const a = useAction();
  return (
    <section className="panel">
      <div className="panel-head">
        <h2>{t("My background jobs")}</h2>
        <button onClick={() => void refresh()}>{t("Refresh")}</button>
      </div>
      <QueryState error={a.error} />
      {a.message && <p role="status">{a.message}</p>}
      {jobs.length === 0 ? (
        <p>{t("No jobs yet.")}</p>
      ) : (
        <div className="designer-table">
          <PagedTable className="data">
            <thead>
              <tr>
                <th>{t("Submitted")}</th>
                <th>{t("Job")}</th>
                <th>{t("Status")}</th>
                <th>{t("Progress")}</th>
                <th>{t("Actions")}</th>
              </tr>
            </thead>
            <tbody>
              {jobs.map((j) => (
                <tr key={j.id} data-job-id={j.id}>
                  <td>{when(j.submitted)}</td>
                  <td>{j.modelName ?? j.paths.join(", ")}</td>
                  <td>{j.status}</td>
                  <td>
                    <div>
                      {j.generation
                        ? j.generatedPipelines.length + " " + t("drafts saved")
                        : j.analysis
                          ? t("Warehouse AI analysis")
                          : j.profileIds.length +
                            " / " +
                            j.paths.length +
                            " " +
                            t("objects")}
                    </div>
                    {j.progress}
                    {j.error && <p role="alert">{j.error}</p>}
                  </td>
                  <td>
                    <a href={"/workspace#/job/" + j.id}>{t("Monitor")}</a>{" "}
                    {j.modelId && (
                      <a
                        href={
                          "/models/" +
                          j.modelId +
                          "?" +
                          new URLSearchParams({
                            target: j.targetConnectionId,
                            schema: j.targetSchema,
                          })
                        }
                      >
                        {t("Review model")}
                      </a>
                    )}
                    {j.profileIds.map((id, i) => (
                      <a key={id} href={"/profiling/" + id}>
                        {" "}
                        {t("Profile")} {i + 1}
                      </a>
                    ))}
                    {j.generatedPipelines.map((id, i) => (
                      <a key={id} href={"/pipelines/" + id}>
                        {" "}
                        {t("Pipeline")} {i + 1}
                      </a>
                    ))}
                    {active(j) && (
                      <button
                        className="btn small"
                        disabled={a.busy}
                        onClick={() =>
                          a.run(async () => {
                            await api("/jobs/" + j.id + "/cancel", "POST");
                            await refresh();
                          })
                        }
                      >
                        {t("Cancel")}
                      </button>
                    )}
                    {j.published && (
                      <a href={"/api/warehouse/v1/publications/" + j.id}>
                        {t("Warehouse manifest")}
                      </a>
                    )}
                    {j.scenarioId && (
                      <>
                        <a href="/scenarios"> {t("Monitor warehouse")}</a>
                        {canManage &&
                          j.refreshable &&
                          j.status === "Succeeded" && (
                            <button
                              disabled={a.busy}
                              onClick={() =>
                                a.run(async () => {
                                  await api(
                                    "/publications/" + j.id + "/refresh",
                                    "POST",
                                  );
                                  await refresh();
                                  a.notify(t("Refresh queued."));
                                })
                              }
                            >
                              {t("Refresh warehouse")}
                            </button>
                          )}
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
        </div>
      )}
    </section>
  );
}
