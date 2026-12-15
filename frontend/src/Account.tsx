import { t as uiText } from "./i18n";
import { FormEvent, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "./api";

export function AccessDenied() {
  return (
    <div className="page">
      <h1>{uiText("Access denied")}</h1>
      <p className="muted">
        {uiText("Your role does not allow this page. Ask an administrator if you need access.")}
      </p>
      <a className="btn" href="/overview">
        {uiText("Back to Overview")}
      </a>
    </div>
  );
}

export function Account() {
  const role = useQuery({
    queryKey: ["account"],
    queryFn: () =>
      api<{ role: string; description: string; permissions: string[] }>(
        "/account",
      ),
  });
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  async function change(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const data = new FormData(form);
    if (data.get("next") !== data.get("confirm")) {
      setMessage("The new passwords do not match.");
      return;
    }
    setBusy(true);
    try {
      await api("/account/password", "POST", {
        current: data.get("current"),
        next: data.get("next"),
      });
      form.reset();
      setMessage(
        "Password changed. You will be asked to sign in again with the new password.",
      );
    } catch (error) {
      setMessage(
        error instanceof Error ? error.message : "Password change failed.",
      );
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <div className="page-head">
        <h1>{uiText("Your account")}</h1>
      </div>
      {message && <p role="status">{message}</p>}
      <div className="two-col">
        <section className="panel">
          <h2>{uiText("Role and permissions")}</h2>
          {role.error && <p role="alert">{role.error.message}</p>}
          {role.data && (
            <>
              <p>
                <b>{role.data.role}</b> — {role.data.description}
              </p>
              <ul className="plain">
                {role.data.permissions.map((p) => (
                  <li key={p}>✓ {p}</li>
                ))}
              </ul>
            </>
          )}
        </section>
        <form className="panel" onSubmit={change}>
          <h2>{uiText("Change password")}</h2>
          <label>
            {uiText("Current password")}
            <input
              required
              type="password"
              name="current"
              autoComplete="current-password"
            />
          </label>
          <label>
            {uiText("New password")}
            <input
              required
              type="password"
              name="next"
              autoComplete="new-password"
            />
          </label>
          <label>
            {uiText("Confirm new password")}
            <input
              required
              type="password"
              name="confirm"
              autoComplete="new-password"
            />
          </label>
          <p className="muted small">
            {uiText("Changing your password ends every session, including this one, at the next page load.")}
          </p>
          <button className="btn primary" disabled={busy}>
            {uiText("Change password")}
          </button>
        </form>
      </div>
    </>
  );
}
