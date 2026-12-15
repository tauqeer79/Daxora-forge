import { useState } from "react";
import { api } from "../api";
import { t } from "../i18n";
import { SourcePicker, useAction, type Picked } from "./CatalogShared";
import type { Step, Lane } from "./pipelineGraph";

export function OtherSourceEditor({
  step,
  lanes,
  laneId,
  change,
  editable,
}: {
  step: Step;
  lanes: Lane[];
  laneId?: string;
  change: (f: (s: Step) => void) => void;
  editable: boolean;
}) {
  const [source, setSource] = useState(""),
    [picked, pick] = useState<Picked[]>([]),
    a = useAction();
  const other = step.other as
    | {
        objectPath?: string;
        branchId?: string;
        optional?: boolean;
        columns?: { name: string; type: unknown }[];
      }
    | undefined;
  return (
    <fieldset disabled={!editable || a.busy}>
      <legend>{t("Lookup or union source")}</legend>
      <p>
        {other?.objectPath ?? lanes.find((l) => l.id === other?.branchId)?.name}
      </p>
      <label>
        {t("Read from branch")}
        <select
          value={other?.branchId ?? ""}
          onChange={(e) => {
            const branchId = e.target.value;
            change((s) => {
              s.other = branchId ? { branchId } : undefined;
            });
          }}
        >
          <option value="">{t("Database object")}</option>
          {laneId && (
            <option value="00000000-0000-0000-0000-00000000aa01">
              {t("Main output")}
            </option>
          )}
          {lanes
            .filter((l) => l.id !== laneId)
            .map((l) => (
              <option key={l.id} value={l.id}>
                {l.name}
              </option>
            ))}
        </select>
      </label>
      {!other?.branchId && (
        <>
          <SourcePicker
            source={source}
            setSource={(s) => {
              setSource(s);
              pick([]);
            }}
            selected={picked}
            choose={pick}
            single
          />
          <button
            disabled={!picked.length}
            onClick={() =>
              a.run(async () => {
                const meta = await api<NonNullable<Step["other"]>>(
                  "/designer/pipelines/other",
                  "POST",
                  { connectionId: source, path: picked[0].path },
                );
                change((s) => {
                  s.other = meta;
                });
              })
            }
          >
            {t("Use selected object")}
          </button>
        </>
      )}
      {a.error && <p role="alert">{a.error.message}</p>}
      {other?.columns?.length ? (
        <details>
          <summary>{t("Available lookup columns")}</summary>
          <ul>
            {other.columns.map((c) => (
              <li key={c.name}>{c.name}</li>
            ))}
          </ul>
        </details>
      ) : null}
    </fieldset>
  );
}
