import { PagedTable } from "../PagedTable";
import { FormEvent, useEffect, useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  ops,
  trHeaders,
  useScreen,
} from "./OperationUI";

type Edge = {
  pipelineId: string;
  pipeline: string;
  version: number;
  from: string;
  to: string;
  operations: string[];
};
function Column({ name, query }: { name: string; query: string }) {
  const i = name.lastIndexOf("."),
    hit = query && name.toLocaleLowerCase().includes(query);
  return (
    <div title={name}>
      <b className={hit ? "hit" : ""}>{i > 0 ? name.slice(i + 1) : name}</b>{" "}
      <span className="small muted">{i > 0 ? name.slice(0, i) : ""}</span>
    </div>
  );
}
export function LineageScreen() {
  const q = useScreen<Edge[]>("lineage");
  const [search, find] = useState(""),
    [pipeline, select] = useState(""),
    [page, move] = useState(1),
    [size, resize] = useState(25);
  const query = search.toLocaleLowerCase();
  const filtered = (q.data ?? []).filter(
    (e) =>
      (!pipeline || e.pipelineId === pipeline) &&
      [e.from, e.to].some((s) => s.toLocaleLowerCase().includes(query)),
  );
  const grouped = new Map<string, Edge[]>();
  for (const e of filtered) {
    const key = JSON.stringify([e.pipelineId, e.version, e.to]);
    const list = grouped.get(key);
    if (list) list.push(e);
    else grouped.set(key, [e]);
  }
  const groups = [...grouped.values()],
    pages = Math.max(1, Math.ceil(groups.length / size)),
    current = Math.min(page, pages);
  const pipelines = Array.from(
    new Map((q.data ?? []).map((e) => [e.pipelineId, e.pipeline])).entries(),
  ).sort((a, b) => a[1].localeCompare(b[1]));
  return (
    <>
      <Heading
        title="Lineage"
        subtitle="Column-level lineage of what actually runs: read from each pipeline's current package, written by the compiler."
      />
      <ErrorNotice error={q.error} />
      <section className="panel">
        <div className="toolbar">
          <input
            type="search"
            aria-label={t("Find a column")}
            placeholder={t(
              "Find a column, e.g. FactSales.NetAmount or ORDERS.AMOUNT",
            )}
            value={search}
            onChange={(e) => {
              find(e.target.value);
              move(1);
            }}
          />
          <select
            aria-label={t("Pipeline")}
            value={pipeline}
            onChange={(e) => {
              select(e.target.value);
              move(1);
            }}
          >
            <option value="">{t("All pipelines")}</option>
            {pipelines.map(([k, v]) => (
              <option key={k} value={k}>
                {v}
              </option>
            ))}
          </select>
          <span className="muted small">
            {filtered.length} {t("edges")}
          </span>
        </div>
        {q.isLoading && <Loading />}
        {q.data &&
          (!q.data.length ? (
            <p>{t("No compiled pipelines yet.")}</p>
          ) : (
            <>
              <div className="table-wrap">
                <PagedTable className="data compact">
                  <thead>
                    <tr>
                      {trHeaders([
                        "From (source column)",
                        "What happens to it",
                        "To (destination column)",
                        "Pipeline",
                      ])}
                    </tr>
                  </thead>
                  <tbody>
                    {groups
                      .slice((current - 1) * size, current * size)
                      .map((group) => {
                        const e = group[0];
                        return (
                          <tr key={e.pipelineId + ":" + e.to}>
                            <td>
                              {group.map((s, i) => (
                                <Column key={i} name={s.from} query={query} />
                              ))}
                            </td>
                            <td>
                              {e.operations.slice(0, 3).map((v, i) => (
                                <span key={i} className="chip">
                                  {v}
                                </span>
                              ))}
                              {e.operations.length > 3 && (
                                <span
                                  className="chip"
                                  title={e.operations.slice(3).join(" · ")}
                                >
                                  +{e.operations.length - 3}
                                </span>
                              )}
                            </td>
                            <td>
                              <Column name={e.to} query={query} />
                            </td>
                            <td>
                              <a href={"/pipelines/" + e.pipelineId}>
                                {e.pipeline}
                              </a>{" "}
                              <small>v{e.version}</small>
                            </td>
                          </tr>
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
                  {[25, 50, 100, 200].map((n) => (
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
type Obj = {
  connectionId: string;
  connectionName: string;
  objectPath: string;
  columns: string[];
  roles: string;
};
type Impact = {
  objectPath: string;
  column: string | null;
  breaking: number;
  maxDepth: number;
  scenarios: string[];
  models: string[];
  pipelines: {
    pipelineId: string;
    pipeline: string;
    depth: number;
    how: string;
    destination: string;
    affectedOutputs: string[];
    steps: string[];
    qualityRules: string[];
    breaks: boolean;
    deployed: boolean;
    scheduled: boolean;
  }[];
};
const key = (o: Obj) => o.connectionId + "|" + o.objectPath;
export function ImpactScreen() {
  const objects = useScreen<Obj[]>("impact/objects");
  const [choice, select] = useState(""),
    [column, col] = useState("");
  const initial = new URLSearchParams(location.search);
  const [requested, setRequested] = useState<{
    id: string;
    path: string;
    column: string;
  } | null>(
    initial.get("conn") && initial.get("path")
      ? {
          id: initial.get("conn")!,
          path: initial.get("path")!,
          column: initial.get("col") ?? "",
        }
      : null,
  );
  const selected = objects.data?.find((o) => key(o) === choice);
  useEffect(() => {
    if (objects.data && requested && !choice) {
      const o = objects.data.find(
        (o) =>
          o.connectionId.toLowerCase() === requested.id.toLowerCase() &&
          o.objectPath.toLowerCase() === requested.path.toLowerCase(),
      );
      if (o) {
        select(key(o));
        col(requested.column);
      }
    }
  }, [objects.data, requested, choice]);
  function analyze(e: FormEvent) {
    e.preventDefault();
    if (!selected) return;
    const url = new URL(location.href);
    url.searchParams.set("conn", selected.connectionId);
    url.searchParams.set("path", selected.objectPath);
    url.searchParams.set("col", column);
    history.replaceState(history.state, "", url);
    setRequested({
      id: selected.connectionId,
      path: selected.objectPath,
      column,
    });
  }
  return (
    <>
      <Heading
        title="Impact analysis"
        subtitle="Before you change or drop a table or column: which pipelines, destination tables, scenarios and models depend on it. Read from the pipeline designs, following each destination table downstream."
      />
      <ErrorNotice error={objects.error} />
      {objects.isLoading && <Loading />}
      <form className="panel" onSubmit={analyze}>
        <div className="form-grid three">
          <label>
            {t("Table, file or API object")}
            <select
              value={choice}
              onChange={(e) => {
                select(e.target.value);
                col("");
                setRequested(null);
              }}
            >
              <option value="">{t("Choose…")}</option>
              {objects.data?.map((o) => (
                <option key={key(o)} value={key(o)}>
                  {o.connectionName} · {o.objectPath} ({o.roles})
                </option>
              ))}
            </select>
          </label>
          <label>
            {t("Column")}{" "}
            <small>{t("optional: leave empty for the whole object")}</small>
            <select value={column} onChange={(e) => col(e.target.value)}>
              <option value="">{t("Whole object")}</option>
              {selected?.columns.map((c) => (
                <option key={c}>{c}</option>
              ))}
            </select>
          </label>
          <div className="actions">
            <button className="btn primary" disabled={!selected}>
              {t("Analyze impact")}
            </button>
          </div>
        </div>
      </form>
      {requested && (
        <ImpactResult
          query={new URLSearchParams({
            connectionId: requested.id,
            path: requested.path,
            column: requested.column,
          }).toString()}
        />
      )}
    </>
  );
}
function ImpactResult({ query }: { query: string }) {
  const q = useScreen<Impact>("impact?" + query);
  const d = q.data;
  if (!d) return q.error ? <ErrorNotice error={q.error} /> : <Loading />;
  const target = d.objectPath + (d.column ? "." + d.column : "");
  return (
    <section className="panel">
      <div
        className={
          "impact-summary " +
          (!d.pipelines.length ? "ok" : d.breaking ? "bad" : "warn")
        }
      >
        <b>
          {d.pipelines.length
            ? d.pipelines.length +
              " " +
              t("pipeline(s) depend on") +
              " " +
              target
            : t("Nothing depends on") + " " + target}
        </b>
        {!!d.pipelines.length && (
          <p>
            {d.pipelines.filter((p) => p.depth === 1).length} {t("directly")} ·{" "}
            {d.pipelines.filter((p) => p.depth > 1).length} {t("downstream")} ·{" "}
            {d.pipelines.filter((p) => p.deployed).length} {t("deployed")} ·{" "}
            {d.pipelines.filter((p) => p.scheduled).length} {t("scheduled")}{" "}
            {d.scenarios.length > 0
              ? " · " + t("in scenarios") + ": " + d.scenarios.join(", ")
              : ""}
          </p>
        )}
      </div>
      {!!d.models.length && (
        <p>
          {t("Data IQ models trained on it")}: {d.models.join(", ")}
        </p>
      )}
      {!!d.pipelines.length && (
        <>
          <PagedTable className="data">
            <thead>
              <tr>
                {trHeaders([
                  "Pipeline",
                  "How it depends",
                  "Affected output columns",
                  "Steps that use it",
                  "Quality rules",
                  "Writes to",
                ])}
              </tr>
            </thead>
            <tbody>
              {[...d.pipelines]
                .sort(
                  (a, b) =>
                    a.depth - b.depth || a.pipeline.localeCompare(b.pipeline),
                )
                .map((p) => (
                  <tr key={p.pipelineId}>
                    <td
                      style={{
                        paddingInlineStart: (p.depth - 1) * 1.4 + 0.5 + "rem",
                      }}
                    >
                      <a href={"/pipelines/" + p.pipelineId}>{p.pipeline}</a>
                      <div>
                        {p.deployed && (
                          <span className="chip">{t("deployed")}</span>
                        )}
                        {p.scheduled && (
                          <span className="chip">{t("scheduled")}</span>
                        )}
                      </div>
                    </td>
                    <td>{p.how}</td>
                    <td>{p.affectedOutputs.join(", ") || "—"}</td>
                    <td>{p.steps.slice(0, 6).join(", ") || "—"}</td>
                    <td>{p.qualityRules.join(", ") || "—"}</td>
                    <td>{p.destination}</td>
                  </tr>
                ))}
            </tbody>
          </PagedTable>
          <p className="small muted">
            {t("Downstream dependency depth")}: {d.maxDepth}.{" "}
            {t(
              "Free-text SQL query sources are not parsed and are not included.",
            )}
          </p>
        </>
      )}
    </section>
  );
}
type Settings = {
  enabled: boolean;
  endpoint: string;
  namespace: string;
  hasKey: boolean;
  sentAt: string;
  lastErrorAt: string;
  lastError: string;
  pipelines: { id: string; name: string }[];
};
export function LineageExportScreen() {
  const q = useScreen<Settings>("admin/lineage");
  return (
    <>
      <Heading
        title="Lineage export"
        subtitle="Send each run's lineage to an OpenLineage endpoint, or download it as a file."
      />
      <ErrorNotice error={q.error} />
      {q.isLoading && <Loading />}
      {q.data && <ExportForm initial={q.data} saved={() => q.refetch()} />}
    </>
  );
}
function ExportForm({
  initial,
  saved,
}: {
  initial: Settings;
  saved: () => unknown;
}) {
  const [enabled, enable] = useState(initial.enabled),
    [endpoint, setEndpoint] = useState(initial.endpoint),
    [ns, namespace] = useState(initial.namespace),
    [clear, clearKey] = useState(false),
    [pipeline, select] = useState("");
  const save = useMutation({
    mutationFn: (data: {
      enabled: boolean;
      endpoint: string;
      namespace: string;
      key: string;
      clearKey: boolean;
    }) => ops("admin/lineage", "POST", data),
    onSuccess: () => {
      clearKey(false);
      saved();
    },
    gcTime: 0,
  });
  const test = useMutation({
    mutationFn: () =>
      ops<{ message: string }>("admin/lineage/test/" + pipeline, "POST"),
    onSuccess: saved,
  });
  function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const f = e.currentTarget;
    const input = f.elements.namedItem("secret") as HTMLInputElement;
    const secret = input.value;
    input.value = "";
    save.mutate({
      enabled,
      endpoint,
      namespace: ns,
      key: secret,
      clearKey: clear,
    });
  }
  return (
    <>
      <ErrorNotice error={save.error ?? test.error} />
      {save.isSuccess && <p role="status">{t("Lineage export saved.")}</p>}
      {test.data && <p role="status">{test.data.message}</p>}
      <div className="two-col">
        <form className="panel" onSubmit={submit}>
          <h2>{t("OpenLineage endpoint")}</h2>
          <p className="muted small">
            {t(
              "Events include the pipeline, source and destination columns, column lineage, row counts and failed-run errors.",
            )}
          </p>
          <div className="form-grid">
            <label className="check span-2">
              <input
                type="checkbox"
                checked={enabled}
                onChange={(e) => enable(e.target.checked)}
              />
              {t("Send lineage after each run")}
            </label>
            <label className="span-2">
              {t("Endpoint")}
              <input
                value={endpoint}
                onChange={(e) => setEndpoint(e.target.value)}
                placeholder="http://marquez:5000/api/v1/lineage"
              />
            </label>
            <label>
              {t("Namespace")}
              <input value={ns} onChange={(e) => namespace(e.target.value)} />
              <small>{t("Pipelines appear as jobs in this namespace.")}</small>
            </label>
            <label>
              {t("API key (optional)")}
              <input
                name="secret"
                type="password"
                autoComplete="new-password"
                placeholder={t(
                  initial.hasKey
                    ? "Stored securely. Leave blank to keep it."
                    : "Sent as a bearer token",
                )}
              />
            </label>
            {initial.hasKey && (
              <label className="check">
                <input
                  type="checkbox"
                  checked={clear}
                  onChange={(e) => clearKey(e.target.checked)}
                />
                {t("Remove the stored key")}
              </label>
            )}
          </div>
          <button className="btn primary" disabled={save.isPending}>
            {t("Save")}
          </button>
          <p className="small">
            {initial.sentAt !== "—" &&
              t("Last event sent") + " " + initial.sentAt}
            {initial.lastError && (
              <span>
                {initial.lastErrorAt}: {initial.lastError}
              </span>
            )}
          </p>
        </form>
        <section className="panel">
          <h2>{t("Test")}</h2>
          <label>
            {t("Pipeline")}
            <select value={pipeline} onChange={(e) => select(e.target.value)}>
              <option value="">{t("Choose a pipeline")}</option>
              {initial.pipelines.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          </label>
          <button
            className="btn"
            disabled={!initial.endpoint || !pipeline || test.isPending}
            onClick={() => test.mutate()}
          >
            {t("Send a test event")}
          </button>
          <h2>{t("Download")}</h2>
          <p>
            {t(
              "Every pipeline's lineage as OpenLineage events, one per line, for tools that import files.",
            )}
          </p>
          <a
            className="btn"
            href="/admin/lineage/openlineage.jsonl"
            target="_blank"
            rel="noreferrer"
          >
            {t("Download lineage (.jsonl)")}
          </a>
        </section>
      </div>
    </>
  );
}
