import { useState } from "react";
import { t } from "../i18n";
import { ColumnTypeEditor } from "./ColumnTypeEditor";
import type { Design, Document, Mapping } from "./pipelineGraph";
export function MappingDetails({
  design,
  edit,
  doc,
  editable,
}: {
  design: Design;
  doc: Document;
  editable: boolean;
  edit: (f: (d: Design) => void) => void;
}) {
  const [index, select] = useState(0);
  const c = design.columns[index];
  if (!c) return null;
  function field<K extends keyof Mapping>(key: K, v: Mapping[K]) {
    edit((d) => {
      d.columns[index][key] = v;
    });
  }
  return (
    <details>
      <summary>{t("Column mapping options")}</summary>
      <label>
        {t("Source column")}
        <select
          aria-label={t("Mapping to edit")}
          value={index}
          onChange={(e) => select(Number(e.target.value))}
        >
          {design.columns.map((c, i) => (
            <option key={c.sourceName} value={i}>
              {c.sourceName}
            </option>
          ))}
        </select>
      </label>
      <fieldset disabled={!editable || !c.include}>
        <ColumnTypeEditor
          label="Destination column type"
          value={c.targetType}
          choices={doc.options?.canonical ?? []}
          change={(v) => {
            if (v) field("targetType", v);
          }}
        />
        <label>
          {t("Exact date or time format")}
          <input
            value={c.format ?? ""}
            onChange={(e) => field("format", e.target.value || null)}
          />
        </label>
        <label>
          {t("On conversion error")}
          <select
            value={c.onError ?? 0}
            onChange={(e) => field("onError", Number(e.target.value))}
          >
            {doc.options?.onError?.map((s, i) => (
              <option key={s} value={i}>
                {s}
              </option>
            ))}
          </select>
        </label>
        <label>
          <input
            type="checkbox"
            checked={c.trim}
            onChange={(e) => field("trim", e.target.checked)}
          />
          {t("Trim surrounding spaces")}
        </label>
        <label>
          <input
            type="checkbox"
            checked={c.nullable}
            onChange={(e) => field("nullable", e.target.checked)}
          />
          {t("Allow null values")}
        </label>
      </fieldset>
      <div className="toolbar">
        {[true, false].map((include) => (
          <button
            disabled={!editable}
            key={String(include)}
            onClick={() =>
              edit((d) => {
                d.columns.forEach((c) => (c.include = include));
              })
            }
          >
            {t(include ? "Include all columns" : "Exclude all columns")}
          </button>
        ))}
      </div>
    </details>
  );
}
