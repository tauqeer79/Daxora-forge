import { FormEvent, useState } from "react";
import { t } from "../i18n";
import { ErrorNotice, Heading, Loading, ops, useScreen } from "./OperationUI";

type Settings = {
  host: string;
  port: number;
  userName: string;
  fromAddress: string;
  fromName: string;
  recipients: string;
  useTls: boolean;
  notifyOnFailure: boolean;
  notifyAfterRetries: number;
  notifyOnSchemaDrift: boolean;
  notifyOnSuccess: boolean;
  notifyOnQualityThreshold: boolean;
  notifyOnRuntimeOffline: boolean;
  dailySummary: boolean;
  dailySummaryHour: number;
};
type View = { settings: Settings; hasSmtpPassword: boolean };
export function EmailScreen() {
  const query = useScreen<View>("email");
  return (
    <>
      <Heading title="Email Settings" subtitle="SMTP server and alert rules." />
      <ErrorNotice error={query.error} />
      {query.isPending ? (
        <Loading />
      ) : (
        query.data && (
          <EmailForm initial={query.data} reload={() => query.refetch()} />
        )
      )}
    </>
  );
}
function EmailForm({ initial, reload }: { initial: View; reload: () => void }) {
  const [s, set] = useState(initial.settings),
    [password, setPassword] = useState(""),
    [clear, setClear] = useState(false),
    [to, setTo] = useState(""),
    [busy, setBusy] = useState(false),
    [error, setError] = useState<Error | null>(null),
    [notice, setNotice] = useState("");
  const update = <K extends keyof Settings>(key: K, value: Settings[K]) =>
    set((prev) => ({ ...prev, [key]: value }));
  async function save(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    setNotice("");
    try {
      await ops("email", "PUT", {
        settings: s,
        newPassword: password,
        clearPassword: clear,
      });
      setPassword("");
      setClear(false);
      reload();
      setNotice(t("Email settings saved."));
    } catch (e) {
      setError(e as Error);
    } finally {
      setBusy(false);
    }
  }
  async function test(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    setNotice("");
    try {
      const r = await ops<{ success: boolean; message: string }>(
        "email/test",
        "POST",
        { to },
      );
      if (!r.success) throw new Error(r.message);
      setNotice(r.message);
    } catch (e) {
      setError(e as Error);
    } finally {
      setBusy(false);
    }
  }
  const textField = (
    key: "host" | "userName" | "fromAddress" | "fromName" | "recipients",
    label: string,
    type = "text",
  ) => (
    <label>
      {t(label)}
      <input
        type={type}
        value={s[key]}
        onChange={(e) => update(key, e.target.value)}
      />
    </label>
  );
  const number = (
    key: "port" | "notifyAfterRetries" | "dailySummaryHour",
    label: string,
    min: number,
    max: number,
  ) => (
    <label>
      {t(label)}
      <input
        required
        type="number"
        min={min}
        max={max}
        value={s[key]}
        onChange={(e) => update(key, Number(e.target.value))}
      />
    </label>
  );
  const check = (
    key:
      | "useTls"
      | "notifyOnFailure"
      | "notifyOnSchemaDrift"
      | "notifyOnQualityThreshold"
      | "notifyOnRuntimeOffline"
      | "dailySummary"
      | "notifyOnSuccess",
    label: string,
  ) => (
    <label className="check">
      <input
        type="checkbox"
        checked={s[key]}
        onChange={(e) => update(key, e.target.checked)}
      />
      {t(label)}
    </label>
  );
  return (
    <>
      <ErrorNotice error={error} />
      {notice && (
        <p role="status" className="notice">
          {notice}
        </p>
      )}
      <form onSubmit={save}>
        <div className="two-col">
          <section className="panel">
            <h2>{t("SMTP server")}</h2>
            <div className="form-grid">
              {textField("host", "Host")}
              {number("port", "Port", 1, 65535)}
              {check("useTls", "Use TLS")}
              {textField("userName", "User name")}
              <label>
                {t("Password")}
                <input
                  type="password"
                  value={password}
                  autoComplete="new-password"
                  onChange={(e) => setPassword(e.target.value)}
                />
              </label>
              {initial.hasSmtpPassword && (
                <label className="check">
                  <input
                    type="checkbox"
                    checked={clear}
                    onChange={(e) => setClear(e.target.checked)}
                  />
                  {t("Clear saved password")}
                </label>
              )}
              {textField("fromAddress", "Sender address", "email")}
              {textField("fromName", "Sender name")}
            </div>
          </section>
          <section className="panel">
            <h2>{t("Alert rules")}</h2>
            {textField("recipients", "Recipients")}
            {check("notifyOnFailure", "Failed runs")}
            {number("notifyAfterRetries", "Notify after retries", 0, 20)}
            {check("notifyOnSchemaDrift", "Schema drift")}
            {check(
              "notifyOnQualityThreshold",
              "Data-quality threshold breached",
            )}
            {check("notifyOnRuntimeOffline", "Runtime agent offline")}
            {check("dailySummary", "Daily summary")}
            {s.dailySummary &&
              number(
                "dailySummaryHour",
                "Send at (hour, display time zone)",
                0,
                23,
              )}
            {check("notifyOnSuccess", "Successful runs")}
          </section>
        </div>
        <button className="btn primary" disabled={busy}>
          {t("Save")}
        </button>
      </form>
      <form className="panel" onSubmit={test}>
        <label>
          {t("Send a test message to…")}
          <input
            type="email"
            required
            value={to}
            onChange={(e) => setTo(e.target.value)}
          />
        </label>
        <button className="btn" disabled={busy}>
          {t("Send test email")}
        </button>
        <p className="small muted">
          {t(
            "The test uses the saved settings. Save first if you changed anything.",
          )}
        </p>
      </form>
    </>
  );
}
