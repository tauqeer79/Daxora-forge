import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { useAction } from "./CatalogShared";
import type { Design, Document } from "./pipelineGraph";
type Props = {
  design: Design;
  doc: Document;
  editable: boolean;
  edit: (fn: (d: Design) => void) => void;
  path: string;
  dirty: boolean;
};
export function RuntimeOptions({
  design,
  doc,
  editable,
  edit,
  path,
  dirty,
}: Props) {
  const a = useAction(),
    [open, inspect] = useState(false),
    [confirm, ask] = useState(false),
    [cron, expression] = useState("0 2 * * *"),
    [zone, tz] = useState(""),
    [enabled, activate] = useState(true),
    [from, start] = useState(""),
    [to, end] = useState(""),
    [grain, freq] = useState("Month"),
    [parallel, limit] = useState(2),
    [result, show] = useState<{ supported: boolean; reasons: string[] }>();
  const current = useQuery({
    queryKey: ["designer-watermark", design.id],
    queryFn: () =>
      api<{ watermark: { column: string; value: string } | null }>(
        path + "/watermark",
      ),
    enabled: open,
  });
  return (
    <section className="panel">
      <h2>{t("Runtime settings")}</h2>
      <details>
        <summary>{t("Database execution")}</summary>
        <label>
          <input
            type="checkbox"
            disabled={!editable}
            checked={!!design.runInDatabase}
            onChange={(e) =>
              edit((d) => {
                d.runInDatabase = e.target.checked;
              })
            }
          />
          {t("Run compatible steps in the database")}
        </label>
        <button
          disabled={!editable || a.busy}
          onClick={() =>
            a.run(async () =>
              show(await api(path + "/pushdown", "POST", design)),
            )
          }
        >
          {t("Check database compatibility")}
        </button>
        {result && (
          <>
            <p>
              {t(
                result.supported
                  ? "Database execution is supported."
                  : "Database execution is unavailable for this design.",
              )}
            </p>
            <ul>
              {result.reasons.map((s) => (
                <li key={s}>{s}</li>
              ))}
            </ul>
          </>
        )}
      </details>
      <details onToggle={(e) => inspect(e.currentTarget.open)}>
        <summary>{t("Watermark checkpoint")}</summary>
        {current.data && (
          <p>
            {current.data.watermark
              ? current.data.watermark.column +
                " · " +
                current.data.watermark.value
              : t("No published watermark")}
          </p>
        )}
        {current.error && <p role="alert">{current.error.message}</p>}
        {doc.canReset && current.data?.watermark && (
          <button disabled={a.busy || dirty} onClick={() => ask(true)}>
            {t("Reset watermark")}
          </button>
        )}
        {confirm && (
          <>
            <p>
              {t(
                "Clearing this checkpoint makes the next incremental run read every source row.",
              )}
            </p>
            <button
              disabled={a.busy}
              onClick={() =>
                a.run(async () => {
                  await api(path + "/reset-watermark", "POST");
                  await current.refetch();
                  ask(false);
                  a.notify(t("Watermark cleared."));
                })
              }
            >
              {t("Confirm checkpoint reset")}
            </button>
            <button onClick={() => ask(false)}>{t("Keep checkpoint")}</button>
          </>
        )}
      </details>
      <details>
        <summary>{t("Partition and backfill")}</summary>
        <label>
          {t("Partition source column")}
          <select
            value={design.partitionColumn ?? ""}
            disabled={!editable}
            onChange={(e) =>
              edit((d) => {
                d.partitionColumn = e.target.value || null;
              })
            }
          >
            <option value="">{t("Choose")}</option>
            {design.columns.map((c) => (
              <option key={c.sourceName}>{c.sourceName}</option>
            ))}
          </select>
        </label>
        {doc.canRun && (
          <>
            <div className="designer-fields">
              <label>
                {t("From date")}
                <input
                  type="date"
                  value={from}
                  onChange={(e) => start(e.target.value)}
                />
              </label>
              <label>
                {t("Until date (exclusive)")}
                <input
                  type="date"
                  value={to}
                  onChange={(e) => end(e.target.value)}
                />
              </label>
              <label>
                {t("Partition grain")}
                <select value={grain} onChange={(e) => freq(e.target.value)}>
                  {["Day", "Week", "Month", "Year"].map((s) => (
                    <option key={s}>{s}</option>
                  ))}
                </select>
              </label>
              <label>
                {t("Parallel partitions")}
                <input
                  type="number"
                  min={1}
                  max={8}
                  value={parallel}
                  onChange={(e) => limit(e.target.valueAsNumber)}
                />
              </label>
            </div>
            <button
              disabled={
                a.busy ||
                dirty ||
                !design.partitionColumn ||
                !from ||
                to <= from ||
                !(parallel >= 1 && parallel <= 8)
              }
              onClick={() =>
                a.run(async () => {
                  const r = await api<{ id: string }>(
                    "/operations/backfills",
                    "POST",
                    { pipelineId: design.id, from, to, grain, parallel },
                  );
                  location.assign("/backfills/" + r.id);
                })
              }
            >
              {t("Start backfill")}
            </button>
          </>
        )}
      </details>
      {doc.canSchedule && (
        <details>
          <summary>{t("Schedule this pipeline")}</summary>
          <div className="designer-fields">
            <label>
              {t("Cron expression")}
              <input
                value={cron}
                onChange={(e) => expression(e.target.value)}
              />
            </label>
            <label>
              {t("Time zone")}
              <input value={zone} onChange={(e) => tz(e.target.value)} />
            </label>
            <label>
              <input
                type="checkbox"
                checked={enabled}
                onChange={(e) => activate(e.target.checked)}
              />
              {t("Enabled")}
            </label>
          </div>
          <button
            disabled={a.busy || dirty || !cron.trim()}
            onClick={() =>
              a.run(async () => {
                await api("/operations/schedules", "POST", {
                  id: null,
                  pipelineId: design.id,
                  cron,
                  timeZone: zone,
                  enabled,
                  note: "Created in the pipeline designer.",
                });
                a.notify(t("Schedule saved."));
              })
            }
          >
            {t("Create schedule")}
          </button>{" "}
          <a href="/schedules">{t("Schedules")}</a>
        </details>
      )}
      {a.error && <p role="alert">{a.error.message}</p>}
      {a.message && <p role="status">{a.message}</p>}
    </section>
  );
}
