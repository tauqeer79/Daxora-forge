export type Measure = {
  column: string | null;
  agg: number;
  label: string | null;
};
export type Filter = { column: string; op: number; value: string };
export type Chart = {
  id: string;
  projectId: string | null;
  name: string;
  description: string;
  connectionId: string;
  objectPath: string;
  type: number;
  x: string | null;
  xTitle: string | null;
  grain: number;
  series: string | null;
  measures: Measure[];
  filters: Filter[];
  sortByValue: boolean;
  descending: boolean;
  topN: number | null;
  showLabels: boolean;
  allowPartialData: boolean;
};
export type Catalog = {
  types: string[];
  aggregations: string[];
  grains: string[];
  operators: string[];
  template: Chart;
};
export type Column = {
  name: string;
  kind: number;
  distinct: number;
  topValues: string[];
};
export type Computed = {
  option: Record<string, unknown>;
  columns: string[];
  rows: unknown[][];
  kpi: number | null;
  kpiLabel: string;
  sourceRows: number;
  truncated: boolean;
  note: string | null;
};
export type Tile = { chartId: string; width: number; height: number };
export type Board = {
  id: string;
  name: string;
  description: string;
  tiles: Tile[];
  filterColumns: string[];
  refreshMinutes: number;
  canEdit: boolean;
  charts: Chart[];
};
export const base = "/analytics/charts";
export const zeroGuid = "00000000-0000-0000-0000-000000000000";
