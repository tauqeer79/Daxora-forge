import { useId, useState, useEffect } from "react";
import { t } from "../i18n";
import type { Step } from "./pipelineGraph";

type Field = [key: string, label: string, control?: string];
const columns: Field = ["columns", "Columns", "list"];
const expression: Field = ["expression", "Expression", "code"];
const output: Field = ["outputColumn", "Output column"];
const delimiter: Field = ["delimiter", "Delimiter"];
const outputs: Field = ["outputColumns", "Output columns", "list"];
const fuzzy: Field[] = [
  ["fuzzy", "Fuzzy matching", "bool"],
  ["fuzzyThreshold", "Minimum similarity", "number"],
];
const fields: Record<string, Field[]> = {
  Filter: [expression],
  Derive: [expression, output, ["outputType", "Output type", "type"]],
  Rule: [expression, ["ruleAction", "When the rule fails", "onError"]],
  Select: [columns],
  Rename: [["renames", "Renames", "rows"]],
  Convert: [["converts", "Conversions", "rows"]],
  Clean: [
    columns,
    ["trim", "Trim spaces", "bool"],
    ["case", "Letter case", "textCase"],
    ["find", "Find text"],
    ["replaceWith", "Replacement text"],
    ["cleanOptions", "Cleansing options", "list"],
  ],
  NullHandling: [
    columns,
    ["nullAction", "Missing value action", "nullAction"],
    ["nullValue", "Replacement value"],
  ],
  Split: [columns, delimiter, outputs],
  Merge: [columns, delimiter, output],
  Deduplicate: [
    columns,
    ["keepLast", "Keep last occurrence", "bool"],
    ...fuzzy,
    ["fuzzyMark", "Keep all rows and mark match groups", "bool"],
  ],
  Sort: [["sortKeys", "Sort keys", "rows"]],
  Aggregate: [
    ["columns", "Group by", "list"],
    ["aggregates", "Aggregations", "rows"],
  ],
  Lookup: [
    ["joinType", "Join type", "join"],
    ["keys", "Join keys", "rows"],
    ["bringColumns", "Columns to bring", "rows"],
    ["requireUniqueLookup", "Require a unique lookup match", "bool"],
    ["preserveKeyText", "Preserve key text", "bool"],
    ...fuzzy,
    ["nearest", "Nearest location", "bool"],
    ["maxKm", "Maximum distance in kilometres", "number"],
    ["distanceColumn", "Distance column"],
    ["asOfLeft", "Event time column"],
    ["asOfRight", "Lookup time column"],
  ],
  Unpivot: [columns, outputs],
  Pivot: [
    ["columns", "Group by", "list"],
    ["pivotColumn", "Pivot column"],
    ["valueColumn", "Value column"],
    ["pivotFunction", "Function", "aggregate"],
    ["pivotValues", "Pivot values", "list"],
  ],
  Window: [
    ["columns", "Partition by", "list"],
    ["sortKeys", "Sort keys", "rows"],
    ["windows", "Window calculations", "rows"],
  ],
  AiEnrich: [
    columns,
    output,
    ["aiTask", "AI task", "aiTask"],
    ["aiLabels", "Allowed labels or fields", "list"],
    ["aiInstructions", "Instructions", "code"],
    ["aiOnFailure", "On AI failure", "aiOnFailure"],
    ["promptTemplate", "Prompt template", "code"],
    ["promptOutput", "Prompt output", "promptOutput"],
  ],
  Limit: [["limit", "Maximum rows", "number"]],
  Sql: [["expression", "SQL query", "code"]],
  Python: [
    ["code", "Python code", "code"],
    ["keepInput", "Keep input columns", "bool"],
    ["usePandas", "Use pandas", "bool"],
    ["outputs", "Declared outputs", "rows"],
  ],
  Score: [output],
  Area: [
    columns,
    ["areaGeoJson", "Zone GeoJSON", "code"],
    ["areaProperties", "Zone properties", "list"],
  ],
  DimensionMember: [
    columns,
    output,
    ["preserveKeyText", "Preserve key text", "bool"],
  ],
  CalendarDimension: [columns],
};
const rows: Record<string, Field[]> = {
  renames: [
    ["from", "From"],
    ["to", "To"],
  ],
  converts: [
    ["column", "Column"],
    ["type", "Data type", "type"],
    ["format", "Format"],
  ],
  outputs: [
    ["column", "Column"],
    ["type", "Data type", "type"],
  ],
  sortKeys: [
    ["column", "Column"],
    ["descending", "Descending", "bool"],
  ],
  aggregates: [
    outputField(),
    ["function", "Function", "aggregate"],
    ["column", "Column"],
  ],
  keys: [
    ["left", "Input column"],
    ["right", "Lookup column"],
  ],
  bringColumns: [
    ["name", "Column"],
    ["alias", "Alias"],
    ["type", "Data type", "type"],
  ],
  windows: [
    outputField(),
    ["function", "Function", "window"],
    ["column", "Column"],
    ["size", "Window size", "number"],
  ],
};
function outputField(): Field {
  return ["output", "Output column"];
}
type Values = Record<string, unknown>;
function ListField({
  value,
  set,
  label,
}: {
  value: string[];
  set: (v: string[]) => void;
  label: string;
}) {
  const [raw, write] = useState(value.join("\n"));
  const serialized = JSON.stringify(value);
  useEffect(() => {
    if (JSON.stringify(raw.split("\n").filter((v) => v.length)) !== serialized)
      write(value.join("\n"));
  }, [serialized]);
  return (
    <textarea
      aria-label={t(label)}
      rows={3}
      value={raw}
      onChange={(e) => {
        write(e.target.value);
        set(e.target.value.split("\n").filter((v) => v.length));
      }}
    />
  );
}
export function StepFields({
  step,
  kind,
  options,
  available,
  editable,
  change,
}: {
  step: Step;
  kind: string;
  options: Record<string, string[]>;
  available: string[];
  editable: boolean;
  change: (f: (s: Step) => void) => void;
}) {
  const suggestions = useId();
  function control(field: Field, data: Values, set: (v: unknown) => void) {
    const [key, label, how = "text"] = field,
      value = data[key];
    const str = typeof value === "string" ? value : "";
    if (how === "bool")
      return (
        <input
          type="checkbox"
          checked={value === true}
          onChange={(e) => set(e.target.checked)}
        />
      );
    if (how === "number")
      return (
        <input
          type="number"
          step="any"
          value={typeof value === "number" ? value : ""}
          onChange={(e) =>
            set(e.target.value === "" ? null : e.target.valueAsNumber)
          }
        />
      );
    if (how === "code")
      return (
        <textarea
          className="designer-code"
          value={str}
          onChange={(e) => set(e.target.value)}
        />
      );
    if (how === "list")
      return (
        <ListField
          label={label}
          value={Array.isArray(value) ? value : []}
          set={set}
        />
      );
    if (how === "type") {
      const v = (value ?? {}) as Values;
      return (
        <span className="designer-fields">
          <select
            aria-label={t(label)}
            value={typeof v.type === "number" ? v.type : ""}
            onChange={(e) =>
              set(
                e.target.value === ""
                  ? null
                  : { ...v, type: Number(e.target.value) },
              )
            }
          >
            <option value="">{t("Choose")}</option>
            {options.canonical?.map((n, i) => (
              <option key={n} value={i}>
                {n}
              </option>
            ))}
          </select>
          {["length", "precision", "scale"].map((k) => (
            <label key={k}>
              {t(k)}
              <input
                type="number"
                min={0}
                disabled={v.type == null}
                value={typeof v[k] === "number" ? Number(v[k]) : ""}
                onChange={(e) =>
                  set({
                    ...v,
                    [k]: e.target.value === "" ? null : e.target.valueAsNumber,
                  })
                }
              />
            </label>
          ))}
        </span>
      );
    }
    if (how === "rows") {
      const items: Values[] = Array.isArray(value) ? value : [];
      return (
        <div>
          {items.map((item, i) => (
            <div key={i} className="designer-fields">
              {rows[key].map((f) => (
                <label key={f[0]}>
                  {t(f[1])}
                  {control(f, item, (v) =>
                    set(
                      items.map((old, j) =>
                        j === i ? { ...old, [f[0]]: v } : old,
                      ),
                    ),
                  )}
                </label>
              ))}
              <button
                type="button"
                onClick={() => set(items.filter((_, j) => j !== i))}
              >
                {t("Remove entry")}
              </button>
            </div>
          ))}
          <button
            type="button"
            onClick={() =>
              set([
                ...items,
                Object.fromEntries(
                  rows[key].map(([k, , h]) => [
                    k,
                    h === "type"
                      ? { type: 0 }
                      : h === "bool"
                        ? false
                        : h === "number"
                          ? null
                          : h
                            ? 0
                            : "",
                  ]),
                ),
              ])
            }
          >
            {t("Add")} {t(label)}
          </button>
        </div>
      );
    }
    if (options[how])
      return (
        <select
          value={Number(value ?? 0)}
          onChange={(e) => set(Number(e.target.value))}
        >
          {options[how].map((n, i) => (
            <option key={n} value={i}>
              {n}
            </option>
          ))}
        </select>
      );
    return (
      <input
        list={suggestions}
        value={str}
        onChange={(e) => set(e.target.value)}
      />
    );
  }
  return (
    <fieldset disabled={!editable}>
      <datalist id={suggestions}>
        {available.map((n) => (
          <option key={n} value={n} />
        ))}
      </datalist>
      {(fields[kind] ?? []).map((f) => {
        const c = control(f, step, (v) =>
          change((s) => {
            s[f[0]] = v;
          }),
        );
        return f[2] === "rows" || f[2] === "type" ? (
          <fieldset key={f[0]}>
            <legend>{t(f[1])}</legend>
            {c}
          </fieldset>
        ) : (
          <label key={f[0]}>
            {t(f[1])}
            {c}
          </label>
        );
      })}
    </fieldset>
  );
}
