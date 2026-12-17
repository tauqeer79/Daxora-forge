import { PagedTable } from "../PagedTable";
import { FormEvent, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import {
  ErrorNotice,
  Heading,
  Loading,
  Status,
  ops,
  trHeaders,
  useAction,
  useScreen,
} from "./OperationUI";
import { t } from "../i18n";

type Fields = {
  id: string | null;
  pipelineId: string;
  cron: string;
  timeZone: string;
  enabled: boolean;
  note: string;
};
type Schedule = Fields & {
  id: string;
  pipelineName: string;
  lastOutcome: string;
  lastRunId: string | null;
  deployedVersion: number | null;
  description: string;
  problem: string | null;
  lastDue: string;
  next: string;
};
export type Page = {
  zone: string;
  zones: string[];
  canManage: boolean;
  pipelines: { id: string; name: string; deployedVersion: number | null }[];
  items: Schedule[];
};
const presets = {
  daily: "Daily",
  weekdays: "Weekdays (Mon–Fri)",
  sunthu: "Sun–Thu",
  hourly: "Hourly",
  every: "Every N minutes",
  everyh: "Every N hours",
  monthly: "Monthly",
  custom: "Custom (cron)",
};
type Preset = keyof typeof presets;
export function ScheduleForm({
  entry,
  page,
  close,
  saved,
}: {
  entry: Fields;
  page: Page;
  close: () => void;
  saved: () => void;
}) {
  const [fields, setFields] = useState(entry),
    [preset, setPreset] = useState<Preset>(entry.id ? "custom" : "daily");
  const [time, setTime] = useState("02:00"),
    [step, setStep] = useState(15),
    [hours, setHours] = useState(4),
    [minute, setMinute] = useState(0),
    [day, setDay] = useState(1);
  const [h, m] = time.split(":").map(Number);
  const cron = {
    daily: m + " " + h + " * * *",
    weekdays: m + " " + h + " * * 1-5",
    sunthu: m + " " + h + " * * 0-4",
    hourly: minute + " * * * *",
    every: "*/" + step + " * * * *",
    everyh: minute + " */" + hours + " * * *",
    monthly: m + " " + h + " " + day + " * *",
    custom: fields.cron,
  }[preset];
  const update = (f: Partial<Fields>) => setFields({ ...fields, ...f });
  const preview = useQuery({
    queryKey: ["schedule-preview", cron, fields.timeZone],
    queryFn: () =>
      ops<{ description: string; times: string[] }>(
        "schedules/preview?" +
          new URLSearchParams({ cron, zone: fields.timeZone }),
      ),
    retry: false,
  });
  const save = useAction(saved);
  function submit(e: FormEvent) {
    e.preventDefault();
    if (fields.pipelineId && preview.data?.times.length)
      save.mutate({ path: "schedules", body: { ...fields, cron } });
  }
  return (
    <form className="panel" onSubmit={submit}>
      <div className="panel-head">
        <h2>{t(entry.id ? "Edit schedule" : "New schedule")}</h2>
        <button type="button" className="btn ghost" onClick={close}>
          {t("Cancel")}
        </button>
      </div>
      <ErrorNotice error={save.error} />
      <div className="form-grid">
        <label>
          {t("Pipeline")}
          <select
            required
            value={fields.pipelineId}
            onChange={(e) => update({ pipelineId: e.target.value })}
          >
            <option value="">{t("Choose a pipeline")}</option>
            {page.pipelines.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name} (
                {p.deployedVersion
                  ? "deployed v" + p.deployedVersion
                  : t("not deployed")}
                )
              </option>
            ))}
          </select>
        </label>
        <label>
          {t("Time zone")}
          <select
            value={fields.timeZone}
            onChange={(e) => update({ timeZone: e.target.value })}
          >
            {Array.from(new Set([fields.timeZone, ...page.zones])).map((z) => (
              <option key={z}>{z}</option>
            ))}
          </select>
        </label>
        <label>
          {t("Repeat")}
          <select
            value={preset}
            onChange={(e) => {
              update({ cron });
              setPreset(e.target.value as Preset);
            }}
          >
            {Object.entries(presets).map(([k, v]) => (
              <option key={k} value={k}>
                {t(v)}
              </option>
            ))}
          </select>
        </label>
        {["daily", "weekdays", "sunthu", "monthly"].includes(preset) && (
          <label>
            {t("At (HH:mm)")}
            <input
              required
              type="time"
              value={time}
              onChange={(e) => setTime(e.target.value)}
            />
          </label>
        )}
        {preset === "monthly" && (
          <label>
            {t("Day of month")}
            <input
              type="number"
              min={1}
              max={31}
              required
              value={day}
              onChange={(e) => setDay(+e.target.value)}
            />
          </label>
        )}
        {(preset === "hourly" || preset === "everyh") && (
          <label>
            {t("Minute past the hour")}
            <input
              type="number"
              min={0}
              max={59}
              value={minute}
              onChange={(e) => setMinute(+e.target.value)}
            />
          </label>
        )}
        {preset === "every" && (
          <label>
            {t("Every (minutes)")}
            <select value={step} onChange={(e) => setStep(+e.target.value)}>
              {[5, 10, 15, 20, 30].map((v) => (
                <option key={v}>{v}</option>
              ))}
            </select>
          </label>
        )}
        {preset === "everyh" && (
          <label>
            {t("Every (hours)")}
            <select value={hours} onChange={(e) => setHours(+e.target.value)}>
              {[2, 3, 4, 6, 8, 12].map((v) => (
                <option key={v}>{v}</option>
              ))}
            </select>
          </label>
        )}
        <label>
          {t("Cron expression")}{" "}
          <small>{t("minute hour day month weekday")}</small>
          <input
            className="mono"
            required
            disabled={preset !== "custom"}
            value={cron}
            onChange={(e) => update({ cron: e.target.value })}
          />
        </label>
        <label>
          {t("Note")}
          <input
            value={fields.note}
            onChange={(e) => update({ note: e.target.value })}
            placeholder={t("Optional, e.g. after the nightly ERP close")}
          />
        </label>
        <label className="check">
          <input
            type="checkbox"
            checked={fields.enabled}
            onChange={(e) => update({ enabled: e.target.checked })}
          />
          {t("Enabled")}
        </label>
      </div>
      <div className="preview-times small" aria-live="polite">
        <ErrorNotice error={preview.error} />
        {preview.data && (
          <>
            <b>{preview.data.description}</b>
            <span>{t("Next runs")}</span>
            {preview.data.times.length
              ? preview.data.times.map((v) => (
                  <span className="chip" key={v}>
                    {v}
                  </span>
                ))
              : t("This schedule never fires.")}
          </>
        )}
      </div>
      <div className="actions">
        <button
          className="btn primary"
          disabled={
            save.isPending || !preview.data?.times.length || !fields.pipelineId
          }
        >
          {t("Save schedule")}
        </button>
      </div>
    </form>
  );
}
export function SchedulesScreen() {
  const q = useScreen<Page>("schedules");
  const [form, edit] = useState<Fields | null>(null),
    [confirm, ask] = useState<string | null>(null),
    [message, report] = useState("");
  const change = useAction(() => ask(null));
  const open = () => {
    if (q.data)
      edit({
        id: null,
        pipelineId: q.data.pipelines.find((p) => p.deployedVersion)?.id ?? "",
        cron: "0 2 * * *",
        timeZone: q.data.zone,
        enabled: true,
        note: "",
      });
  };
  return (
    <>
      <Heading
        title="Schedules"
        subtitle="Run a pipeline's deployed version on a timetable. A schedule never starts a run while the previous one is still queued or running."
      >
        {q.data?.canManage && !form && (
          <button className="btn primary" onClick={open}>
            + {t("New schedule")}
          </button>
        )}
      </Heading>
      <ErrorNotice error={q.error ?? change.error} />
      {message && <p role="status">{message}</p>}
      {q.isLoading && <Loading />}
      {form && q.data && (
        <ScheduleForm
          key={form.id ?? "new"}
          entry={form}
          page={q.data}
          close={() => edit(null)}
          saved={() => {
            edit(null);
            report(t("Schedule saved."));
          }}
        />
      )}
      {q.data && (
        <section className="panel">
          {!q.data.items.length ? (
            <p className="muted">
              {t("No schedules yet.")}{" "}
              {q.data.canManage &&
                t("Create one to run a deployed pipeline automatically.")}
            </p>
          ) : (
            <div style={{ overflowX: "auto" }}>
              <PagedTable className="data">
                <thead>
                  <tr>
                    {trHeaders([
                      "Pipeline",
                      "When",
                      "Next run",
                      "Last time due",
                      "Status",
                      "",
                    ])}
                  </tr>
                </thead>
                <tbody>
                  {q.data.items.map((s) => (
                    <tr key={s.id}>
                      <td>
                        <a href={"/pipelines/" + s.pipelineId}>
                          {s.pipelineName}
                        </a>{" "}
                        <small>
                          {s.deployedVersion
                            ? "deployed v" + s.deployedVersion
                            : ""}
                        </small>
                        <div className="small muted">{s.note}</div>
                      </td>
                      <td>
                        {s.description}
                        <div className="small muted mono">
                          {s.cron} · {s.timeZone}
                        </div>
                      </td>
                      <td>
                        {s.enabled ? s.next : "—"} <small>{q.data.zone}</small>
                      </td>
                      <td>
                        {s.lastDue === "—" ? t("Not yet") : s.lastDue}
                        <div>
                          {s.lastOutcome}{" "}
                          {s.lastRunId &&
                            s.lastOutcome.startsWith("Queued") && (
                              <a href={"/runs/" + s.lastRunId}>
                                {t("view run")}
                              </a>
                            )}
                        </div>
                      </td>
                      <td>
                        <Status
                          value={
                            !s.enabled
                              ? "Disabled"
                              : s.problem
                                ? "Will skip"
                                : "Active"
                          }
                        />
                        {s.enabled && s.problem && (
                          <div className="small muted">{s.problem}</div>
                        )}
                      </td>
                      <td>
                        {q.data.canManage && (
                          <div className="actions">
                            <button
                              className="btn small"
                              onClick={() =>
                                edit({
                                  id: s.id,
                                  pipelineId: s.pipelineId,
                                  cron: s.cron,
                                  note: s.note,
                                  timeZone: s.timeZone,
                                  enabled: s.enabled,
                                })
                              }
                            >
                              {t("Edit")}
                            </button>
                            <button
                              className="btn small"
                              disabled={change.isPending}
                              onClick={() =>
                                change.mutate({
                                  path: "schedules/" + s.id + "/enabled",
                                  body: { enabled: !s.enabled },
                                })
                              }
                            >
                              {t(s.enabled ? "Disable" : "Enable")}
                            </button>
                            <button
                              className={
                                "btn small " +
                                (confirm === s.id ? "danger" : "ghost")
                              }
                              disabled={change.isPending}
                              onClick={() =>
                                confirm === s.id
                                  ? change.mutate({
                                      path: "schedules/" + s.id,
                                      method: "DELETE",
                                    })
                                  : ask(s.id)
                              }
                            >
                              {t(
                                confirm === s.id ? "Confirm delete" : "Delete",
                              )}
                            </button>
                          </div>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            </div>
          )}
          <p className="muted small">
            {t(
              "The scheduler checks every 20 seconds. If the server was down at a scheduled time, the schedule runs once when it is back, not once per missed time.",
            )}
          </p>
        </section>
      )}
    </>
  );
}
