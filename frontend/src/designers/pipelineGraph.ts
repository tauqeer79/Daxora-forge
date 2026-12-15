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
export function locate(d: Design, id: string) {
  for (const lane of [null, ...d.branches]) {
    const steps = lane?.steps ?? d.steps;
    const index = steps.findIndex((s) => s.id === id);
    if (index >= 0) return { lane, steps, index };
  }
}
