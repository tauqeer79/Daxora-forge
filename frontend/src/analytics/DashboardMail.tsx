import { PagedTable } from "../PagedTable";
import { useMutation, useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "../api";
import { t } from "../i18n";
type Schedule = {
  id: string;
  recipients: string;
  frequency: number;
  hour: number;
  minute: number;
  weekDay: number;
  monthDay: number;
  skipDays: number[];
  attachExcel: boolean;
  chartImages: boolean;
  note: string;
  enabled: boolean;
  ownerName: string;
  lastResult: string | null;
};
export function DashboardMail({
  id,
  canEdit,
}: {
  id: string;
  canEdit: boolean;
}) {
  const url = "/analytics/dashboards/" + id + "/mail";
  const q = useQuery({
    queryKey: ["dashboard-mail", id],
    queryFn: () =>
      api<{
        smtpReady: boolean;
        timeZone: string;
        schedules: { schedule: Schedule; next: string | null }[];
        template: Schedule;
      }>(url),
  });
  const [draft, set] = useState<Schedule | null>(null),
    [note, notify] = useState("");
  const [preview, show] = useState<{
    subject: string;
    previewHtml: string;
  } | null>(null);
  const run = useMutation({
    mutationFn: async (job: {
      kind: "save" | "remove" | "send" | "preview";
      item: Schedule;
    }) => {
      const { kind, item } = job;
      if (kind === "preview") {
        show(await api(url + "/preview", "POST", item));
        return;
      }
      if (kind === "send") {
        notify(await api<string>(url + "/" + item.id + "/send", "POST"));
        return;
      }
      if (kind === "save") await api(url, "POST", item);
      else await api(url + "/" + item.id, "DELETE");
      set(null);
      show(null);
      await q.refetch();
    },
  });
  const form = (s: Schedule) => {
    set({ ...s, skipDays: [...s.skipDays] });
    show(null);
  };
  const change = (patch: Partial<Schedule>) =>
    set((old) => (old ? { ...old, ...patch } : old));
  const days = Array.from({ length: 7 }, (_, i) =>
    new Intl.DateTimeFormat(document.documentElement.lang, {
      weekday: "long",
      timeZone: "UTC",
    }).format(new Date(Date.UTC(2026, 0, 4 + i))),
  );
  return (
    <section className="panel">
      <h2>{t("Dashboard email")}</h2>
      {(q.error || run.error) && (
        <p role="alert">{(q.error ?? run.error)?.message}</p>
      )}
      {note && <p role="status">{note}</p>}
      {q.data && (
        <>
          {!q.data.smtpReady && (
            <p className="notice">
              {t("Email delivery is not configured.")}{" "}
              <a href="/admin/email">{t("Email settings")}</a>
            </p>
          )}
          <p className="muted">
            {t("Time zone")}: {q.data.timeZone}
          </p>
          <PagedTable className="data">
            <thead>
              <tr>
                {["When", "To", "Owner", "Last result", "Next", "Actions"].map(
                  (h) => (
                    <th key={h}>{t(h)}</th>
                  ),
                )}
              </tr>
            </thead>
            <tbody>
              {q.data.schedules.map(({ schedule: s, next }) => (
                <tr key={s.id}>
                  <td>
                    {t(["Daily", "Weekly", "Monthly"][s.frequency])}{" "}
                    {String(s.hour).padStart(2, "0")}:
                    {String(s.minute).padStart(2, "0")}
                  </td>
                  <td>{s.recipients}</td>
                  <td>{s.ownerName}</td>
                  <td>{s.lastResult}</td>
                  <td>
                    {next && s.enabled ? new Date(next).toLocaleString() : "—"}
                  </td>
                  <td>
                    {canEdit && (
                      <>
                        <button
                          disabled={run.isPending}
                          onClick={() => {
                            if (
                              confirm(
                                t(
                                  "Send this dashboard to its scheduled recipients now?",
                                ),
                              )
                            )
                              run.mutate({ kind: "send", item: s });
                          }}
                        >
                          {t("Send now")}
                        </button>
                        <button onClick={() => form(s)}>{t("Edit")}</button>
                        <button
                          disabled={run.isPending}
                          onClick={() => {
                            if (confirm(t("Delete this email schedule?")))
                              run.mutate({ kind: "remove", item: s });
                          }}
                        >
                          {t("Delete")}
                        </button>
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
          {canEdit && (
            <button
              onClick={() =>
                form({ ...q.data!.template, id: crypto.randomUUID() })
              }
            >
              {t("New schedule")}
            </button>
          )}
        </>
      )}
      {draft && (
        <fieldset disabled={run.isPending} className="form-grid">
          <legend>{t("Email schedule")}</legend>
          <label>
            {t("Recipients")}
            <input
              value={draft.recipients}
              onChange={(e) => change({ recipients: e.target.value })}
            />
          </label>
          <label>
            {t("Frequency")}
            <select
              value={draft.frequency}
              onChange={(e) => change({ frequency: +e.target.value })}
            >
              {["Daily", "Weekly", "Monthly"].map((a, i) => (
                <option key={a} value={i}>
                  {t(a)}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t("Time")}
            <input
              type="time"
              value={
                String(draft.hour).padStart(2, "0") +
                ":" +
                String(draft.minute).padStart(2, "0")
              }
              onChange={(e) => {
                const [hour, minute] = e.target.value.split(":").map(Number);
                change({ hour, minute });
              }}
            />
          </label>
          {draft.frequency === 1 && (
            <label>
              {t("Day of week")}
              <select
                value={draft.weekDay}
                onChange={(e) => change({ weekDay: +e.target.value })}
              >
                {days.map((d, i) => (
                  <option key={d} value={i}>
                    {d}
                  </option>
                ))}
              </select>
            </label>
          )}
          {draft.frequency === 2 && (
            <label>
              {t("Day of month")}
              <input
                type="number"
                min={1}
                max={28}
                value={draft.monthDay}
                onChange={(e) => change({ monthDay: +e.target.value })}
              />
            </label>
          )}
          {draft.frequency === 0 && (
            <div>
              {t("Skip days")}
              {days.map((d, i) => (
                <label className="check" key={d}>
                  <input
                    type="checkbox"
                    checked={draft.skipDays.includes(i)}
                    onChange={(e) =>
                      change({
                        skipDays: e.target.checked
                          ? [...draft.skipDays, i]
                          : draft.skipDays.filter((v) => v !== i),
                      })
                    }
                  />
                  {d}
                </label>
              ))}
            </div>
          )}
          <label>
            {t("Note")}
            <textarea
              value={draft.note}
              onChange={(e) => change({ note: e.target.value })}
            />
          </label>
          {(
            [
              ["enabled", "Enabled"],
              ["attachExcel", "Attach Excel"],
              ["chartImages", "Include chart images"],
            ] as const
          ).map(([k, v]) => (
            <label className="check" key={k}>
              <input
                type="checkbox"
                checked={draft[k]}
                onChange={(e) => change({ [k]: e.target.checked })}
              />
              {t(v)}
            </label>
          ))}
          <div className="toolbar">
            <button
              className="btn primary"
              onClick={() => run.mutate({ kind: "save", item: draft })}
            >
              {t("Save schedule")}
            </button>
            <button
              onClick={() => run.mutate({ kind: "preview", item: draft })}
            >
              {t("Preview")}
            </button>
            <button
              onClick={() => {
                set(null);
                show(null);
              }}
            >
              {t("Cancel")}
            </button>
          </div>
        </fieldset>
      )}
      {preview && (
        <>
          <h3>{preview.subject}</h3>
          <iframe
            className="dm-preview"
            title={t("Email preview")}
            sandbox=""
            srcDoc={
              '<meta http-equiv="Content-Security-Policy" content="default-src none; img-src data:; style-src \'unsafe-inline\'">' +
              preview.previewHtml
            }
          />
        </>
      )}
    </section>
  );
}
