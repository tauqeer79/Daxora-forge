import { useQuery } from "@tanstack/react-query";
const base = "/api/warehouse/v1";
export type Connection = {
  id: string;
  name: string;
  connectorKey: string;
  catalog?: string;
  canRead: boolean;
  canWrite: boolean;
};
export type Job = {
  historyHours?: number;
  historyDue?: string;
  refreshCron?: string;
  refreshDue?: string;
  scheduledFor?: string;
  previousPublicationId?: string;
  publishing?: boolean;
  stage?: string;
  id: string;
  modelId: string | null;
  modelName: string;
  status: string;
  progress: string;
  error: string;
  submitted: string;
  generatedPipelines: string[];
  scenarioId: string | null;
  targetConnectionId: string;
  targetSchema: string;
};
export type Load = {
  source: string;
  schema: string;
  table: string;
  role: string;
  grain: string;
  loadMode: string;
  writeMode: string;
  columns: {
    source: string;
    target: string;
    type: string;
    key: boolean;
    trim: boolean;
  }[];
  relationships: {
    targetSource: string;
    cardinality: string;
    members: { source: string; target: string }[];
  }[];
  operationalAdvice?: {
    refreshReason: string;
    preparation: string;
    aggregation: string;
  };
};
export type Formula = {output:string;kind:string;value:string;by?:string|null};
export type SummarySelection = {formulas?:Formula[];entityId:string; dimensions:string[]; levels:string[]};
export type SummaryAdvice = SummarySelection & {
  sumInputs?:string[]; preferredLevel?:string|null;estimatedDetailBytes?:number; suggestedMeasures?:Formula[];numericInputs?:string[]; distinctInputs?:string[];
  source:string; name:string; rows:number; complete:boolean; date?:string;
  available:string[]; required:string[]; excluded:string[]; reason:string;
  options:{level:string;groups:number|null;bytes:number|null;reduction:number|null;evidence:string;recommended:boolean}[];
};
export type GuidedClean = {id:string;source:string;operation:string;find?:string;replacement?:string;enabled:boolean};
export type Review = {
  graphBindings?: Record<string,{pipelineId:string;version:number}>;
  branchOutputs?: Record<string,string[]>;
  editableText?: Record<string,string[]>;
  cleaning?: Record<string,GuidedClean[]>;
  usage:string;
  summaries:SummaryAdvice[];
  choices?: {
    entityId: string;
    source: string;
    action: string;
    affected: number;
    checked: number;
    safe: boolean;
    declined?: boolean;
    approved: boolean;
  }[];
  modelId: string;
  revision: string;
  style: string;
  qualityConcerns?: string[];
  loads: Load[];
};
export async function api<T>(
  path: string,
  method = "GET",
  body?: unknown,
): Promise<T> {
  const headers: Record<string, string> = { Accept: "application/json" };
  if (method !== "GET") {
    const session = await api<{ headerName: string; requestToken: string }>(
      "/session",
    );
    headers[session.headerName] = session.requestToken;
    if (!(body instanceof FormData))
      headers["Content-Type"] = "application/json";
  }
  const r = await fetch(base + path, {
    method,
    headers,
    body:
      body instanceof FormData
        ? body
        : body === undefined
          ? undefined
          : JSON.stringify(body),
    credentials: "same-origin",
  });
  if (
    r.redirected ||
    r.status === 401 ||
    r.headers.get("content-type")?.includes("text/html")
  )
    throw Error("Sign in to Daxora ETL to continue.");
  if (!r.ok) {
    const body = await r.text();
    let message = body;
    if (r.headers.get("content-type")?.includes("json")) {
      try {
        const error = JSON.parse(body);
        message =
          typeof error === "string"
            ? error
            : error.detail || error.title || error.message || body;
      } catch {
        /* A proxy may return plain text with a JSON content type. */
      }
    }
    throw Error(String(message || r.status).slice(0, 400));
  }
  return r.status === 204 ? (undefined as T) : await r.json();
}
export const useJobs = (includeJob?: string) =>
  useQuery({
    queryKey: includeJob ? ["jobs", includeJob] : ["jobs"],
    queryFn: () => api<Job[]>(includeJob ? "/jobs?includeJob=" + encodeURIComponent(includeJob) : "/jobs"),
    refetchInterval: (q) =>
      q.state.data?.some((j) => ["Queued", "Running"].includes(j.status))
        ? 2500
        : 15000,
  });
export const useConnections = () =>
  useQuery({
    queryKey: ["connections"],
    queryFn: () => api<Connection[]>("/connections"),
  });
