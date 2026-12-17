import { PagedTable } from "../PagedTable";
import { useState, useEffect, useRef } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";

export const iqBase = "/analytics/iq";
export type Dataset = { connectionId: string; path: string };
type Option = {
  connectionId: string;
  connectionName: string;
  objectPath: string;
  curated: boolean;
  producedBy: string;
};
export type DatasetMenu = {
  datasets: Option[];
  sources: { id: string; name: string }[];
  methods: string[];
  grains: string[];
  aggregations: string[];
  algorithms: string[];
};
export function useDatasetMenu() {
  return useQuery({
    queryKey: ["iq-datasets"],
    queryFn: () => api<DatasetMenu>(iqBase + "/datasets"),
  });
}
export function DatasetPicker({
  selected,
  onSelect,
}: {
  selected?: Dataset;
  onSelect: (d: Dataset) => void;
}) {
  const menu = useDatasetMenu(),
    [other, setOther] = useState(false),
    [source, setSource] = useState(selected?.connectionId ?? "");
  const objects = useQuery({
    queryKey: ["iq-source", source],
    queryFn: () => api<string[]>(iqBase + "/objects/" + source),
    enabled: other && !!source,
  });
  const list = menu.data?.datasets ?? [],
    key = (v: Dataset) => JSON.stringify([v.connectionId, v.path]);
  return (
    <div className="inline-form ds-picker">
      <b>{t("Dataset")}</b>
      {other ? (
        <>
          <select
            aria-label={t("Source connection")}
            value={source}
            onChange={(e) => setSource(e.target.value)}
          >
            <option value="">{t("Choose a connection")}</option>
            {menu.data?.sources.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
          <select
            aria-label={t("Source object")}
            disabled={!objects.data}
            value={selected?.connectionId === source ? selected.path : ""}
            onChange={(e) => {
              if (e.target.value)
                onSelect({ connectionId: source, path: e.target.value });
            }}
          >
            <option value="">{t("Choose an object")}</option>
            {objects.data?.map((p) => (
              <option key={p}>{p}</option>
            ))}
          </select>
          <button
            type="button"
            className="btn small ghost"
            onClick={() => setOther(false)}
          >
            {t("Catalogued datasets")}
          </button>
        </>
      ) : (
        <>
          <select
            aria-label={t("Current dataset")}
            value={selected ? key(selected) : ""}
            onChange={(e) => {
              if (e.target.value) {
                const [connectionId, path] = JSON.parse(e.target.value);
                onSelect({ connectionId, path });
              }
            }}
          >
            <option value="">
              {t(menu.isLoading ? "Loading datasets…" : "Choose a dataset")}
            </option>
            {selected && !list.some(x=>x.connectionId===selected.connectionId && x.objectPath===selected.path) &&
              <option value={key(selected)}>{menu.data?.sources.find(c=>c.id===selected.connectionId)?.name} · {selected.path}</option>}
            {[true, false].map((curated) => (
              <optgroup
                key={String(curated)}
                label={t(
                  curated
                    ? "Curated (pipeline outputs, certified)"
                    : "Other catalogued objects",
                )}
              >
                {list
                  .filter((o) => o.curated === curated)
                  .map((o) => (
                    <option
                      key={key({
                        connectionId: o.connectionId,
                        path: o.objectPath,
                      })}
                      value={key({
                        connectionId: o.connectionId,
                        path: o.objectPath,
                      })}
                    >
                      {o.connectionName} · {o.objectPath}
                      {o.producedBy ? " ← " + o.producedBy : ""}
                    </option>
                  ))}
              </optgroup>
            ))}
          </select>
          <button className="btn small" onClick={() => setOther(true)}>
            {t("Browse connections")}
          </button>
        </>
      )}
      {(menu.error || objects.error) && (
        <p role="alert">{(menu.error ?? objects.error)?.message}</p>
      )}
    </div>
  );
}
export function EnumField({
  label,
  values,
  value,
  onChange,
}: {
  label: string;
  values: string[];
  value: number;
  onChange: (n: number) => void;
}) {
  return (
    <label>
      {t(label)}
      <select
        aria-label={t(label)}
        value={value}
        onChange={(e) => onChange(+e.target.value)}
      >
        {values.map((s, i) => (
          <option key={s} value={i}>
            {t(s)}
          </option>
        ))}
      </select>
    </label>
  );
}
export function ColumnField({
  label,
  values,
  value,
  onChange,
  optional = true,
}: {
  label: string;
  values: string[];
  value: string;
  onChange: (n: string) => void;
  optional?: boolean;
}) {
  return (
    <label>
      {t(label)}
      <select
        aria-label={t(label)}
        value={value}
        onChange={(e) => onChange(e.target.value)}
      >
        {optional && <option value="">{t("Choose")}</option>}
        {values.map((s) => (
          <option key={s}>{s}</option>
        ))}
      </select>
    </label>
  );
}
export function NumberField({
  label,
  value,
  onChange,
  min,
  max,
  step = 1,
}: {
  label: string;
  value: number;
  onChange: (n: number) => void;
  min?: number;
  max?: number;
  step?: number;
}) {
  return (
    <label>
      {t(label)}
      <input
        type="number"
        min={min}
        max={max}
        step={step}
        value={value}
        onChange={(e) => onChange(+e.target.value)}
      />
    </label>
  );
}
export function DataTable({
  columns,
  rows,
}: {
  columns: string[];
  rows: unknown[][];
}) {
  return (
    <div className="table-scroll">
      <PagedTable className="data compact">
        <thead>
          <tr>
            {columns.map((c, i) => (
              <th key={i}>{t(c)}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row, i) => (
            <tr key={i}>
              {row.map((v, j) => (
                <td key={j}>
                  {typeof v === "number" ? number(v) : String(v ?? "—")}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </PagedTable>
    </div>
  );
}
export const number = (v: number | null | undefined) =>
  v == null
    ? "—"
    : new Intl.NumberFormat(document.documentElement.lang, {
        maximumFractionDigits: 4,
      }).format(v);
export function download(
  name: string,
  data: string,
  mime = "text/csv;charset=utf-8",
) {
  const url = URL.createObjectURL(new Blob([data], { type: mime }));
  const a = document.createElement("a");
  a.href = url;
  a.download = name;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
export function MultiColumns({
  names,
  selected,
  set,
}: {
  names: string[];
  selected: string[];
  set: (v: string[]) => void;
}) {
  return (
    <fieldset>
      <legend>{t("Columns")}</legend>
      <div className="toolbar">
        {names.map((c) => (
          <label className="check" key={c}>
            <input
              type="checkbox"
              checked={selected.includes(c)}
              onChange={(e) =>
                set(
                  e.target.checked
                    ? [...selected, c]
                    : selected.filter((n) => n !== c),
                )
              }
            />
            {c}
          </label>
        ))}
      </div>
    </fieldset>
  );
}
