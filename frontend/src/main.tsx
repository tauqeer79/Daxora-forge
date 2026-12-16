import { WarehousePolicies, ColumnPolicies } from "./designers/WarehousePolicies";
import type { Contract as WarehouseContract } from "./designers/WarehouseDesigner";
import {WarehouseExecution} from "./WarehouseExecution";
import { Discussion } from "./Discussion";
import { matchAnalytics } from "./analytics/routes";
import { ScreenBoundary, ScreenLinks } from "./ScreenNavigation";

import { Versions } from "./Versions";

import { designCatalogRoutes } from "./designers/routes";

import { operationsRoutes } from "./modules/routes";
import { matchPath } from "react-router-dom";

import { ApplicationShell } from "./ApplicationShell";

import i18n, { t } from "./i18n";
import { useTranslation } from "react-i18next";
import { lazy, Suspense, useState, useEffect, useMemo } from "react";
import { createRoot } from "react-dom/client";
import {
  BrowserRouter,
  HashRouter,
  Link,
  Routes,
  Route,
  useLocation,
  useNavigate,
  useParams,
} from "react-router-dom";
import {
  QueryClient,
  QueryClientProvider,
  useMutation,
  useQuery,
} from "@tanstack/react-query";
import {
  Activity,
  ArrowRight,
  Blocks,
  CheckCircle2,
  Database,
  ExternalLink,
  GitBranch,
  Layers,
  LayoutDashboard,
  Menu,
  Moon,
  Plus,
  Search,
  Sun,
} from "lucide-react";
import { api, useJobs, useConnections, type Job, type Review } from "./api";

import "./style.css";
const HomeOverview = lazy(() =>
  import("./HomeOverview").then((module) => ({ default: module.HomeOverview })),
);
const PublicSite = lazy(() =>
  import("./public/Site").then((module) => ({ default: module.PublicSite })),
);
const LearningGuide = lazy(() =>
  import("./public/LearningGuide").then((module) => ({
    default: module.LearningGuide,
  })),
);
const Prompts = lazy(() =>
  import("./Prompts").then((module) => ({ default: module.Prompts })),
);
const ProjectGit = lazy(() =>
  import("./ProjectGit").then((module) => ({ default: module.ProjectGit })),
);
const Knowledge = lazy(() =>
  import("./Knowledge").then((module) => ({ default: module.Knowledge })),
);
const LlmSettings = lazy(() =>
  import("./GovAiScreens").then((module) => ({ default: module.LlmSettings })),
);
const AiUsage = lazy(() =>
  import("./GovAiScreens").then((module) => ({ default: module.AiUsage })),
);
const Notebooks = lazy(() =>
  import("./Notebooks").then((module) => ({ default: module.Notebooks })),
);
const NotebookEditor = lazy(() =>
  import("./Notebooks").then((module) => ({ default: module.NotebookEditor })),
);
const ProjectIntelligence = lazy(() =>
  import("./ProjectIntelligence").then((module) => ({
    default: module.ProjectIntelligence,
  })),
);
const ProjectDetail = lazy(() =>
  import("./ProjectDetail").then((module) => ({
    default: module.ProjectDetail,
  })),
);
const QuickLoad = lazy(() =>
  import("./QuickLoad").then((module) => ({ default: module.QuickLoad })),
);
const AdminUsers = lazy(() =>
  import("./AdminUsers").then((module) => ({ default: module.AdminUsers })),
);
const ProjectNew = lazy(() =>
  import("./ProjectNew").then((module) => ({ default: module.ProjectNew })),
);
const SignIn = lazy(() =>
  import("./SignIn").then((module) => ({ default: module.SignIn })),
);
const Projects = lazy(() =>
  import("./Projects").then((module) => ({ default: module.Projects })),
);
const DataSources = lazy(() =>
  import("./DataSources").then((module) => ({ default: module.DataSources })),
);
const Inbox = lazy(() =>
  import("./PersonalScreens").then((module) => ({ default: module.Inbox })),
);
const Dashboards = lazy(() =>
  import("./PersonalScreens").then((module) => ({
    default: module.Dashboards,
  })),
);
const Account = lazy(() =>
  import("./Account").then((module) => ({ default: module.Account })),
);
const AccessDenied = lazy(() =>
  import("./Account").then((module) => ({ default: module.AccessDenied })),
);
const AnalyticsPage = lazy(() =>
  import("./analytics/Analytics").then((module) => ({
    default: module.AnalyticsPage,
  })),
);
const DesignCatalogScreen = lazy(() =>
  import("./designers/DesignCatalog").then((module) => ({
    default: module.DesignCatalogScreen,
  })),
);
const OperationsScreen = lazy(() =>
  import("./modules/Operations").then((module) => ({
    default: module.OperationsScreen,
  })),
);
const PipelineDesigner = lazy(() =>
  import("./designers/PipelineDesigner").then((module) => ({
    default: module.PipelineDesigner,
  })),
);
const WarehouseDesigner = lazy(() =>
  import("./designers/WarehouseDesigner").then((module) => ({
    default: module.WarehouseDesigner,
  })),
);
const Diagram = lazy(() =>
  import("./Diagram").then((module) => ({ default: module.Diagram })),
);
const client = new QueryClient({
  defaultOptions: {
    queries: { retry: false, staleTime: 3000 },
    mutations: { retry: false },
  },
});
const date = (s: string) => new Date(s).toLocaleString(i18n.language);
const Err = ({ e }: { e: unknown }) =>
  e ? (
    <div role="alert" className="error">
      {e instanceof Error ? e.message : String(e)}
    </div>
  ) : null;
