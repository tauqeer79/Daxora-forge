import { Boxes } from "lucide-react";
import { useState } from "react";
import { api } from "../api";
import { t } from "../i18n";
import { useAction } from "./CatalogShared";
import type { Contract, Entity } from "./WarehouseDesigner";

function Option({
  label,
  values,
  value,
  change,
  optional = false,
  names = {},
}: {
  label: string;
  values: string[];
  value: number | null;
  change: (n: number | null) => void;
  optional?: boolean;
  names?: Record<string, string>;
}) {
  return (
    <label>
      {t(label)}
      <select
        aria-label={t(label)}
        value={value ?? ""}
        onChange={(e) =>
          change(e.target.value === "" ? null : Number(e.target.value))
        }
      >
        {optional && <option value="">{t("Use recommendation")}</option>}
        {values.map((s, i) => (
          <option key={s} value={i}>
            {t(names[s] ?? s)}
          </option>
        ))}
      </select>
    </label>
  );
}
type Props = { data: Contract; path: string; saved: () => Promise<void> };
export function WarehousePolicies({ data, path, saved }: Props) {
  const { model } = data,
    a = useAction(),
    [style, architecture] = useState(model.style),
    [orphans, orphan] = useState(model.orphanPolicy),
    [textPolicy, text] = useState(model.textPolicy),
    [calendar, dates] = useState(model.includeCalendar);
  return (
    <section className="panel">
      <h2>
        <Boxes size={18} /> {t("Model style")}
      </h2>
      {data.currentRecommendation && <p>
        <strong>{t("Based on current roles")} · {data.currentRecommendation.style}</strong>
        {" · "}{data.currentRecommendation.reason}
      </p>}

      <fieldset disabled={!data.canEdit}>
        <div className="designer-fields">
          <Option
            label="Warehouse architecture"
            values={data.styles}
            value={style}
            change={(n) => architecture(n!)}
          />
          <Option
            label="Orphan records"
            values={data.orphans}
            names={{
              Defer: "Keep rows and report unresolved keys",
              Quarantine: "Quarantine rows with unresolved keys",
              UnknownMember: "Resolve to a shared unknown dimension member",
              Strict: "Reject the load on an unresolved key",
            }}
            value={orphans}
            change={orphan}
            optional
          />
          <Option
            label="Text handling"
            values={data.textPolicies}
            names={{
              Preserve: "Preserve source text",
              TrimDescriptiveText: "Trim measured padding on descriptive text",
            }}
            value={textPolicy}
            change={text}
            optional
          />
          <label>
            <input
              type="checkbox"
              checked={calendar}
              onChange={(e) => dates(e.target.checked)}
            />
            {t("Include calendar dimension")}
          </label>
        </div>
        <button
          disabled={a.busy}
          onClick={() =>
            a.run(async () => {
              await api(path + "/policy", "PUT", {
                revision: model.updatedAt,
                style,
                orphans,
                textPolicy,
                calendar,
              });
              await saved();
            })
          }
        >
          {t("Save warehouse policies")}
        </button>
        {a.error && <p role="alert">{a.error.message}</p>}
        <button
          disabled={a.busy}
          onClick={() =>
            a.run(async () => {
              await api(path + "/style", "POST", { expected: model.updatedAt });
              await saved();
            })
          }
        >
          {t("Recompute from current roles")}
        </button>
      </fieldset>
    </section>
  );
}
export function ColumnPolicies({
  data,
  path,
  saved,
  entity,
}: Props & { entity: Entity }) {
  const [index, pick] = useState(0),
    original = entity.columns[index],
    a = useAction();
  const [column, set] = useState(original),
    [refresh, mode] = useState(entity.refresh),
    [watermark, mark] = useState(entity.watermarkSource ?? ""),
    [keepHistory, history] = useState(entity.keepHistory);
  const base = path + "/entities/" + entity.id;
  return (
    <section className="panel">
      <h2>{t("Column definitions and refresh")}</h2>
      {column && (
        <fieldset disabled={a.busy}>
          <label>
            {t("Source column")}
            <select
              aria-label={t("Source column")}
              value={index}
              onChange={(e) => {
                const i = Number(e.target.value);
                pick(i);
                set(entity.columns[i]);
              }}
            >
              {entity.columns.map((c, i) => (
                <option key={c.sourceName} value={i}>
                  {c.sourceName}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t("Column business name")}
            <input
              value={column.friendlyName}
              onChange={(e) => set({ ...column, friendlyName: e.target.value })}
            />
          </label>
          <label>
            {t("Column description")}
            <textarea
              aria-label={t("Column description")}
              value={column.description}
              onChange={(e) => set({ ...column, description: e.target.value })}
            />
          </label>
          <Option
            label="Semantic role"
            value={column.semantic}
            change={(n) => set({ ...column, semantic: n! })}
            values={data.semantics}
          />
          <Option
            label="Aggregation behavior"
            value={column.aggregation}
            change={(n) => set({ ...column, aggregation: n!, confirmedRowAmount: false })}
            values={data.aggregations}
          />
          {data.aggregations[column.aggregation] === "Sum" && (
            <label>
              <input type="checkbox" checked={!!column.confirmedRowAmount}
                onChange={e=>set({...column,confirmedRowAmount:e.target.checked})}/>
              {t("I verified this is the full amount received per record, excluding unit prices and rates.")}
            </label>
          )}
          {column.measurementContext && (
            <p>
              {t("Measurement context")} · {column.measurementContext}
            </p>
          )}
          <label>
            <input
              type="checkbox"
              checked={column.include}
              onChange={(e) => set({ ...column, include: e.target.checked })}
            />
            {t("Include in warehouse")}
          </label>
          <button
            disabled={!column.friendlyName.trim()}
            onClick={() =>
              a.run(async () => {
                await api(base + "/column", "PUT", {
                  revision: data.model.updatedAt,
                  source: original.sourceName,
                  name: column.friendlyName,
                  description: column.description,
                  semantic: column.semantic,
                  aggregation: column.aggregation,
                  confirmedRowAmount: !!column.confirmedRowAmount,
                  include: column.include,
                });
                await saved();
              })
            }
          >
            {t("Save column definition")}
          </button>
        </fieldset>
      )}
      <fieldset disabled={a.busy}>
        <legend>{t("Refresh and history")}</legend>
        <Option
          label="Refresh strategy"
          values={data.refreshModes}
          value={refresh}
          change={(n) => mode(n!)}
        />
        <label>
          {t("Watermark column")}
          <select
            aria-label={t("Watermark column")}
            value={watermark}
            onChange={(e) => mark(e.target.value)}
          >
            <option value="">{t("Choose")}</option>
            {entity.columns.map((c) => (
              <option key={c.sourceName}>{c.sourceName}</option>
            ))}
          </select>
        </label>
        <label>
          <input
            type="checkbox"
            disabled={data.roles[entity.role] !== "Dimension"}
            checked={keepHistory}
            onChange={(e) => history(e.target.checked)}
          />
          {t("Keep dimension history")}
        </label>
        {entity.refreshReason && <p>{entity.refreshReason}</p>}
        {entity.historyReason && <p>{entity.historyReason}</p>}
        <button
          onClick={() =>
            a.run(async () => {
              await api(base + "/refresh", "PUT", {
                revision: data.model.updatedAt,
                refresh,
                watermark: watermark || null,
                keepHistory,
              });
              await saved();
            })
          }
        >
          {t("Save refresh policy")}
        </button>
      </fieldset>
      {a.error && <p role="alert">{a.error.message}</p>}
    </section>
  );
}
