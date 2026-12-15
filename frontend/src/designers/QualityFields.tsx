import { useState } from "react";
import { api, useConnections } from "../api";
import { t } from "../i18n";
import { SourcePicker, useAction, type Picked } from "./CatalogShared";
import { ColumnTypeEditor, type PhysicalType } from "./ColumnTypeEditor";
import type { QualityRule } from "./pipelineGraph";

type Reference = {
  connectionId: string;
  connectorKey: string;
  connectionName: string;
  objectPath: string;
  columns: { name: string }[];
};
export function QualityFields({
  rule,
  patch,
  options,
}: {
  rule: QualityRule;
  patch: (values: Partial<QualityRule>) => void;
  options: Record<string, string[]>;
}) {
  const change = (key: string, value: unknown) => patch({ [key]: value });
  const name = options.qualityKind?.[rule.kind];
  const reference = rule.reference as Reference | null;
  const [source, setSource] = useState(reference?.connectionId ?? "");
  const [picked, pick] = useState<Picked[]>([]);
  const connections = useConnections();
  const action = useAction();
  const loadLevel = [
    "RowCount",
    "Freshness",
    "RowCountVariance",
    "SqlCheck",
  ].includes(name);
  const lines = (label: string, key: string, value: string[]) => (
    <label>
      {t(label)}
      <textarea
        key={rule.id + key + JSON.stringify(value)}
        aria-label={t(label)}
        defaultValue={value.join("\n")}
        onBlur={(e) => {
          const next = e.target.value.split(/\r?\n/).filter(Boolean);
          if (JSON.stringify(next) !== JSON.stringify(value)) change(key, next);
        }}
      />
    </label>
  );
  const field = (label: string, key: string) => (
    <label>
      {t(label)}
      <input
        value={String(rule[key] ?? "")}
        onChange={(e) => change(key, e.target.value || null)}
      />
    </label>
  );
  const number = (label: string, key: string, min: number, max?: number) => (
    <label>
      {t(label)}
      <input
        type="number"
        min={min}
        max={max}
        step="any"
        value={String(rule[key] ?? "")}
        onChange={(e) =>
          change(
            key,
            e.target.value === ""
              ? key === "tolerancePercent"
                ? 0
                : null
              : e.target.valueAsNumber,
          )
        }
      />
    </label>
  );
  return (
    <>
      {!["RowCount", "Expression", "SqlCheck", "RowCountVariance"].includes(
        name,
      ) && lines("Checked columns", "columns", rule.columns)}
      {["RowCount", "Range", "SqlCheck"].includes(name) && (
        <>
          {field("Minimum", "min")}
          {field("Maximum", "max")}
        </>
      )}
      {name === "Pattern" && field("Pattern (whole value)", "pattern")}
      {name === "Expression" && field("Expression", "expression")}
      {name === "AllowedValues" &&
        lines(
          "Allowed values",
          "values",
          Array.isArray(rule.values) ? rule.values : [],
        )}
      {name === "DataType" && (
        <ColumnTypeEditor
          optional
          label="Must convert to"
          choices={options.canonical ?? []}
          value={(rule.expectedType as PhysicalType) ?? null}
          change={(v) => change("expectedType", v)}
        />
      )}
      {name === "Freshness" && number("Maximum age in hours", "maxAgeHours", 0)}
      {name === "RowCountVariance" &&
        number(
          "Allowed change from previous successful run (%)",
          "tolerancePercent",
          0,
        )}
      {!loadLevel && number("Tolerance (%)", "tolerancePercent", 0, 100)}
      {name === "ReferenceExists" && (
        <fieldset>
          <legend>{t("Reference object")}</legend>
          <SourcePicker
            source={source}
            setSource={(id) => {
              setSource(id);
              pick([]);
            }}
            selected={picked}
            choose={pick}
            single
          />
          <button
            disabled={action.busy || !picked.length}
            onClick={() =>
              action.run(async () => {
                const ref = await api<Reference>(
                  "/designer/pipelines/other",
                  "POST",
                  { connectionId: source, path: picked[0].path },
                );
                patch({
                  reference: ref,
                  referenceColumn: null,
                  referenceColumns: [],
                });
              })
            }
          >
            {t("Use selected object")}
          </button>
          {action.error && <p role="alert">{action.error.message}</p>}
          {reference && (
            <>
              <p>
                {reference.connectionName} · {reference.objectPath}
              </p>
              {lines(
                "Referenced key columns in matching order",
                "referenceColumns",
                Array.isArray(rule.referenceColumns) &&
                  rule.referenceColumns.length
                  ? rule.referenceColumns
                  : rule.referenceColumn
                    ? [String(rule.referenceColumn)]
                    : [],
              )}
              <p>{reference.columns.map((c) => c.name).join(", ")}</p>
            </>
          )}
        </fieldset>
      )}
      {name === "SqlCheck" && (
        <>
          <label>
            {t("SQL check connection")}
            <select
              aria-label={t("SQL check connection")} value={reference?.connectionId ?? ""}
              onChange={(e) => {
                const c = connections.data?.find(
                  (c) => c.id === e.target.value,
                );
                change(
                  "reference",
                  c
                    ? {
                        connectionId: c.id,
                        connectionName: c.name,
                        connectorKey: c.connectorKey,
                        objectPath: "",
                        columns: [],
                      }
                    : null,
                );
              }}
            >
              <option value="">{t("Choose")}</option>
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
            {t("Read-only SELECT returning one number")}
            <textarea
              aria-label={t("Read-only SELECT returning one number")} value={String(rule.query ?? "")}
              onChange={(e) => change("query", e.target.value)}
            />
          </label>
        </>
      )}
    </>
  );
}
