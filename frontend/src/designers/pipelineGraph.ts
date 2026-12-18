import dagre from "@dagrejs/dagre";
import type { PhysicalType } from "./ColumnTypeEditor";
import type { Card, Link } from "./Canvas";
export type Step = {
  id: string;
  kind: number;
  name: string;
  enabled: boolean;
  expression?: string;
  columns?: string[];
  outputColumn?: string;
  other?: { branchId?: string };
  [key: string]: unknown;
};
export type Target = {
  schema: string;
  table: string;
  writeMode: number;
  reconcile?: boolean;
  reconcileColumns?: string[];
  reconcileFailOnMismatch?: boolean;
  [key: string]: unknown;
};
export type Lane = {
  id: string;
  name: string;
  fromBranch: string | null;
  afterStep: string | null;
  steps: Step[];
  target: Target;
  enabled: boolean;
};
export type Mapping = {
  sourceName: string;
  targetName: string;
  targetType: PhysicalType;
  trim: boolean;
  format?: string | null;
  onError: number;
  sourceType: string;
  include: boolean;
  isKey: boolean;
  nullable: boolean;
};
export type Design = {
  id: string;
  name: string;
  description: string;
  updatedAt: string;
  currentVersion: number;
  deployedVersion: number | null;
  source: { objectPath: string; connectionId: string; query?: string | null };
  target: Target;
  loadMode: number;
  lookbackMinutes?: number;
  watermarkColumn: string | null;
  steps: Step[];
  branches: Lane[];
  columns: Mapping[];
  inputs: {
    name: string;
    label: string;
    default?: string | null;
    type?: number;
    required?: boolean;
    choices?: string[];
    help?: string | null;
  }[];
  driftPolicy?: number;
  runInDatabase?: boolean;
  partitionColumn?: string | null;
  freshnessHours?: number | null;
  alertRecipients?: string;
  batchSize?: number | null;
  agentPool?: string;
  report?: { enabled: boolean; recipients: string; title: string; format: number; maxRows: number };
  qualityRules?: QualityRule[];
};
export type QualityRule = {
  id: string;
  name: string;
  kind: number;
  severity: number;
  enabled: boolean;
  columns: string[];
  [key: string]: unknown;
};
export type Document = {
  design: Design;
  canEdit: boolean;
  defaults?: Step;
  canRun?: boolean;
  canDeploy?: boolean;
  canSchedule?: boolean;
  canReset?: boolean;
  kinds: { value: number; name: string }[];
  options?: Record<string, string[]>;
  loadModes: string[];
  writeModes: string[];
};
const MAIN_ID = "00000000-0000-0000-0000-00000000aa01";
export const outputId = (id: string | null) => "out:" + (id ?? "main");
export function pipelineGraph(d: Design, kinds: Document["kinds"]) {
  const cards: Card[] = [
    {
      id: "source",
      title: d.source.objectPath,
      kind: "Source",
      detail: "Column mapping",
    },
  ];
  const links: Link[] = [];
  function edge(source: string, target: string, label?: string) {
    links.push({
      id: source + "/" + target + "/" + (label ?? ""),
      source,
      target,
      label,
    });
  }
  function add(steps: Step[], target: Target, lane: Lane | null) {
    let previous =
      lane?.afterStep ??
      (lane?.fromBranch ? "lane:" + lane.fromBranch : "source");
    if (lane) {
      cards.push({
        id: "lane:" + lane.id,
        title: lane.name,
        kind: "Branch",
        detail: lane.enabled ? "Enabled" : "Disabled",
      });
      edge(previous, "lane:" + lane.id, "Branch");
      previous = "lane:" + lane.id;
    }
    steps.forEach((step) => {
      const kind =
        kinds.find((k) => k.value === step.kind)?.name ?? String(step.kind);
      cards.push({
        id: step.id,
        title: step.name || kind,
        kind,
        detail: step.enabled ? "" : "Disabled",
      });
      edge(previous, step.id);
      if (step.other?.branchId)
        edge(
          outputId(
            step.other.branchId === MAIN_ID ? null : step.other.branchId,
          ),
          step.id,
          "Reads output",
        );
      previous = step.id;
    });
    const id = outputId(lane?.id ?? null);
    cards.push({
      id,
      title: [target.schema, target.table].filter(Boolean).join("."),
      kind: "Destination",
      detail: lane?.name ?? "Main output",
    });
    edge(previous, id);
  }
  add(d.steps, d.target, null);
  d.branches.forEach((b) => add(b.steps, b.target, b));
  return { cards, links };
}
// Trace structural dependencies, including secondary inputs, without executing the draft.
export function downstream(graph: ReturnType<typeof pipelineGraph>, selected: string) {
  const network = new dagre.graphlib.Graph({ directed: true });
  for (const card of graph.cards) network.setNode(card.id, {});
  for (const edge of graph.links) network.setEdge(edge.source, edge.target);
  if (!network.hasNode(selected)) return [];
  const reachable = new Set(dagre.graphlib.alg.preorder(network, [selected]));
  return graph.cards.filter(c => c.id !== selected && reachable.has(c.id));
}
export function locate(d: Design, id: string) {
  for (const lane of [null, ...d.branches]) {
    const steps = lane?.steps ?? d.steps;
    const index = steps.findIndex((s) => s.id === id);
    if (index >= 0) return { lane, steps, index };
  }
}

// Convert a React Flow gesture into the engine's ordered lists, branch anchors or
// additional input reference. Never persist a second, independently editable edge list.
export function reconnect(d: Design, kinds: Document["kinds"], source: string, target: string) {
  if (source === target) throw Error("A node cannot feed itself.");
  const from=locate(d,source), to=locate(d,target);
  const origins=[null,...d.branches];
  const parent=from ? from.lane : origins.find(b=>source===(b?"lane:"+b.id:"source"));
  const output=origins.find(b=>source===outputId(b?.id??null));
  const branch=d.branches.find(b=>target==="lane:"+b.id);
  const sink=origins.find(b=>target===outputId(b?.id??null));
  if (output!==undefined && to) {
    const item=to.steps[to.index];
    if(!["Lookup","Union"].includes(kinds.find(k=>k.value===item.kind)?.name??""))
      throw Error("Connect an output to a lookup or union to supply its second input.");
    if(output===to.lane)throw Error("Choose an output from a different branch.");
    item.other={branchId:output?.id??MAIN_ID};
  } else if(branch && parent!==undefined){
    branch.fromBranch=parent?.id??null;
    branch.afterStep=from?source:null;
  } else if(to && parent!==undefined) {
    const [item]=to.steps.splice(to.index,1);
    const list=parent?.steps??d.steps;
    list.splice(from?list.findIndex(s=>s.id===source)+1:0,0,item);
    for(const child of d.branches) if(child.afterStep===item.id) child.fromBranch=parent?.id??null;
  } else if(from && sink!==undefined){
    if(sink===from.lane) from.steps.push(...from.steps.splice(from.index,1));
    else if(sink){sink.fromBranch=from.lane?.id??null;sink.afterStep=source;}
    else throw Error("The main destination must remain on the main path.");
  } else throw Error("Connect a source or step to a transformation, branch or destination.");
  const graph=new dagre.graphlib.Graph();
  for(const b of d.branches)graph.setEdge(b.fromBranch??MAIN_ID,b.id);
  for(const b of origins)for(const step of b?.steps??d.steps)
    if(step.other?.branchId)graph.setEdge(step.other.branchId,b?.id??MAIN_ID);
  if(!dagre.graphlib.alg.isAcyclic(graph))throw Error("This connection would create a circular branch dependency.");
}
