import { useState } from "react";
import { t } from "../i18n";
import type { Design, Document } from "./pipelineGraph";
type Props = {
  design: Design;
  doc: Document;
  editable: boolean;
  edit: (change: (d: Design) => void) => void;
};
function Lines({
  value,
  onChange,
  label,
}: {
  value: string[];
  onChange: (items: string[]) => void;
  label: string;
}) {
  return (
    <textarea
      key={JSON.stringify(value)}
      aria-label={t(label)}
      defaultValue={value.join("\n")}
      onBlur={(e) => {
        const result = e.target.value.split("\n").filter((v) => v.length);
        if (JSON.stringify(result) !== JSON.stringify(value)) onChange(result);
      }}
    />
  );
}
export function PipelinePolicies({ design, doc, editable, edit }: Props) {
  const opts = doc.options ?? {},
    [selected, pick] = useState(0),
    [index, choose] = useState(0),
    rules = design.qualityRules ?? [],
    rule = rules[selected],
    inputs = design.inputs,
    input = inputs[index],
    target = design.target;
  const setRule = (key: string, v: unknown) =>
    edit((d) => {
      d.qualityRules![selected][key] = v;
    });
  const setInput = (key: string, v: unknown) =>
    edit((d) => {
      Object.assign(d.inputs[index], { [key]: v });
    });
  const options = (list: string[]) =>
    list.map((v, i) => (
      <option key={v} value={i}>
        {t(v)}
      </option>
    ));
  return (
    <section className="panel">
      <h2>{t("Quality, reconciliation and run inputs")}</h2>
      <fieldset disabled={!editable}>
        <label>
          {t("Schema drift policy")}
          <select
            value={design.driftPolicy ?? 0}
            onChange={(e) =>
              edit((d) => {
                d.driftPolicy = Number(e.target.value);
              })
            }
          >
            {options(opts.drift ?? [])}
          </select>
        </label>
        <details>
          <summary>{t("Destination reconciliation")}</summary>
          <label>
            <input
              type="checkbox"
              checked={target.reconcile !== false}
              onChange={(e) =>
                edit((d) => {
                  d.target.reconcile = e.target.checked;
                })
              }
            />
            {t("Reconcile the loaded rows")}
          </label>
          <label>
            <input
              type="checkbox"
              checked={target.reconcileFailOnMismatch === true}
              onChange={(e) =>
                edit((d) => {
                  d.target.reconcileFailOnMismatch = e.target.checked;
                })
              }
            />
            {t("Roll back on a reconciliation mismatch")}
          </label>
          <label>
            {t("Numeric columns to total")}
            <Lines
              value={
                Array.isArray(target.reconcileColumns)
                  ? target.reconcileColumns
                  : []
              }
              label="Numeric columns to total"
              onChange={(v) =>
                edit((d) => {
                  d.target.reconcileColumns = v;
                })
              }
            />
          </label>
        </details>
        <details>
          <summary>
            {t("Data quality rules")} ({rules.length})
          </summary>
          <div className="toolbar">
            <select
              aria-label={t("Select quality rule")}
              value={rule ? selected : ""}
              onChange={(e) => pick(Number(e.target.value))}
            >
              {rules.map((r, i) => (
                <option key={r.id} value={i}>
                  {r.name || r.id}
                </option>
              ))}
            </select>
            <button
              onClick={() => {
                pick(rules.length);
                edit((d) => {
                  (d.qualityRules ??= []).push({
                    id: crypto.randomUUID().slice(0, 8),
                    name: "",
                    kind: 0,
                    severity: 0,
                    enabled: true,
                    columns: [],
                  });
                });
              }}
            >
              {t("Add quality rule")}
            </button>
          </div>
          {rule && (
            <>
              <div className="designer-fields">
                <label>
                  {t("Rule name")}
                  <input
                    value={rule.name}
                    onChange={(e) => setRule("name", e.target.value)}
                  />
                </label>
                <label>
                  {t("Rule type")}
                  <select
                    value={rule.kind}
                    onChange={(e) => setRule("kind", Number(e.target.value))}
                  >
                    {options(opts.qualityKind ?? [])}
                  </select>
                </label>
                <label>
                  {t("Rule severity")}
                  <select
                    value={rule.severity}
                    onChange={(e) =>
                      setRule("severity", Number(e.target.value))
                    }
                  >
                    {options(opts.severity ?? [])}
                  </select>
                </label>
                <label>
                  <input
                    type="checkbox"
                    checked={rule.enabled}
                    onChange={(e) => setRule("enabled", e.target.checked)}
                  />
                  {t("Enabled")}
                </label>
              </div>
              <label>
                {t("Checked columns")}
                <Lines
                  label="Checked columns"
                  value={rule.columns}
                  onChange={(v) => setRule("columns", v)}
                />
              </label>
              {(["min", "max", "pattern", "expression", "query"] as const).map(
                (key) => (
                  <label key={key}>
                    {t(key)}
                    <input
                      value={String(rule[key] ?? "")}
                      onChange={(e) => setRule(key, e.target.value || null)}
                    />
                  </label>
                ),
              )}
              <label>
                {t("Allowed values")}
                <Lines
                  label="Allowed values"
                  value={Array.isArray(rule.values) ? rule.values : []}
                  onChange={(v) => setRule("values", v)}
                />
              </label>
              <button
                onClick={() => {
                  edit((d) => {
                    d.qualityRules!.splice(selected, 1);
                  });
                  pick(0);
                }}
              >
                {t("Remove quality rule")}
              </button>
            </>
          )}
        </details>
        <details>
          <summary>
            {t("Run form inputs")} ({inputs.length})
          </summary>
          <div className="toolbar">
            <select
              aria-label={t("Select run input")}
              value={input ? index : ""}
              onChange={(e) => choose(Number(e.target.value))}
            >
              {inputs.map((r, i) => (
                <option key={i} value={i}>
                  {r.label || r.name || t("New input")}
                </option>
              ))}
            </select>
            <button
              onClick={() => {
                choose(inputs.length);
                edit((d) => {
                  d.inputs.push({
                    name: "",
                    label: "",
                    type: 0,
                    required: false,
                  });
                });
              }}
            >
              {t("Add run input")}
            </button>
          </div>
          {input && (
            <>
              <div className="designer-fields">
                {(["name", "label", "help", "default"] as const).map((k) => (
                  <label key={k}>
                    {t("Input " + k)}
                    <input
                      value={input[k] ?? ""}
                      onChange={(e) => setInput(k, e.target.value)}
                    />
                  </label>
                ))}
                <label>
                  {t("Input type")}
                  <select
                    value={input.type ?? 0}
                    onChange={(e) => setInput("type", Number(e.target.value))}
                  >
                    {options(opts.inputType ?? [])}
                  </select>
                </label>
                <label>
                  <input
                    type="checkbox"
                    checked={!!input.required}
                    onChange={(e) => setInput("required", e.target.checked)}
                  />
                  {t("Required")}
                </label>
              </div>
              {input.type === 3 && (
                <label>
                  {t("Choices")}
                  <Lines
                    label="Choices"
                    value={input.choices ?? []}
                    onChange={(v) => setInput("choices", v)}
                  />
                </label>
              )}
              <button
                onClick={() => {
                  edit((d) => {
                    d.inputs.splice(index, 1);
                  });
                  choose(0);
                }}
              >
                {t("Remove run input")}
              </button>
            </>
          )}
        </details>
      </fieldset>
    </section>
  );
}