const Badge = ({ value }: { value: string }) => (
  <span
    className={
      "pill " +
      ({ Succeeded: "ok", Failed: "bad", Cancelled: "warn", Running: "run" }[
        value
      ] ?? "muted")
    }
  >
    {t(value)}
  </span>
);
function Shell() {
  useTranslation();
  const path = useLocation().pathname;
  return (
    <>
      <nav className="tabs" aria-label={t("Engineering workspace")}>
        {[
          ["/", "Overview"],
          ["/new", "New workflow"],
          ["/connections", "Connections"],
          ["/activity", "Activity"],
        ].map(([url, label]) => (
          <Link
            key={url}
            className={path === url ? "on" : ""}
            aria-current={path === url ? "page" : undefined}
            to={url}
          >
            {t(label)}
          </Link>
        ))}
      </nav>
      <Routes>
        <Route path="/" element={<Overview />} />
        <Route path="/activity" element={<Overview all />} />
        <Route path="/new" element={<Discover />} />
        <Route path="/connections" element={<Connections />} />
        <Route path="/job/:id" element={<Details />} />
        <Route path="/pipeline/:id" element={<Pipeline />} />
      </Routes>
    </>
  );
}
function Overview({ all = false }: { all?: boolean }) {
  const jobs = useJobs(),
    conn = useConnections();
  const [term, filter] = useState("");
  const list = [...(jobs.data ?? [])].sort((a, b) =>
    b.submitted.localeCompare(a.submitted),
  );
  const matches = list.filter((j) =>
    (j.modelName ?? "").toLowerCase().includes(term.toLowerCase()),
  );
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t(all ? "Activity" : "Workspace overview")}</h1>
        </div>
        <Link className="btn primary" to="/new">
          <Plus size={16} />
          {t("New workflow")}
        </Link>
      </div>
      <Err e={jobs.error ?? conn.error} />
      {!all && (
        <div className="kpis">
          {[
            [Database, "Connections", conn.data?.length],
            [
              Activity,
              "Active jobs",
              jobs.data &&
                list.filter((j) => ["Running", "Queued"].includes(j.status))
                  .length,
            ],
            [
              CheckCircle2,
              "Completed jobs",
              jobs.data && list.filter((j) => j.status === "Succeeded").length,
            ],
          ].map(([I, label, num]) => {
            const Icon = I as typeof Database;
            return (
              <section className="kpi" key={t(String(label))}>
                <Icon size={20} />
                <span>{t(String(label))}</span>
                <b>{String(num ?? "—")}</b>
              </section>
            );
          })}
        </div>
      )}
      <section className="panel">
        <div className="toolbar">
          <h2>{t(all ? "All jobs" : "Recent activity")}</h2>
          <label className="search">
            <Search size={15} />
            <input
              aria-label={t("Find jobs")}
              placeholder={t("Find jobs")}
              value={term}
              onChange={(e) => filter(e.target.value)}
            />
          </label>
        </div>
        <div className="scroll">
          <table>
            <thead>
              <tr>
                <th>{t("Workflow")}</th>
                <th>{t("Status")}</th>
                <th>{t("Submitted")}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {(all ? matches : matches.slice(0, 8)).map((j) => (
                <tr key={j.id}>
                  <td>
                    <Link to={"/job/" + j.id}>
                      {j.modelName || "Profiling job"}
                    </Link>
                  </td>
                  <td>
                    <Badge value={j.status} />
                  </td>
                  <td>{date(j.submitted)}</td>
                  <td>
                    <Link
                      aria-label={"Open " + j.modelName}
                      to={"/job/" + j.id}
                    >
                      <ArrowRight size={16} />
                    </Link>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {!matches.length && (
          <p>{t(jobs.isLoading ? "Loading jobs…" : "No matching jobs.")}</p>
        )}
      </section>
    </>
  );
}
function Connections() {
  const q = useConnections(),
    test = useMutation({
      mutationFn: (id: string) =>
        api<{ success: boolean; message: string }>(
          "/connections/" + id + "/test",
          "POST",
        ),
    });
  return (
    <>
      <div className="page-head">
        <h1>{t("Connections")}</h1>
        <a className="btn primary" href="/data-sources">
          {t("Manage connections")} <ExternalLink size={15} />
        </a>
      </div>
      <Err e={q.error ?? test.error} />
      {test.data && <p role="status">{test.data.message}</p>}
      <div className="workspace-cards">
        {q.data?.map((c) => (
          <section className="panel" key={c.id}>
            <Database />
            <h2>{c.name}</h2>
            <p>
              {c.connectorKey} ·{" "}
              {[c.canRead && "Source", c.canWrite && "Destination"]
                .filter(Boolean)
                .join(" / ")}
            </p>
            <button disabled={test.isPending} onClick={() => test.mutate(c.id)}>
              {t("Test connection")}
            </button>
          </section>
        ))}
      </div>
    </>
  );
}
function Discover() {
  const q = useConnections(), nav = useNavigate();
  const params = new URLSearchParams(window.location.search);
  const [source, src] = useState(params.get("source") ?? ""),
    [target, dst] = useState(params.get("target") ?? ""),
    [name, title] = useState(params.get("workflow") ?? ""),
    [schema, sch] = useState(params.get("schema") ?? "warehouse"),
    [term, search] = useState(""),
    [selected, pick] = useState<string[]>([]);
  function connectionUrl(slot: "source" | "target") {
    const back = new URLSearchParams({source,target,workflow:name,schema});
    return "/data-sources?" + new URLSearchParams({slot,returnUrl:"/workspace?"+back+"#/new"});
  }
  const objects = useQuery({
    queryKey: ["objects", source],
    enabled: !!source,
    queryFn: () =>
      api<{ objects: { path: string }[]; truncated: boolean; note: string }>(
        "/connections/" + source + "/objects",
      ),
  });
  const shown =
    objects.data?.objects.filter((o) =>
      o.path.toLowerCase().includes(term.toLowerCase()),
    ) ?? [];
  const run = useMutation({
    mutationFn: () =>
      api<Job>("/discovery", "POST", {
        name,
        description: "",
        objects: selected.map((path) => ({
          connectionId: source,
          connectionName: q.data?.find((c) => c.id === source)?.name,
          path,
        })),
        reprofile: true,
        analyze: true,
        destination: target,
        schema,
      }),
    onSuccess: (j) => {
      client.invalidateQueries({ queryKey: ["jobs"] });
      nav("/job/" + j.id);
    },
  });
  return (
    <>
      <small>{t("GUIDED WORKFLOW")}</small>
      <div className="page-head">
        <h1>{t("Connect and discover")}</h1>
        <a className="btn" href="/models/new">{t("Advanced engineering")}</a>
      </div>
      <nav className="toolbar" aria-label={t("Connections")}>
        <a className="btn" href={connectionUrl("source")}>{t("Add source")}</a>
        <a className="btn" href={connectionUrl("target")}>{t("Add destination")}</a>
      </nav>
      <form
        onSubmit={(e) => {
          e.preventDefault();
          run.mutate();
        }}
      >
        <section className="panel grid">
          <label>
            {t("Workflow name")}
            <input
              required
              value={name}
              onChange={(e) => title(e.target.value)}
            />
          </label>
          <label>
            {t("Destination schema")}
            <input
              required
              value={schema}
              onChange={(e) => sch(e.target.value)}
            />
          </label>
          <label>
            {t("Source connection")}
            <select
              required
              value={source}
              onChange={(e) => {
                const next = q.data?.find(c => c.id === e.target.value);
                if (!name.trim() && next) title(next.name + " " + t("Warehouse"));
                src(e.target.value);
                pick([]);
              }}
            >
              <option value="">{t("Select a source")}</option>
              {q.data
                ?.filter((c) => c.canRead)
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
            </select>
          </label>
          <label>
            {t("Destination connection")}
            <select
              required
              value={target}
              onChange={(e) => dst(e.target.value)}
            >
              <option value="">{t("Select a destination")}</option>
              {q.data
                ?.filter((c) => c.canWrite)
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
            </select>
          </label>
        </section>
        <section className="panel">
          <div className="toolbar">
            <h2>{t("Source tables")}</h2>
            <input
              placeholder={t("Filter tables")}
              aria-label={t("Filter tables")}
              value={term}
              onChange={(e) => search(e.target.value)}
            />
          </div>
          {objects.data?.truncated && (
            <p>{objects.data.note || "Catalog listing is truncated."}</p>
          )}
          <button
            type="button"
            disabled={!shown.length}
            onClick={() =>
              pick([...new Set([...selected, ...shown.map((o) => o.path)])])
            }
          >
            {t(term || objects.data?.truncated ? "Select all matching" : "Select entire database")}
          </button>
          <button type="button" disabled={!selected.length} onClick={()=>pick([])}>{t("Clear selection")}</button>
          <div className="objects">
            {shown.map((o) => (
              <label key={o.path}>
                <input
                  type="checkbox"
                  checked={selected.includes(o.path)}
                  onChange={(e) =>
                    pick(
                      e.target.checked
                        ? [...selected, o.path]
                        : selected.filter((p) => p !== o.path),
                    )
                  }
                />
                {o.path}
              </label>
            ))}
          </div>
          <p>
            {objects.isFetching
              ? t("Reading catalog…")
              : selected.length + " " + t("selected")}
          </p>
        </section>
        <Err e={q.error ?? objects.error ?? run.error} />
        <button
          className="btn primary"
          disabled={!selected.length || run.isPending}
        >
          {t("Start intelligent discovery")} <ArrowRight size={16} />
        </button>
      </form>
    </>
  );
}
function Details() {
  const { id } = useParams(),
    q = useJobs(),
    conn = useConnections(),
    nav = useNavigate();
  const job = q.data?.find((x) => x.id === id);
  const [dest, setDest] = useState(""),
    [schema, setSchema] = useState(""),
    [agg, setAgg] = useState(false),
    [focus, select] = useState("");
  const target = dest || job?.targetConnectionId || "",
    ns = schema || job?.targetSchema || "";
  const review = useQuery({
    queryKey: ["review", job?.modelId, target, ns, agg],
    enabled: !!job?.modelId && !!target && !!ns && job.status === "Succeeded",
    queryFn: () =>
      api<Review>(
        "/models/" +
          job!.modelId +
          "/review?" +
          new URLSearchParams({ target, schema: ns, aggregates: String(agg) }),
      ),
  });
  const modelPath = "/designer/models/" + job?.modelId;
  const policies = useQuery({
    queryKey: ["guided-policies", job?.modelId, review.data?.revision],
    enabled: !!review.data && !job?.scenarioId,
    queryFn: () => api<WarehouseContract>(modelPath),
  });
  async function reloadPolicies() {
    await review.refetch({throwOnError:true});
    await policies.refetch({throwOnError:true});
  }
  const approve = useMutation({
    mutationFn: () =>
      api<Job>("/models/" + job!.modelId + "/approval", "POST", {
        revision: review.data!.revision,
        target,
        schema: ns,
        aggregates: agg,
      }),
    onSuccess: (j) => {
      client.invalidateQueries({ queryKey: ["jobs"] });
      nav("/job/" + j.id);
    },
  });
  const cancel = useMutation({
    mutationFn: () => api("/jobs/" + id + "/cancel", "POST"),
    onSuccess: () => client.invalidateQueries({ queryKey: ["jobs"] }),
  });
  const graph = useMemo(() => {
    const rows = review.data?.loads ?? [];
    const bySource = new Map(rows.map((row) => [row.source, row.table]));
    const links = rows.flatMap((row) =>
      row.relationships.flatMap((relationship) => {
        const target = bySource.get(relationship.targetSource);
        return target
          ? [{ from: row.table, to: target, label: relationship.cardinality }]
          : [];
      }),
    );
    return {
      items: rows.map((row) => ({
        id: row.table,
        title: row.table,
        kind: row.role,
      })),
      links,
    };
  }, [review.data?.loads]);
  if (!job)
    return (
      <>
        <h1>{t("Job details")}</h1>
        <Err e={q.error} />
        <p>{q.isLoading ? "Loading…" : "Job unavailable."}</p>
      </>
    );
  const loads = review.data?.loads ?? [],
    item = loads.find((l) => l.table === focus) ?? loads[0];
  const entity = policies.data?.model.entities.find(e => e.objectPath === item?.source);
  return (
    <>
      <Link to="/activity">← {t("Activity")}</Link>
      <div className="page-head">
        <h1>{job.modelName}</h1>
        <Badge value={job.status} />
      </div>
      <Err
        e={
          q.error ??
          review.error ??
          approve.error ??
          cancel.error ??
          (job.error ? new Error(job.error) : null)
        }
      />
      <section className="panel">
        <div className="toolbar">
          <h2>{t("Execution")}</h2>
          {["Running", "Queued"].includes(job.status) && (
            <button onClick={() => cancel.mutate()} disabled={cancel.isPending}>
              {t("Cancel job")}
            </button>
          )}
        </div>
        <p>
          {job.progress || job.status} · {date(job.submitted)}
        </p>
        {["Running", "Queued"].includes(job.status) && <progress />}
        {job.scenarioId && job.status === "Succeeded" && (
          <a href={"/api/warehouse/v1/publications/" + id}>
            {t("Open validated manifest")}
          </a>
        )}
        <div className="links">
          {job.generatedPipelines?.map((p, i) => (
            <Link to={"/pipeline/" + p} key={p}>
              Pipeline {i + 1} <ArrowRight size={13} />
            </Link>
          ))}
        </div>
      </section>
      {id && job.scenarioId && <WarehouseExecution jobId={id} running={["Running","Queued"].includes(job.status)}/>}
      {job.scenarioId && job.status === "Succeeded" && id && (
        <Versions id={id} />
      )}
      {job.modelId && job.status === "Succeeded" && (
        <>
          <section className="panel grid">
            <label>
              {t("Destination")}
              <select value={target} onChange={(e) => setDest(e.target.value)}>
                <option value="">{t("Select destination")}</option>
                {conn.data
                  ?.filter((c) => c.canWrite)
                  .map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
              </select>
            </label>
            <label>
              {t("Schema")}
              <input value={ns} onChange={(e) => setSchema(e.target.value)} />
            </label>
            <label className="check">
              <input
                type="checkbox"
                checked={agg}
                onChange={(e) => setAgg(e.target.checked)}
              />
              {t("Include aggregates")}
            </label>
          </section>
          {review.data && (
            <section className="panel">
              <div className="toolbar">
                <h2>{t("Warehouse design")}</h2>
                <a className="btn" href={"/models/"+job.modelId}>{t("Review relationships and policies")}</a>
                <span>{review.data.style}</span>
              </div>
              <Diagram
                items={graph.items}
                links={graph.links}
                onSelect={select}
              />
              <Err e={policies.error} />
              {policies.data && (
                <details>
                  <summary>{t("Data quality and cleansing")} · {policies.data.model.qualityConcerns.length}</summary>
                  <ul>{policies.data.model.qualityConcerns.map((issue,i)=><li key={i}>{issue}</li>)}</ul>
                  <WarehousePolicies key={policies.data.model.updatedAt} data={policies.data} path={modelPath} saved={reloadPolicies} />
                </details>
              )}
              {item && (
                <>
                  <h2>{item.table}</h2>
                  <label>{t("Review table")}
                    <select value={item.table} onChange={e=>select(e.target.value)}>
                      {loads.map(l=><option key={l.table} value={l.table}>{l.table}</option>)}
                    </select>
                  </label>
                  {entity && policies.data && entity.columns.length > 0 && (
                    <details>
                      <summary>{t("Column and refresh policies")}</summary>
                      <p>{entity.refreshReason}</p>
                      <ColumnPolicies key={entity.id+policies.data.model.updatedAt} data={policies.data} path={modelPath} entity={entity} saved={reloadPolicies} />
                    </details>
                  )}
                  <p>
                    {item.grain} · {item.loadMode} / {item.writeMode}
                  </p>
                  <p>
                    {item.operationalAdvice?.preparation}{" "}
                    {item.operationalAdvice?.aggregation}
                  </p>
                  <div className="scroll">
                    <table>
                      <thead>
                        <tr>
                          <th>{t("Source")}</th>
                          <th>{t("Destination")}</th>
                          <th>{t("Type")}</th>
                          <th>{t("Preparation")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {item.columns.map((c) => (
                          <tr key={c.source}>
                            <td>{c.source}</td>
                            <td>{c.target}</td>
                            <td>{c.type}</td>
                            <td>{c.trim ? t("Trim surrounding spaces") : t("Preserve")}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </>
              )}
              <button
                className="btn primary"
                disabled={approve.isPending || review.isFetching || review.isError || policies.isFetching}
                onClick={() => approve.mutate()}
              >
                {t("Approve and publish warehouse")}
              </button>
            </section>
          )}
        </>
      )}
    </>
  );
}
function Pipeline() {
  const { id } = useParams();
  return id ? <PipelineDesigner id={id} /> : null;
}
class EngineeringWorkspace extends HTMLElement {
  private root?: ReturnType<typeof createRoot>;
  connectedCallback() {
    if (this.root) return;
    void i18n.changeLanguage(
      document.documentElement.lang.startsWith("ar") ? "ar" : "en",
    );
    this.root = createRoot(this);
    this.root.render(
      <QueryClientProvider client={client}>
        <Suspense fallback={<p role="status">{t("Loading…")}</p>}>
          {this.dataset.page === "inbox" ? (
            <Inbox />
          ) : this.dataset.page === "dashboards" ? (
            <Dashboards />
          ) : this.dataset.page === "account" ? (
            <Account />
          ) : this.dataset.page === "access-denied" ? (
            <AccessDenied />
          ) : (
            <Suspense fallback={<p role="status">{t("Loading…")}</p>}>
              <HashRouter>
                <Shell />
              </HashRouter>
            </Suspense>
          )}
        </Suspense>
      </QueryClientProvider>,
    );
  }
  disconnectedCallback() {
    this.root?.unmount();
    this.root = undefined;
  }
}
if (!customElements.get("engineering-workspace"))
  customElements.define("engineering-workspace", EngineeringWorkspace);

function RoutedScreen() {
  const location = useLocation();
  if (location.pathname === "/" || location.pathname === "/pricing")
    return <PublicSite pricing={location.pathname === "/pricing"} />;
  const page = location.pathname.split("/").filter(Boolean)[0];
  const objectId = location.pathname.split("/")[2];
  const discussionTypes: Record<string, string> = {
    pipelines: "pipeline",
    prompts: "prompt",
    knowledge: "knowledge",
    "rolling-aggregates": "aggregate",
  };
  function screen() {
    if (matchAnalytics(location.pathname)) return <AnalyticsPage />;
    if (
      designCatalogRoutes.some((route) => matchPath(route, location.pathname))
    )
      return <DesignCatalogScreen path={location.pathname} />;
    if (operationsRoutes.some((route) => matchPath(route, location.pathname)))
      return <OperationsScreen path={location.pathname} />;
    switch (page) {
      case "overview":
        return <HomeOverview />;
      case "guide":
        return <LearningGuide />;
      case "prompts":
        return <Prompts key={objectId} id={objectId} />;
      case "knowledge":
        return <Knowledge key={objectId} id={objectId} />;
      case "notebooks":
        return objectId ? <NotebookEditor id={objectId} /> : <Notebooks />;
      case "admin":
        switch (objectId) {
          case "llm":
            return <LlmSettings />;
          case "ai-usage":
            return <AiUsage />;
          case "users":
            return <AdminUsers />;
        }
        break;
      case "quick-load":
        return <QuickLoad />;
      case "projects":
        if (!objectId) return <Projects />;
        if (objectId === "new") return <ProjectNew />;
        if (location.pathname.endsWith("/git"))
          return <ProjectGit id={objectId} />;
        if (location.pathname.endsWith("/intelligence"))
          return <ProjectIntelligence id={objectId} />;
        return <ProjectDetail id={objectId} />;
      case "pipelines":
        return <PipelineDesigner id={objectId} />;
      case "models":
        return <WarehouseDesigner id={objectId} />;
      case "data-sources":
        return <DataSources />;
      case "account":
        return <Account />;
      case "access-denied":
        return <AccessDenied />;
      case "inbox":
        return <Inbox />;
      case "dashboards":
        return <Dashboards />;
    }
    return <p role="alert">{t("This page is unavailable.")}</p>;
  }
  if (page === "login" || page === "setup")
    return <SignIn setup={page === "setup"} />;
  return (
    <ScreenLinks>
      <ApplicationShell>
        <ScreenBoundary key={location.pathname + location.search}>
          <div className="workspace-content">
            {screen()}
            {objectId &&
              /^[a-f0-9-]{36}$/i.test(objectId) &&
              discussionTypes[page] && (
                <Discussion
                  key={location.pathname}
                  id={objectId}
                  kind={discussionTypes[page]}
                />
              )}
          </div>
        </ScreenBoundary>
      </ApplicationShell>
    </ScreenLinks>
  );
}
const standaloneRoot = document.getElementById("root");
if (standaloneRoot)
  createRoot(standaloneRoot).render(
    <QueryClientProvider client={client}>
      <ScreenBoundary>
        {location.pathname.replace(/\/$/, "") === "/workspace" ? (
          <ApplicationShell>
            <div className="workspace-content">
              <Suspense fallback={<p role="status">{t("Loading…")}</p>}>
                <HashRouter>
                  <Shell />
                </HashRouter>
              </Suspense>
            </div>
          </ApplicationShell>
        ) : (
          <BrowserRouter>
            <Suspense fallback={<p role="status">{t("Loading…")}</p>}>
              <RoutedScreen />
            </Suspense>
          </BrowserRouter>
        )}
      </ScreenBoundary>
    </QueryClientProvider>,
  );
