import { PagedTable } from "./PagedTable";
import {
  WarehousePolicies,
  ColumnPolicies,
} from "./designers/WarehousePolicies";
import type { Contract as WarehouseContract } from "./designers/WarehouseDesigner";
import { WarehouseExecution } from "./WarehouseExecution";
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
import { lazy, Suspense, useState, useEffect, useMemo, useRef } from "react";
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
  AlertCircle,
  Table2,
  Wand2,
  ClipboardCheck,
  SlidersHorizontal,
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
import { api, useJobs, useConnections, type Job, type Review, type SummarySelection } from "./api";
import { SummaryCard } from "./SummaryCard";

import "./style.css";
import "./guided.css";
import { Definition, Hint, Ready } from "./GuidePanels";
import { Preparation } from "./Automation";
import type { Document as PipelineDocument } from "./designers/pipelineGraph";

function SavedPlan({id,index}:{id:string;index:number}) {
  const [open,expand]=useState(false);
  const {data,error,isFetching}=useQuery({
    queryKey:["designer-pipeline",id], enabled:open,
    queryFn:()=>api<PipelineDocument>("/designer/pipelines/"+id),
  });
  const d=data?.design;
  return <details onToggle={event=>expand(event.currentTarget.open)}>
    <summary>{d?.name || t("Pipeline")+" "+(index+1)}</summary>
    {error ? <p role="alert">{error.message}</p> : isFetching ? <p role="status">{t("Loading")}</p> : d && <>
      <p>{t("Saved version")} {d.currentVersion} · {t("Deployed version")} {d.deployedVersion??"–"}</p>
      {[null,...d.branches].map(b=><section key={b?.id??"main"}>
        <strong>{b?.name??d.source.objectPath} → {(b?.target??d.target).table}</strong>
        {b&&!b.enabled&&<span> · {t("Disabled")}</span>}
        <ol>{(b?.steps??d.steps).map(s=><li key={s.id}>{data?.kinds.find(k=>k.value===s.kind)?.name} · {s.name} {s.columns?.join(", ")} {s.outputColumn} {!s.enabled&&t("Disabled")}</li>)}</ol>
      </section>)}
    </>}
    <Link to={"/pipeline/"+id}>{t("Open designer")} <ArrowRight size={13}/></Link>
  </details>;
}
import dagre from "@dagrejs/dagre";
function Stages({ step }: { step: number }) {
  const icons = [Database, Table2, Wand2, ClipboardCheck, Layers];
  return (
    <ol className="ux-stages" aria-label={t("Warehouse progress")}>
      {["Connect", "Select tables", "Analyze", "Review", "Publish"].map(
        (label, i) => {
          const Icon = i < step ? CheckCircle2 : icons[i];
          return <li
            key={label}
            aria-current={i === step ? "step" : undefined}
            className={i < step ? "ux-done" : ""}
          >
            <span><Icon size={16} aria-hidden="true" /></span>
            {t(label)}
          </li>;
        },
      )}
    </ol>
  );
}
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
const Canvas = lazy(() =>
  import("./designers/Canvas").then((module) => ({ default: module.Canvas })),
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
          {t("Create data warehouse")}
        </Link>
      </div>
      <Err e={jobs.error ?? conn.error} />
      {!all && !jobs.isLoading && !jobs.error && !list.length ? (
        <section className="panel ux-intro">
          <h2>{t("Build your first warehouse")}</h2>
          <p>{t("Choose your data and where to save it. Review the plan before anything is published.")}</p>
          <Stages step={0} />
        </section>
      ) : !all && (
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
      {(all || !!list.length || jobs.isLoading) && <section className="panel">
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
        {!!matches.length && <div className="scroll">
          <PagedTable>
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
          </PagedTable>
        </div>}
        {!matches.length && !jobs.error && (
          <p>{t(jobs.isLoading ? "Loading jobs…" : term ? "No matching jobs." : "Your warehouse runs will appear here.")}</p>
        )}
      </section>}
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
      <Err e={q.error} />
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
              {t(test.isPending && test.variables === c.id ? "Testing connection…" : "Test connection")}
            </button>
            {test.variables === c.id && (test.data || test.error) && (
              <div className="ux-connection-result" role={test.data?.success ? "status" : "alert"}>
                {test.data?.success ? <CheckCircle2 size={18}/> : <AlertCircle size={18}/>}
                <div><strong>{t(test.data?.success ? "Connected" : "Connection failed")}</strong>
                  <div>{test.error?.message || test.data?.message}</div>
                </div>
              </div>
            )}
          </section>
        ))}
      </div>
    </>
  );
}
function Discover() {
  const q = useConnections(),
    nav = useNavigate();
  const params = new URLSearchParams(window.location.search);
  const [source, src] = useState(params.get("source") ?? ""),
    [target, dst] = useState(params.get("target") ?? ""),
    [customName, title] = useState(params.get("workflow") ?? ""),
    [schema, sch] = useState(params.get("schema") ?? "warehouse"),
    [term, search] = useState(""),
    [selected, pick] = useState<string[]>([]);
  const [slot, setSlot] = useState<1 | 2>();
  const [wantSummaries,requestSummaries]=useState(false);
  const [wantForecast,requestForecast]=useState(false);
  const [advanced, mode] = useState(false);
  const sourceName = q.data?.find((c) => c.id === source)?.name;
  const name =
    customName || (sourceName ? sourceName + " " + t("Warehouse") : "");
  const ready = !!source && !!target;
  function choose(id: string) {
    src(id);
    pick([]);
    search("");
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
  const selectedPaths = new Set(selected);
  const matched = shown.filter(o => selectedPaths.has(o.path)).length;
  const run = useMutation({
    mutationFn: () =>
      api<Job>("/discovery", "POST", {
        name: name.trim(),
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
      nav("/job/" + j.id, { state: { advanced, wantSummaries, wantForecast } });
    },
  });
  return (
    <>
      <div className="page-head">
        <h1>{t("Create data warehouse")}</h1>
        <button aria-pressed={advanced} onClick={() => mode(!advanced)}>
          <SlidersHorizontal size={16} /> {t(advanced ? "Guided mode" : "Advanced engineering")}
        </button>
      </div>
      <Stages step={ready && !slot ? 1 : 0} />
      {slot && (
        <div className="ux-add">
          <DataSources
            key={slot}
            slot={slot}
            done={(id) => {
              if (id) {
                if (slot === 1) choose(id);
                else dst(id);
              }
              setSlot(undefined);
            }}
          />
        </div>
      )}
      <form
        hidden={!!slot}
        onSubmit={(e) => {
          e.preventDefault();
          if (
            ready &&
            name.trim() &&
            schema.trim() &&
            selected.length &&
            !run.isPending
          )
            run.mutate();
        }}
      >
        <section className="panel ux-pair">
          <div>
            <label>
              {t("Source connection")}
              <select
                required
                value={source}
                onChange={(e) => choose(e.target.value)}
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
            <button
              type="button"
              className="ux-addbtn"
              onClick={() => setSlot(1)}
            >
              + {t("Add source")}
            </button>
          </div>
          <div>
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
            <button
              type="button"
              className="ux-addbtn"
              onClick={() => setSlot(2)}
            >
              + {t("Add destination")}
            </button>
          </div>
        </section>
        <details className="ux-options" open={advanced}>
          <summary>
            {t("Warehouse settings")} · {name || t("Automatic")} / {schema}
          </summary>
          <div className="ux-pair">
            <label>
              {t("Workflow name")}
              <input value={name} onChange={(e) => title(e.target.value)} />
            </label>
            <label>
              {t("Destination schema")}
              <input value={schema} onChange={(e) => sch(e.target.value)} />
            </label>
          </div>
          <a href="/models/new" target="_blank" rel="noopener">
            {t("Advanced engineering")} ↗
          </a>
        </details>
        {ready && (
          <section className="panel">
            <div className="toolbar">
              <h2>
                {t("Source tables")}{" "}
                <Hint text="Select only the tables you want to include. The source stays unchanged." />
              </h2>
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
              disabled={!shown.length || matched === shown.length}
              onClick={() =>
                pick([...new Set([...selected, ...shown.map((o) => o.path)])])
              }
            >
              {t(
                term || objects.data?.truncated
                  ? "Select all matching"
                  : "Select entire database",
              )}
            </button>
            <button
              type="button"
              disabled={!selected.length}
              onClick={() => pick([])}
            >
              {t("Clear selection")}
            </button>
            {term && <button type="button" onClick={() => search("")}>{t("Show all tables")}</button>}
            {term && !shown.length && !objects.isFetching && <p role="status">{t("No matching tables")}</p>}
            <div className="objects">
              {shown.map((o) => (
                <label key={o.path}>
                  <input
                    type="checkbox"
                    checked={selectedPaths.has(o.path)}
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
            <p role="status">
              {objects.isFetching
                ? t("Reading catalog…")
                : selected.length + " " + t("selected")}
              {selected.length > matched && <strong> · {selected.length - matched} {t("outside this filter")}</strong>}
            </p>
          </section>
        )}
        {ready && <div className="toolbar">
          <label className="check"><input type="checkbox" checked={wantSummaries} onChange={e=>requestSummaries(e.target.checked)}/>{t("Suggest dashboard summaries")}</label>
          <label className="check"><input type="checkbox" checked={wantForecast} onChange={e=>requestForecast(e.target.checked)}/>{t("Plan a forecast after publication")}</label>
        </div>}
        <Err e={q.error ?? objects.error ?? run.error} />
        {ready && (!name.trim() || !schema.trim()) && <p role="alert">{t("Enter a workflow name and destination schema in Warehouse settings.")}</p>}
        {ready && (
          <button
            className="btn primary"
            disabled={
              !selected.length ||
              !name.trim() ||
              !schema.trim() ||
              run.isPending
            }
          >
            {t("Start intelligent discovery")} <ArrowRight size={16} />
          </button>
        )}
      </form>
    </>
  );
}
function Details() {
  const { id } = useParams(),
    q = useJobs(id),
    conn = useConnections(),
    nav = useNavigate();
  const job = q.data?.find((x) => x.id === id);
  const guidedState = useLocation().state;
  const [engineering, engineer] = useState(!!guidedState?.advanced);
  const [edge, setEdge] = useState("");
  useEffect(() => {
    setDest(undefined);
    setSchema(undefined);
    select("");
    setEdge("");
    engineer(!!guidedState?.advanced);
  }, [id, guidedState]);
  const [dest, setDest] = useState<string>(),
    [schema, setSchema] = useState<string>(),
    [summaryChoice, setSummaryChoice] = useState<{key:string;enabled:boolean}>(),
    [focus, select] = useState("");
  const target = dest ?? job?.targetConnectionId ?? "",
    ns = schema ?? job?.targetSchema ?? "";
  const summaryKey = JSON.stringify(["warehouse-summaries", id, job?.modelId, target, ns]);
  const agg = summaryChoice?.key === summaryKey ? summaryChoice.enabled : (() => {
    try { return sessionStorage.getItem(summaryKey) === "yes"; } catch { return false; }
  })();
  function setAgg(enabled:boolean) {
    setSummaryChoice({key:summaryKey,enabled});
    try {
      if(enabled) sessionStorage.setItem(summaryKey,"yes");
      else sessionStorage.removeItem(summaryKey);
    } catch { /* Session storage is optional. The current review still works. */ }
  }
  const review = useQuery({
    queryKey: ["review", job?.modelId, target, ns, agg],
    refetchOnWindowFocus: "always",
    enabled:
      !job?.publishing &&
      !job?.scenarioId &&
      !!job?.modelId &&
      !!target &&
      !!ns.trim() &&
      job.status === "Succeeded",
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
    refetchOnWindowFocus: "always",
    enabled: !!review.data && !job?.scenarioId && job?.status === "Succeeded",
    queryFn: () => api<WarehouseContract>(modelPath),
  });
  async function reloadPolicies() {
    await review.refetch({ throwOnError: true });
    await policies.refetch({ throwOnError: true });
  }
  const analytics = useMutation({
    mutationFn: async ({usage,selections}:{usage:string;selections:SummarySelection[]}) => {
      const current=review.data!;
      await api("/models/"+current.modelId+"/analytics","PUT",{revision:current.revision,preferences:{usage,selections,approveDetailLoss:usage==="SummaryOnly"}});
      await client.invalidateQueries({queryKey:["review",current.modelId],refetchType:"none"});
      const refreshed=await review.refetch({throwOnError:true});
      setAgg(usage!=="Detail" && !!refreshed.data?.summaries.some(s=>s.levels.length>0));
    }
  });
  // Share the editor query. Do not publish a stale plan when the user came here
  // specifically to review a saved version.
  const incomingId: string | undefined = guidedState?.importPipeline;
  const incoming = useQuery({
    queryKey: ["review-pipeline", incomingId],
    enabled: !!incomingId,
    queryFn: () => api<import("./designers/pipelineGraph").Document>("/designer/pipelines/" + incomingId),
  });
  const version = incoming.data?.design.currentVersion;
  const decisionKey = JSON.stringify([id, incomingId, version, review.data?.revision]);
  const [declined, decline] = useState("");
  const pendingVersion = !!incomingId && declined !== decisionKey &&
    (incoming.isFetching || incoming.isError || !Object.values(review.data?.graphBindings ?? {})
        .some(pin => pin.pipelineId === incomingId && pin.version === version));
  const initializedSummary=useRef("");
  useEffect(()=>{
    const current=review.data;
    if(current?.usage==="SummaryOnly" && !agg){setAgg(true);return;}
    if(!guidedState?.wantSummaries || !current || initializedSummary.current===current.modelId ||
       analytics.isPending || current.usage==="Detail" || !current.summaries?.some(s=>s.levels.length))return;
    initializedSummary.current=current.modelId;
    analytics.mutate({usage:current.usage,selections:current.summaries.map(({entityId,dimensions,levels,formulas})=>({entityId,dimensions,levels,formulas}))});
  },[guidedState?.wantSummaries,review.data]);
  const [dirtyReview, setDirtyReview] = useState("");
  const approve = useMutation({
    mutationFn: () =>
      api<Job>("/models/" + job!.modelId + "/approval", "POST", {
        revision: review.data!.revision,
        target,
        schema: ns,
        aggregates: review.data!.usage==="SummaryOnly" || agg,
      }),
    onSuccess: (j) => {
      client.invalidateQueries({ queryKey: ["jobs"] });
      nav("/job/" + j.id, {state:{wantForecast:guidedState?.wantForecast}});
    },
  });
  const cancel = useMutation({
    mutationFn: () => api("/jobs/" + id + "/cancel", "POST"),
    onSuccess: () => client.invalidateQueries({ queryKey: ["jobs"] }),
  });
  const graph = useMemo(() => {
    const rows = review.data?.loads ?? [];
    const bySource = new Map(
      rows
        .filter((row) => row.role !== "Aggregate")
        .map((row) => [row.source, row.table]),
    );
    const links = rows.flatMap((row) =>
      row.relationships.flatMap((relationship) => {
        const target = bySource.get(relationship.targetSource);
        return target
          ? [
              {
                from: row.table,
                to: target,
                label: relationship.cardinality,
                members: relationship.members,
                fromPath: row.source,
                toPath: relationship.targetSource,
              },
            ]
          : [];
      }),
    );
    const network = new dagre.graphlib.Graph();
    rows.forEach((r) => network.setNode(r.table, {}));
    links.forEach((l) => network.setEdge(l.from, l.to));
    return {
      groups: dagre.graphlib.alg.components(network),
      items: rows.map((row) => ({
        id: row.table,
        title: row.table,
        kind: row.role,
        detail: row.grain,
        columns: row.columns.map(
          (c) => (c.key ? "🔑 " : "") + c.target + " · " + c.type,
        ),
      })),
      links: links.map((l, i) => ({
        ...l,
        id: String(i),
        source: l.from,
        target: l.to,
      })),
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
  const entity = policies.data?.model.entities.find(
    (e) => e.objectPath === item?.source,
  );
  const reviewing =
    !job.publishing &&
    !job.scenarioId &&
    job.status === "Succeeded" &&
    !!job.modelId;
  const model = policies.data?.model;
  const proposals =
    model?.relationships.filter(
      (r) => policies.data?.statuses[r.status] === "Proposed",
    ) ?? [];
  const issues = [
    ...new Set([
      ...(model?.qualityConcerns || []),
      ...(review.data?.qualityConcerns || []),
    ]),
  ];
  const trimmed = loads.flatMap((l) => l.columns.filter((c) => c.trim)).length;
  const refresh = [
    ...new Set(loads.map((l) => l.loadMode + " / " + l.writeMode)),
  ];
  const relationship = graph.links.find((l) => l.id === edge);
  const editor = "/models/" + job.modelId;
  const relation =
    proposals.find((r) => r.id === edge) ??
    (relationship &&
      model?.relationships.find((r) => {
        const from = model.entities.find((e) => e.id === r.fromEntityId);
        const to = model.entities.find((e) => e.id === r.toEntityId);
        return (
          from?.objectPath === relationship.fromPath &&
          to?.objectPath === relationship.toPath &&
          relationship.members.some(
            (m) => m.source === r.fromColumn && m.target === r.toColumn,
          )
        );
      }));
  const policyUrl = relation ? editor + "?relationship=" + relation.id : editor;
  const publishing =
    job.publishing || job.scenarioId || job.generatedPipelines?.length;

  const refreshReview = () => {
    if (reviewing) void reloadPolicies().catch(() => {});
  };

  return (
    <>
      <Stages step={publishing ? 4 : reviewing ? 3 : 2} />
      <Link to="/activity">← {t("Activity")}</Link>
      <div className="page-head">
        <h1>{job.modelName}</h1>
        {reviewing ? (
          <button
            aria-pressed={engineering}
            onClick={() => engineer(!engineering)}
          >
            {t(engineering ? "Guided mode" : "Advanced engineering")}
          </button>
        ) : (
          <Badge value={job.status} />
        )}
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
      {job.scenarioId && job.status === "Succeeded" && (
        <Ready
          forecast={!!guidedState?.wantForecast}
          key={job.id}
          job={job}
          connection={conn.data?.find((c) => c.id === job.targetConnectionId)}
        />
      )}
      {!reviewing && !(job.scenarioId && job.status === "Succeeded") && (
        <section className="panel">
          <div className="toolbar">
            <h2>{t(job.stage || (publishing ? "Publish" : "Analyze"))}</h2>
            {["Running", "Queued"].includes(job.status) && (
              <button
                onClick={() => cancel.mutate()}
                disabled={cancel.isPending}
              >
                {t("Cancel job")}
              </button>
            )}
          </div>
          <p>{job.progress || t(job.status)}</p>
          {["Running", "Queued"].includes(job.status) && <progress />}
          {!!job.generatedPipelines?.length && (
            <details>
              <summary>
                {t("Generated pipelines")} · {job.generatedPipelines.length}
              </summary>
              <div className="links">
                {job.generatedPipelines?.map((p, i) => (
                  <SavedPlan key={p} id={p} index={i}/>
                ))}
              </div>
            </details>
          )}
        </section>
      )}
      {id && job.scenarioId && (
        <WarehouseExecution
          jobId={id}
          running={["Running", "Queued"].includes(job.status)}
        />
      )}
      {job.scenarioId && job.status === "Succeeded" && id && (
        <details>
          <summary>{t("Warehouse versions")}</summary>
          <Versions id={id} />
        </details>
      )}
      {reviewing && (
        <>
          <details className="ux-options" open={engineering || !target || !ns}>
            <summary>
              {t("Destination")} ·{" "}
              {conn.data?.find((c) => c.id === target)?.name} / {ns} ·{" "}
              {t(review.data?.usage==="SummaryOnly"?"Summaries only":agg ? "Include aggregates" : "No aggregate tables")}
            </summary>
            <section className="panel grid">
              <label>
                {t("Destination")}
                <select
                  value={target}
                  onChange={(e) => setDest(e.target.value)}
                >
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
            </section>
          </details>
          {review.data?.summaries?.length ? <SummaryCard review={review.data} enabled={agg}
            busy={analytics.isPending || review.isFetching || approve.isPending}
            onDisable={()=>{analytics.reset();setAgg(false)}} save={analytics.mutate}/> : null}
          {analytics.error && <p role="alert">{analytics.error.message}</p>}
          {review.isLoading && <p role="status">{t("Preparing review…")}</p>}
          {review.data && (
            <section className="panel">
              <div className="ux-metrics">
                {[
                  [loads.length, t("Tables")],
                  [graph.groups.length, t("Connected groups")],
                  [graph.links.length, t("Relationships")],
                  [policies.data ? issues.length : "…", t("Quality concerns")],
                ].map(([v, k]) => (
                  <div key={k}>
                    <strong>{v}</strong> {k}
                  </div>
                ))}
              </div>
              <div className="ux-recap">
                <div>
                  <b>{t("Warehouse design")}</b> {review.data.style}
                </div>
                <div>
                  <b>
                    {t("Refresh")}{" "}
                    <Hint text="Full reads all rows. Upsert updates matching keys and adds new rows." />
                  </b>{" "}
                  {refresh.join(", ")}
                </div>
                <div>
                  <b>{t("Cleansing")}</b>{" "}
                  {trimmed
                    ? t("Trim surrounding spaces") + " · " + trimmed
                    : t("Preserve source text")}
                </div>
                <div>
                  <b>
                    {t("Aggregation")}{" "}
                    <Hint text="Summary tables group compatible measures. Review the grain before enabling them." />
                  </b>{" "}
                  {t(review.data?.usage==="SummaryOnly"?"Summaries only":agg ? "Include aggregates" : "No aggregate tables")}
                </div>
              </div>
              {(issues.length > 0 || proposals.length > 0) && (
                <div role="alert" className="notice ux-warn">
                  {issues.slice(0, 3).map((s) => (
                    <p key={s}>{s}</p>
                  ))}
                  {issues.length > 3 && (
                    <details>
                      <summary>
                        {t("All quality concerns")} ({issues.length})
                      </summary>
                      {issues.slice(3).map((s) => (
                        <p key={s}>{s}</p>
                      ))}
                    </details>
                  )}
                  {!!proposals.length && (
                    <details>
                      <summary>
                        {t("Proposed relationships")} · {proposals.length}
                      </summary>
                      {proposals.map((r) => {
                        const source = model?.entities.find(
                          (e) => e.id === r.fromEntityId,
                        );
                        const parent = model?.entities.find(
                          (e) => e.id === r.toEntityId,
                        );
                        const row = loads.find(
                          (l) => l.source === source?.objectPath,
                        );
                        return (
                          row && (
                            <button
                              key={r.id}
                              onClick={() => {
                                setEdge(r.id);
                                select(row.table);
                                requestAnimationFrame(() =>
                                  document
                                    .querySelector(".ux-work aside")
                                    ?.scrollIntoView({ block: "nearest" }),
                                );
                              }}
                            >
                              {source?.friendlyName}.{r.fromColumn} →{" "}
                              {parent?.friendlyName}.{r.toColumn}
                            </button>
                          )
                        );
                      })}
                    </details>
                  )}
                </div>
              )}
              <Err e={policies.error} />
              {model && policies.data?.canEdit && (
                <Preparation
                  importPipeline={guidedState?.importPipeline}
                  importTable={guidedState?.importTable}
                  sources={model.entities.map(e=>({id:e.id,path:e.objectPath}))}
                  key={review.data.revision}
                  onDirty={(dirty) => setDirtyReview(dirty ? review.data!.revision : "")}
                  review={review.data}
                  path={modelPath}
                  target={target}
                  schema={ns}
                  done={reloadPolicies}
                  labels={Object.fromEntries(
                    model.entities.map((e) => [e.id, e.friendlyName]),
                  )}
                />
              )}
              {model && (
                <details className="ux-reasons">
                  <summary>{t("Why this design?")}</summary>
                  <p>{model.aiStyleReasoning || model.styleReason}</p>
                  {loads.map((l) => (
                    <p key={l.table}>
                      <b>{l.table}</b> {l.operationalAdvice?.refreshReason}{" "}
                      {l.operationalAdvice?.preparation}
                    </p>
                  ))}
                  {[
                    ...new Set(
                      loads
                        .map((l) => l.operationalAdvice?.aggregation)
                        .filter(Boolean),
                    ),
                  ].map((a) => (
                    <p key={a}>{a}</p>
                  ))}
                </details>
              )}
              {pendingVersion && <div className="ux-actions" role="status">
                <button type="button" onClick={()=>{document.getElementById("saved-graph")?.scrollIntoView({block:"center"});}}>
                  {t("Review the saved version before publishing")}
                </button>
                <button type="button" disabled={incoming.isFetching} onClick={()=>decline(decisionKey)}>
                  {t("Keep the current plan instead")}
                </button>
              </div>}
              <div className="ux-actions">
                <button
                  className="btn primary"
                  disabled={
                    pendingVersion || !loads.length ||
                    !policies.data ||
                    policies.isError ||
                    dirtyReview === review.data.revision || approve.isPending || analytics.isPending || analytics.isError ||
                    review.isFetching ||
                    review.isError ||
                    policies.isFetching
                  }
                  onClick={() => approve.mutate()}
                >
                  {t("Approve and publish warehouse")}
                </button>
                <a target="_blank" rel="noopener" href={editor}>
                  {t("Review relationships and policies")} ↗
                </a>
                {engineering && (
                  <button onClick={refreshReview}>
                    {t("Reload recommendations")}
                  </button>
                )}
              </div>
              <div
                className={
                  "ux-work" + (focus || engineering ? " ux-split" : "")
                }
              >
                <Canvas
                  key={job.modelId}
                  inspectorOpen={!!focus || engineering}
                  cards={graph.items}
                  links={graph.links}
                  selected={focus}
                  onSelect={(id) => {
                    select(id);
                    setEdge("");
                  }}
                  onEdge={(id) => {
                    setEdge(id);
                    select(graph.links.find((l) => l.id === id)?.from ?? "");
                  }}
                />
                <aside hidden={!focus && !engineering}>
                  {focus && (
                    <button
                      onClick={() => {
                        select("");
                        setEdge("");
                        engineer(false);
                      }}
                    >
                      {t("Close")}
                    </button>
                  )}
                  {relationship && (
                    <p>
                      {relationship.from} → {relationship.to} ·{" "}
                      {relationship.label}
                      <br />
                      {relationship.members
                        .map((m) => m.source + " → " + m.target)
                        .join(", ")}
                      <br />{" "}
                      <a href={policyUrl} target="_blank" rel="noopener">
                        {t("Edit relationships")} ↗
                      </a>
                    </p>
                  )}
                  {engineering && (
                    <details>
                      <summary>{t("Connected groups")}</summary>
                      {graph.groups.map((group) => (
                        <p key={group[0]}>{group.join(" · ")}</p>
                      ))}
                    </details>
                  )}
                  {policies.data && (
                    <details>
                      <summary>
                        {t("Data quality and cleansing")} ·{" "}
                        {policies.data.model.qualityConcerns.length}
                      </summary>
                      <ul>
                        {policies.data.model.qualityConcerns.map((issue, i) => (
                          <li key={i}>{issue}</li>
                        ))}
                      </ul>
                      <WarehousePolicies
                        key={policies.data.model.updatedAt}
                        data={policies.data}
                        path={modelPath}
                        saved={reloadPolicies}
                      />
                    </details>
                  )}
                  {item && (
                    <>
                      <h2>{item.table}</h2>
                      {entity && policies.data && (
                        <Definition
                          key={entity.id + policies.data.model.updatedAt + edge}
                          entity={entity}
                          data={policies.data}
                          relation={relation}
                          path={modelPath}
                          done={reloadPolicies}
                        />
                      )}
                      <label>
                        {t("Review table")}
                        <select
                          value={item.table}
                          onChange={(e) => {
                            select(e.target.value);
                            setEdge("");
                          }}
                        >
                          {loads.map((l) => (
                            <option key={l.table} value={l.table}>
                              {l.table}
                            </option>
                          ))}
                        </select>
                      </label>
                      {entity && policies.data && entity.columns.length > 0 && (
                        <details>
                          <summary>{t("Column and refresh policies")}</summary>
                          {item.operationalAdvice?.refreshReason && (
                            <p>
                              <b>{t("Suggested refresh")}</b> ·{" "}
                              {item.operationalAdvice.refreshReason}
                            </p>
                          )}
                          <ColumnPolicies
                            key={entity.id + policies.data.model.updatedAt}
                            data={policies.data}
                            path={modelPath}
                            entity={entity}
                            saved={reloadPolicies}
                          />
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
                        <PagedTable>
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
                                <td>
                                  {c.trim
                                    ? t("Trim surrounding spaces")
                                    : t("Preserve")}
                                </td>
                              </tr>
                            ))}
                          </tbody>
                        </PagedTable>
                      </div>
                    </>
                  )}
                </aside>
              </div>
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
