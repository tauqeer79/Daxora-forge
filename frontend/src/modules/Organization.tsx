import { useState } from "react";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  ops,
  Stats,
  useScreen,
} from "./OperationUI";

type Holiday = { date: string; name: string; isHoliday: boolean };
type Organization = {
  name: string;
  shortName: string;
  logoDataUrl: string;
  industry: string;
  country: string;
  contactEmail: string;
  supportText: string;
  loginMessage: string;
  defaultLanguage: string;
  weekStart: number;
  dateFormat: string;
  currency: string;
  classificationScheme: string;
  holidayOverrides: Holiday[];
};
type View = {
  organization: Organization;
  timeZone: string;
  environmentName: string;
  publicUrl: string;
  users: number;
  admins: number;
  languages: { code: string; nativeName: string; available: boolean }[];
  dateFormats: string[];
  weekStarts: { value: number; name: string }[];
  key: {
    isSet: boolean;
    hint: string;
    createdBy: string;
    createdAt?: string;
    lastUsedAt?: string;
  };
};
export function OrganizationScreen() {
  const query = useScreen<View>("organization");
  return (
    <>
      <Heading
        title="Organisation"
        subtitle="Organisation profile, regional defaults and sign-in notices."
      >
        <a className="btn ghost" href="/admin/users">
          {t("Users & roles")}
        </a>
      </Heading>
      <ErrorNotice error={query.error} />
      {query.isPending ? (
        <Loading />
      ) : (
        query.data && (
          <OrganizationForm view={query.data} reload={() => query.refetch()} />
        )
      )}
    </>
  );
}
function OrganizationForm({
  view,
  reload,
}: {
  view: View;
  reload: () => void;
}) {
  const [o, set] = useState(view.organization),
    [key, K] = useState(""),
    [busy, B] = useState(false),
    [err, E] = useState<Error | null>(null),
    [msg, M] = useState("");
  const setField = <P extends keyof Organization>(
    k: P,
    value: Organization[P],
  ) => set((prev) => ({ ...prev, [k]: value }));
  async function run(fn: () => Promise<void>) {
    B(true);
    E(null);
    M("");
    try {
      await fn();
    } catch (e) {
      E(e as Error);
    } finally {
      B(false);
    }
  }
  function field(
    k:
      | "name"
      | "shortName"
      | "industry"
      | "country"
      | "contactEmail"
      | "currency"
      | "loginMessage"
      | "supportText",
    label: string,
    type = "text",
  ) {
    return (
      <label>
        {t(label)}
        <input
          type={type}
          value={o[k]}
          onChange={(e) => setField(k, e.target.value)}
        />
      </label>
    );
  }
  const url =
    (view.publicUrl || window.location.origin).replace(/\/$/, "") +
    "/api/bi/v1/datasets";
  async function logo(file: File | undefined) {
    if (!file) return;
    await run(async () => {
      if (file.size > 204800) throw Error(t("Logo: at most 200 KB."));
      if (!["image/png", "image/jpeg", "image/svg+xml"].includes(file.type))
        throw Error(t("Logo must be a PNG, JPEG or SVG image."));
      const value = await new Promise<string>((resolve, reject) => {
        const r = new FileReader();
        r.onload = () => resolve(String(r.result));
        r.onerror = () => reject(r.error ?? Error("File read failed"));
        r.readAsDataURL(file);
      });
      setField("logoDataUrl", value);
      M(t("Logo loaded. Save to apply it."));
    });
  }
  const holidays = (rows: Holiday[]) => setField("holidayOverrides", rows);
  return (
    <>
      <Stats
        items={[
          ["active users", view.users],
          ["administrators", view.admins],
          ["environment", view.environmentName],
          [
            "language",
            view.languages.find((l) => l.code === o.defaultLanguage)
              ?.nativeName ?? o.defaultLanguage,
          ],
        ]}
      />
      <ErrorNotice error={err} />
      {msg && (
        <p className="notice" role="status">
          {msg}
        </p>
      )}
      <div className="org-layout">
        <div>
          <form
            onSubmit={(e) => {
              e.preventDefault();
              void run(async () => {
                await ops("organization", "PUT", o);
                reload();
                M(t("Organisation saved."));
              });
            }}
          >
            <section className="panel">
              <h2>{t("Profile")}</h2>
              <div className="form-grid">
                {field("name", "Organisation name")}
                {field("shortName", "Initials")}
                {field("industry", "Industry")}
                {field("country", "Country")}
                {field("contactEmail", "Contact e-mail", "email")}
                {field("currency", "Currency")}
              </div>
              <label>
                {t("Logo")}
                <input
                  type="file"
                  accept="image/png,image/jpeg,image/svg+xml"
                  onChange={(e) => void logo(e.target.files?.[0])}
                />
              </label>
              {o.logoDataUrl && (
                <button
                  className="btn small"
                  type="button"
                  onClick={() => setField("logoDataUrl", "")}
                >
                  {t("Remove logo")}
                </button>
              )}
            </section>
            <section className="panel">
              <h2>{t("Regional defaults")}</h2>
              <div className="form-grid">
                <label>
                  {t("Language")}
                  <select
                    value={o.defaultLanguage}
                    onChange={(e) =>
                      setField("defaultLanguage", e.target.value)
                    }
                  >
                    {view.languages.map((l) => (
                      <option
                        key={l.code}
                        value={l.code}
                        disabled={!l.available}
                      >
                        {l.nativeName}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  {t("Week starts on")}
                  <select
                    value={o.weekStart}
                    onChange={(e) =>
                      setField("weekStart", Number(e.target.value))
                    }
                  >
                    {view.weekStarts.map((w) => (
                      <option key={w.value} value={w.value}>
                        {t(w.name)}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  {t("Date format")}
                  <select
                    value={o.dateFormat}
                    onChange={(e) => setField("dateFormat", e.target.value)}
                  >
                    {view.dateFormats.map((f) => (
                      <option key={f}>{f}</option>
                    ))}
                  </select>
                </label>
                <label>
                  {t("Classification scheme")}
                  <select
                    value={o.classificationScheme}
                    onChange={(e) =>
                      setField("classificationScheme", e.target.value)
                    }
                  >
                    <option value="Standard">{t("Standard")}</option>
                    <option value="DubaiData">{t("Dubai Data")}</option>
                  </select>
                </label>
                <p>
                  {t("Time zone")} · {view.timeZone}
                </p>
              </div>
            </section>
            <section className="panel">
              <h2>{t("Official holiday dates")}</h2>
              {o.holidayOverrides.map((h, i) => (
                <HolidayRow
                  key={i}
                  h={h}
                  update={(v) =>
                    holidays(
                      o.holidayOverrides.map((old, j) => (j === i ? v : old)),
                    )
                  }
                  remove={() =>
                    holidays(o.holidayOverrides.filter((_, j) => j !== i))
                  }
                />
              ))}
              <button
                type="button"
                className="btn small"
                onClick={() =>
                  holidays([
                    ...o.holidayOverrides,
                    {
                      date: new Date().toLocaleDateString("en-CA"),
                      name: "",
                      isHoliday: true,
                    },
                  ])
                }
              >
                {t("+ Add a date")}
              </button>
            </section>
            <section className="panel">
              <h2>{t("Sign-in page")}</h2>
              {field("loginMessage", "Sign-in notice")}
              {field("supportText", "Support text")}
            </section>
            <button className="btn primary" disabled={busy}>
              {t("Save")}
            </button>
          </form>
          <section className="panel">
            <h2>{t("BI catalog access")}</h2>
            <p>
              {t("Catalog address")} · <code>{url}</code>
            </p>
            {key ? (
              <div className="token-box">
                <b>{t("BI key (shown once, copy it now)")}</b>
                <code>{key}</code>
                <button className="btn" onClick={() => K("")}>
                  {t("I have copied it")}
                </button>
              </div>
            ) : (
              view.key.isSet && (
                <p>
                  …{view.key.hint} · {view.key.createdBy} · {view.key.createdAt}{" "}
                  · {view.key.lastUsedAt ?? t("Not used yet")}
                </p>
              )
            )}
            <button
              className="btn"
              disabled={busy}
              onClick={() => {
                if (
                  view.key.isSet &&
                  !window.confirm(t("Replace the active BI catalog key?"))
                )
                  return;
                void run(async () => {
                  const r = await ops<{ key: string }>(
                    "organization/catalog-key",
                    "POST",
                  );
                  K(r.key);
                  reload();
                });
              }}
            >
              {t(view.key.isSet ? "Replace BI key" : "Create BI key")}
            </button>
            {view.key.isSet && (
              <button
                className="btn danger"
                disabled={busy}
                onClick={() => {
                  if (window.confirm(t("Revoke the BI catalog key?")))
                    void run(async () => {
                      await ops("organization/catalog-key", "DELETE");
                      K("");
                      reload();
                    });
                }}
              >
                {t("Revoke key")}
              </button>
            )}
          </section>
        </div>
        <aside className="panel">
          <h2>{t("Sign-in preview")}</h2>
          {o.logoDataUrl ? (
            <img
              style={{ maxWidth: 100, maxHeight: 60 }}
              src={o.logoDataUrl}
              alt={o.name}
            />
          ) : (
            <span className="ax-initials">{o.shortName}</span>
          )}
          <strong>{o.name}</strong>
          <h3>{t("Welcome back")}</h3>
          <p>{o.loginMessage}</p>
          <small>{o.supportText}</small>
          <a className="btn ghost" href="/login" target="_blank" rel="noopener noreferrer">{t("Open the sign-in page")}</a>
        </aside>
      </div>
    </>
  );
}
function HolidayRow({
  h,
  update,
  remove,
}: {
  h: Holiday;
  update: (v: Holiday) => void;
  remove: () => void;
}) {
  const date = h.date.slice(0, 10);
  return (
    <div className="inline-form">
      <label>
        {t("Date")}
        <input
          type="date"
          required
          value={date}
          onChange={(e) => update({ ...h, date: e.target.value })}
        />
      </label>
      <label>
        {t("Name")}
        <input
          value={h.name}
          maxLength={60}
          onChange={(e) => update({ ...h, name: e.target.value })}
        />
      </label>
      <label className="check">
        <input
          type="checkbox"
          checked={h.isHoliday}
          onChange={(e) => update({ ...h, isHoliday: e.target.checked })}
        />
        {t("Holiday")}
      </label>
      {date && <CalendarHint date={date} />}
      <button className="btn small" type="button" onClick={remove}>
        {t("Remove")}
      </button>
    </div>
  );
}
function CalendarHint({ date }: { date: string }) {
  const q = useScreen<{ holiday: string | null; weekend: boolean }>(
    "organization/calendar?date=" + encodeURIComponent(date),
  );
  return (
    <small>
      {q.data && (q.data.holiday ?? t("working day"))}
      {q.data?.weekend && " · " + t("weekend")}
    </small>
  );
}
