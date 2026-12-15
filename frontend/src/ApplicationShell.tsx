import { CopilotControl } from "./CopilotControl";
import { ToolbarSearch, ToolbarBadges } from "./Toolbar";
import { useEffect, useState, type ReactNode } from "react";
import { useQuery, useMutation } from "@tanstack/react-query";
import { Menu, Layers, Contrast, Folder, UserRound } from "lucide-react";
import { useTranslation } from "react-i18next";
import { api } from "./api";

type Context = {
  name: string;
  role: string;
  language: string;
  labels: Record<string, string>;
  dashboardsOnly: boolean;
  focus: string | null;
  projects: { id: string; name: string }[];
  navigation: { label: string; links: { label: string; href: string }[] }[];
};
declare global {
  interface Window {
    dfTheme?: { next: () => string; choice: () => string };
  }
}
export function ApplicationShell({ children }: { children: ReactNode }) {
  const { t, i18n } = useTranslation();
  const context = useQuery({
    queryKey: ["application"],
    queryFn: () => api<Context>("/application"),
  });
  const [collapsed, setCollapsed] = useState(
    () => localStorage.getItem("df-react-menu") === "closed",
  );
  const [theme, setTheme] = useState(
    () => window.dfTheme?.choice() ?? "system",
  );
  const focus = useMutation({
    mutationFn: (id: string) =>
      api("/application/focus", "POST", { projectId: id || null }),
    onSuccess: () => location.reload(),
  });
  useEffect(() => {
    if (!context.data) return;
    const lang = context.data.language;
    document.documentElement.lang = lang;
    document.documentElement.dir = lang === "ar" ? "rtl" : "ltr";
    if (context.data.labels)
      i18n.addResourceBundle(
        lang,
        "translation",
        context.data.labels,
        true,
        true,
      );
    void i18n.changeLanguage(lang);
  }, [context.data, i18n]);
  function toggle() {
    setCollapsed(!collapsed);
    localStorage.setItem("df-react-menu", collapsed ? "open" : "closed");
  }
  const logout = useMutation({
    mutationFn: async () => {
      const csrf = await api<{ formFieldName: string; requestToken: string }>(
        "/session",
      );
      const form = document.createElement("form");
      form.method = "POST";
      form.action = "/auth/logout";
      const input = document.createElement("input");
      input.type = "hidden";
      input.name = csrf.formFieldName;
      input.value = csrf.requestToken;
      form.append(input);
      document.body.append(form);
      form.submit();
    },
  });
  const c = context.data;
  return (
    <div
      className={
        "app-shell standalone-shell" + (collapsed ? " sidebar-closed" : "")
      }
    >
      <a className="skip-link" href="#main-content">
        {t("Skip to content")}
      </a>
      <aside className="sidebar" aria-label={t("Main navigation")}>
        <div className="side-top">
          <button
            className="panel-btn"
            onClick={toggle}
            aria-label={t("Hide the menu")}
          >
            <Menu size={17} />
          </button>
          <a className="side-brand" href="/projects">
            <i className="logo">
              <img
                src="/img/logo-mark-white.svg"
                width="22"
                height="22"
                alt=""
              />
            </i>
            <span className="brand-text">
              <b>
                Daxora<span> ETL</span>
              </b>
              <small>{t("Data engineering")}</small>
            </span>
          </a>
        </div>
        <nav className="side-nav">
          {!c?.dashboardsOnly && (
            <a href="/workspace">
              <Layers size={16} />
              {t("Engineering workspace")}
            </a>
          )}
          <a href="/projects">
            <Folder size={16} />
            {t("Projects")}
          </a>
          {c?.navigation.map((g) => (
            <details
              key={g.label}
              open={g.links.some((l) => location.pathname === l.href)}
            >
              <summary>{g.label}</summary>
              {g.links.map((l) => (
                <a
                  key={l.href}
                  href={l.href}
                  aria-current={
                    location.pathname === l.href ? "page" : undefined
                  }
                >
                  {l.label}
                </a>
              ))}
            </details>
          ))}
        </nav>
      </aside>
      <section className="app-main">
        <header className="app-top">
          <button
            className="panel-btn"
            onClick={toggle}
            aria-label={t("Toggle navigation")}
          >
            <Menu size={17} />
          </button>
          <span className="push"></span>
          <a
            className="btn small"
            href={
              "/culture?c=" +
              (c?.language === "ar" ? "en" : "ar") +
              "&r=" +
              encodeURIComponent(
                location.pathname + location.search + location.hash,
              )
            }
          >
            {c?.language === "ar" ? "English" : "العربية"}
          </a>
          {c && <ToolbarSearch navigation={c.navigation} />}
          <ToolbarBadges />
          {c && !c.dashboardsOnly && <CopilotControl />}
          <button
            className="btn small"
            onClick={() => setTheme(window.dfTheme?.next() ?? theme)}
            aria-label={t("Switch theme")}
          >
            <Contrast size={16} />
            {t(theme)}
          </button>
          {!!c?.projects.length && (
            <select
              aria-label={t("Project")}
              disabled={focus.isPending}
              value={c.focus ?? ""}
              onChange={(e) => focus.mutate(e.target.value)}
            >
              <option value="">{t("All projects")}</option>
              {c.projects.map((p) => (
                <option value={p.id} key={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          )}
          <a className="user-box" href="/account">
            <UserRound size={15} />
            <span>
              <b>{c?.name}</b>
              <small>{c?.role}</small>
            </span>
          </a>
          <button
            className="btn small"
            disabled={logout.isPending}
            onClick={() => logout.mutate()}
          >
            {t("Sign out")}
          </button>
        </header>
        <main id="main-content" className="app-content" tabIndex={-1}>
          {(context.error || focus.error || logout.error) && (
            <div role="alert" className="notice bad">
              {(context.error ?? focus.error ?? logout.error)?.message}
            </div>
          )}
          {c ? (
            children
          ) : context.isLoading ? (
            <p role="status">{t("Loading…")}</p>
          ) : null}
        </main>
      </section>
    </div>
  );
}
