import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useNavigate, Link } from "react-router-dom";
import { api, useJobs, type Job, type Review } from "./api";
import { t } from "./i18n";

export function Preparation({
  review,
  path,
  target,
  schema,
  done,
  labels,
}: {
  review: Review;
  path: string;
  target: string;
  schema: string;
  done: () => Promise<void>;
  labels: Record<string, string>;
}) {
  const choices = review.choices ?? [];
  const [selected, set] = useState(() =>
    choices.map((c) => c.approved || c.safe),
  );
  const save = useMutation({
    mutationFn: async () => {
      await api(path + "/preparation", "PUT", {
        revision: review.revision,
        target,
        schema,
        selected: choices.filter((_, i) => selected[i]),
      });
      await done();
    },
  });
  if (!choices.length) return null;
  return (
    <section className="prep">
      <b>{t("Suggested improvements")}</b>
      {choices.map((c, i) => (
        <label key={c.entityId + c.source}>
          <input
            disabled={save.isPending}
            type="checkbox"
            checked={selected[i]}
            onChange={(e) =>
              set(selected.map((v, k) => (i === k ? e.target.checked : v)))
            }
          />
          <span>
            <b>
              {labels[c.entityId]}.{c.source}
            </b>{" "}
            ·{" "}
            {t(
              c.action === "Trim"
                ? "Trim surrounding spaces"
                : c.action === "Date"
                  ? "Standardize ISO date"
                  : "Convert to whole number",
            )}{" "}
            · {c.affected} / {c.checked} {t("rows")}
          </span>
          <small
            title={t(
              c.safe
                ? "Padding measured on descriptive text. Keys are excluded."
                : "All non-null values matched. Confirm that this is not an identifier.",
            )}
          >
            {t(
              c.approved
                ? "Approved for next run"
                : c.safe
                  ? "Safe"
                  : "Review required",
            )}
          </small>
        </label>
      ))}
      <p>
        {t(
          "Selected changes apply only after saving. Unchecked fields keep their original values.",
        )}
      </p>
      <button
        disabled={
          save.isPending || !choices.some((c, i) => c.approved !== selected[i])
        }
        onClick={() => save.mutate()}
      >
        {t("Apply selected improvements")}
      </button>
      {save.error && <p role="alert">{save.error.message}</p>}
    </section>
  );
}
const options = [
  ["Manual", ""],
  ["Hourly", "0 * * * *"],
  ["Daily", "0 2 * * *"],
  ["Weekly", "0 2 * * 1"],
  ["Custom", "custom"],
];
export function WarehouseClock({ job }: { job: Job }) {
  const base = "/publications/" + job.id;
  const cache = useQueryClient(),
    nav = useNavigate(),
    jobs = useJobs();
  const [mode, choose] = useState(
    options.find(([, v]) => v === (job.refreshCron || ""))?.[1] ?? "custom",
  );
  const [custom, change] = useState(job.refreshCron ?? "");
  const cron = mode === "custom" ? custom.trim() : mode;
  const action = useMutation({
    mutationFn: async (run: boolean) => {
      const j = run
        ? await api<Job>(base + "/refresh", "POST")
        : await api<Job>(base + "/schedule", "PUT", { cron: cron || null });
      await cache.invalidateQueries({ queryKey: ["jobs"] });
      if (run) nav("/job/" + j.id);
    },
  });
  const child = jobs.data?.find((x) => x.previousPublicationId === job.id);
  if (child && ["Succeeded", "Queued", "Running"].includes(child.status))
    return (
      <Link to={"/job/" + child.id}>
        {t("Open warehouse refresh")} · {t(child.status)}
      </Link>
    );
  return (
    <details>
      <summary>
        {t("Warehouse refresh")} ·{" "}
        {job.refreshDue
          ? new Date(job.refreshDue).toLocaleString()
          : t("Manual")}
      </summary>
      {child?.error && <p role="alert">{child.error}</p>}
      <div className="ux-actions">
        <label>
          {t("Frequency")}{" "}
          <select value={mode} onChange={(e) => choose(e.target.value)}>
            {options.map(([k, v]) => (
              <option key={k} value={v}>
                {t(k)}
              </option>
            ))}
          </select>
        </label>
        {mode === "custom" && (
          <label>
            {t("Cron in UTC")}{" "}
            <input value={custom} onChange={(e) => change(e.target.value)} />
          </label>
        )}
        <span>{mode === "custom" ? "" : mode ? cron + " UTC" : ""}</span>
        <button
          disabled={action.isPending || (mode === "custom" && !cron)}
          onClick={() => action.mutate(false)}
        >
          {t("Save warehouse refresh")}
        </button>
        <button disabled={action.isPending} onClick={() => action.mutate(true)}>
          {t("Refresh now")}
        </button>
      </div>
      {action.isSuccess && <p role="status">{t("Refresh settings saved")}</p>}
      {action.error && <p role="alert">{action.error.message}</p>}
    </details>
  );
}
