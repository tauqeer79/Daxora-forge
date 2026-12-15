import { t } from "../i18n";
export type PhysicalType = {
  type: number;
  length?: number | null;
  precision?: number | null;
  scale?: number | null;
};
export function ColumnTypeEditor({
  label,
  value,
  choices,
  change,
  optional = false,
}: {
  label: string;
  value: PhysicalType | null;
  choices: string[];
  change: (v: PhysicalType | null) => void;
  optional?: boolean;
}) {
  const name = value ? choices[value.type] : "";
  return (
    <div className="designer-fields">
      <label>
        {t(label)}
        <select
          aria-label={t(label)}
          value={value?.type ?? ""}
          onChange={(e) =>
            change(
              e.target.value === ""
                ? null
                : { ...value, type: Number(e.target.value) },
            )
          }
        >
          {optional && <option value="">{t("Infer from expression")}</option>}
          {choices.map((s, i) => (
            <option key={s} value={i}>
              {s}
            </option>
          ))}
        </select>
      </label>
      {value &&
        (name === "String"
          ? (["length"] as const)
          : name === "Decimal"
            ? (["precision", "scale"] as const)
            : []
        ).map((k) => (
          <label key={k}>
            {t(k)}
            <input
              type="number"
              min={k === "scale" ? 0 : 1}
              value={value[k] ?? ""}
              onChange={(e) =>
                change({
                  ...value,
                  [k]: e.target.value === "" ? null : e.target.valueAsNumber,
                })
              }
            />
          </label>
        ))}
    </div>
  );
}
