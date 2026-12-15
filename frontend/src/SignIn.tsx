import { useEffect, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import {
  Lock,
  Users,
  Globe,
  Info,
  Shield,
  Sparkles,
  Sigma,
} from "lucide-react";
type Access = {
  setup: boolean;
  language: string;
  csrf: { field: string; value: string };
  org: {
    name: string;
    logoDataUrl: string;
    initials: string;
    loginMessage: string;
    supportText: string;
  };
  languages: {
    code: string;
    nativeName: string;
    name: string;
    available: boolean;
  }[];
  labels: Record<string, string>;
  oidc: string | null;
  saml: string | null;
  windows: boolean;
  httpsBlocked: boolean;
  setupInfo: {
    provider: string;
    dataPath: string;
    sharedConfig: string;
    sharedConfigFound: boolean;
    minimum: number;
  } | null;
};
export function SignIn({ setup }: { setup: boolean }) {
  const state = useQuery({
    queryKey: ["signin"],
    queryFn: async () => {
      const r = await fetch("/api/frontend/signin", {
        credentials: "same-origin",
        cache: "no-store",
      });
      if (!r.ok) throw Error("Unable to load sign-in settings.");
      return (await r.json()) as Access;
    },
  });
  const [shown, show] = useState(false);
  const query = new URLSearchParams(location.search);
  const back = query.get("returnUrl") ?? "/overview";
  useEffect(() => {
    if (!state.data) return;
    const c = state.data;
    document.documentElement.lang = c.language;
    document.documentElement.dir = c.language === "ar" ? "rtl" : "ltr";
    if (setup !== c.setup) location.replace(c.setup ? "/setup" : "/login");
  }, [state.data, setup]);
  if (state.error)
    return (
      <main className="auth-card" role="alert">
        {state.error.message}
        <button onClick={() => state.refetch()}>Retry</button>
      </main>
    );
  const c = state.data;
  if (!c || setup !== c.setup) return <main role="status">Loading…</main>;
  const csrf = <input type="hidden" name={c.csrf.field} value={c.csrf.value} />;
  const error = query.get("error") && (
    <div role="alert" className="notice bad">
      {query.get("error")}
    </div>
  );
  if (setup && c.setupInfo)
    return (
      <>
        <header className="public-top">
          <a className="brand" href="/">
            Daxora ETL
          </a>
        </header>
        <main>
          <section className="auth-card">
            <h1>Create the first administrator</h1>
            <div className="help-box small">
              <b>Set this up before?</b> This copy found no users in{" "}
              <b>{c.setupInfo.provider}</b> storage at{" "}
              <code>{c.setupInfo.dataPath}</code>. Check the settings in{" "}
              <code>{c.setupInfo.sharedConfig}</code> (
              {c.setupInfo.sharedConfigFound ? "found" : "not found"}) before
              creating a new account.
            </div>
            <p className="muted">
              This page is available only until the first account exists. Every
              later account is created by an administrator.
            </p>
            {error}
            <form method="post" action="/auth/setup">
              {csrf}
              <label>
                Display name
                <input name="displayName" required />
              </label>
              <label>
                Username
                <input
                  name="userName"
                  autoComplete="username"
                  required
                  minLength={3}
                  maxLength={64}
                />
              </label>
              <label>
                Email
                <input type="email" name="email" />
              </label>
              <label>
                Password
                <input
                  type="password"
                  name="password"
                  autoComplete="new-password"
                  required
                  minLength={c.setupInfo.minimum}
                />
              </label>
              <label>
                Confirm password
                <input
                  type="password"
                  name="confirm"
                  autoComplete="new-password"
                  required
                />
              </label>
              <p className="muted small">
                At least {c.setupInfo.minimum} characters, mixing three of:
                upper case, lower case, digits, symbols.
              </p>
              <button className="btn primary wide">Create administrator</button>
            </form>
          </section>
        </main>
      </>
    );
  const l = c.labels;
  return (
    <main className="auth-shell">
      <div className="ax">
        <aside className="ax-brand">
          <div className="lx-grid" />
          <div className="lx-orb a" />
          <div className="lx-orb b" />
          <a className="ax-logo" href="/">
            <img src="/img/logo-mark-white.svg" alt="" width="34" height="34" />
            <em className="wm">
              Daxora <b>ETL</b>
            </em>
          </a>
          <div className="ax-pitch">
            <h2>
              Raw data in.
              <br />
              <span>Trusted answers out.</span>
            </h2>
            <img
              className="ax-flow"
              src="/img/flow-anim.svg"
              alt=""
              width="600"
              height="440"
            />
            <ul className="ax-points">
              <li>
                <Sparkles size={16} /> Describe pipelines and steps in plain
                words
              </li>
              <li>
                <Sigma size={16} /> Daily, weekly and monthly totals that stay
                live
              </li>
              <li>
                <Shield size={16} /> Checked, versioned and audited loads
              </li>
            </ul>
          </div>
          <small className="ax-foot">
            Secrets stay encrypted on your servers · AI never runs SQL
          </small>
        </aside>
        <section className="ax-main">
          <div className="ax-top">
            <a className="ax-back" href="/">
              ← Daxora ETL
            </a>
            <details className="ax-lang">
              <summary>
                <Globe size={15} />
                {c.languages.find((x) => x.code === c.language)?.nativeName}
              </summary>
              <ul>
                {c.languages.map((x) => (
                  <li key={x.code}>
                    {x.available ? (
                      <a
                        href={
                          "/culture?c=" +
                          x.code +
                          "&r=" +
                          encodeURIComponent(
                            location.pathname + location.search,
                          )
                        }
                      >
                        {x.nativeName} <small>{x.name}</small>
                      </a>
                    ) : (
                      <span className="off">
                        {x.nativeName} <small>{l.soon}</small>
                      </span>
                    )}
                  </li>
                ))}
              </ul>
            </details>
          </div>
          <div className="ax-card">
            <div className="ax-org">
              {c.org.logoDataUrl ? (
                <img src={c.org.logoDataUrl} alt={c.org.name} />
              ) : c.org.initials ? (
                <span className="ax-initials">{c.org.initials}</span>
              ) : (
                <img src="/img/favicon.svg" alt="" />
              )}
              <b>{c.org.name}</b>
            </div>
            <h1>{l.title}</h1>
            <p className="muted">{l.subtitle}</p>
            {c.org.loginMessage && (
              <div className="ax-notice">
                <Info size={15} />
                {c.org.loginMessage}
              </div>
            )}
            {c.httpsBlocked && (
              <div className="notice bad">
                This server accepts sign-ins over HTTPS only.
              </div>
            )}
            {error}
            {query.get("signedOut") === "1" && (
              <div role="status" className="notice">
                {l.signedout}
              </div>
            )}
            <form method="post" action="/auth/login">
              {csrf}
              <input type="hidden" name="returnUrl" value={back} />
              <label>
                {l.username}
                <span className="ax-field">
                  <Users size={16} />
                  <input
                    name="userName"
                    autoComplete="username"
                    required
                    autoFocus
                  />
                </span>
              </label>
              <label>
                {l.password}
                <span className="ax-field">
                  <Lock size={16} />
                  <input
                    name="password"
                    type={shown ? "text" : "password"}
                    autoComplete="current-password"
                    required
                  />
                  <button
                    type="button"
                    className="ax-show"
                    aria-pressed={shown}
                    onClick={() => show(!shown)}
                  >
                    {l.show}
                  </button>
                </span>
              </label>
              <button type="submit" className="btn primary wide ax-submit">
                {l.submit} →
              </button>
            </form>
            {(c.oidc || c.saml || c.windows) && (
              <div className="ax-or">{l.or}</div>
            )}
            {[
              [c.oidc, "/auth/sso/start"],
              [c.saml, "/auth/saml/start"],
              [c.windows ? l.windows : null, "/auth/windows"],
            ].map(
              ([label, url]) =>
                label && (
                  <a
                    className="btn wide"
                    key={url}
                    href={url + "?returnUrl=" + encodeURIComponent(back)}
                  >
                    {label}
                  </a>
                ),
            )}
            <p className="muted small ax-help">
              {l.lockout} {c.org.supportText}
            </p>
          </div>
        </section>
      </div>
    </main>
  );
}

