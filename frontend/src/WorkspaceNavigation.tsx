import {
  Activity,
  BookOpen,
  ChevronDown,
  ChevronLeft,
  Database,
  Folder,
  GitBranch,
  Home,
  Layers,
  Shield,
  Wrench,
  Users,
} from "lucide-react";
import { useTranslation } from "react-i18next";

export type NavigationGroup = {
  label: string;
  key: string;
  home: string;
  blurb: string;
  aliases: string[];
  links: {
    label: string;
    href: string;
    hint: string;
    advanced: boolean;
    group: string;
  }[];
};
function matches(path: string, href: string) {
  const url = href.split("?")[0].replace(/\/$/, "");
  return path === url || path.startsWith(url + "/");
}
const outside = [
  "/projects",
  "/overview",
  "/runs",
  "/attention",
  "/monitoring",
  "/monitor",
  "/freshness",
  "/guide",
  "/admin",
  "/diagnostics",
  "/cost",
  "/account",
  "/inbox",
];
function menuLabel(group: NavigationGroup, translate: (key: string) => string) {
  switch (group.key) {
    case "monitor": return translate("Operations");
    case "pipelines": return translate("Pipelines");
    case "data": return translate("Data sources");
    default: return group.label;
  }
}
const icons = {
  overview: Home,
  data: Database,
  pipelines: GitBranch,
  insights: Activity,
  monitor: Shield,
  admin: Wrench,
};
function selected(groups: NavigationGroup[], path: string) {
  return groups.find(
    (g) =>
      g.links.some((l) => matches(path, l.href)) ||
      g.aliases?.some((a) => matches(path, a)),
  );
}
export function WorkspaceNavigation({
  groups,
  focus,
  name,
  dashboardsOnly,
}: {
  groups: NavigationGroup[];
  focus: string | null;
  name?: string;
  dashboardsOnly: boolean;
}) {
  const { t } = useTranslation();
  const path = location.pathname;
  const inside = !!focus || !outside.some((h) => matches(path, h));
  const current = selected(groups, path);
  const item = (
    href: string,
    label: string,
    Icon: typeof Home,
    active: boolean,
    hint?: string,
  ) => (
    <a
      key={href}
      href={href}
      title={hint ?? label}
      className={active ? "active" : undefined}
      aria-current={active ? "page" : undefined}
    >
      <Icon size={16} />
      <span className="nl">{label}</span>
    </a>
  );
  return (
    <nav className="side-nav">
      {!dashboardsOnly && item("/overview", t("Home"), Home, path === "/overview")}
      {!dashboardsOnly &&
        item(
          "/workspace",
          t("Warehouses"),
          Layers,
          path === "/workspace",
          t("Create data warehouse"),
        )}
      {inside ? (
        <>
          <a
            className="nav-project"
            href={focus ? "/projects/" + focus : "/flow"}
          >
            <span className="dot" />
            <span className="nl">
              <b>{name || t("Shared space")}</b>
              <small>
                {t(focus ? "Project" : "Items outside any project")}
              </small>
            </span>
          </a>
          <a className="nav-leave" href="/projects?leave=1">
            <ChevronLeft size={14} />
            <span className="nl">{t("All projects")}</span>
          </a>
          {groups
            .filter(
              (g) =>
                g.key !== "admin" && (g.key !== "overview" || !!focus) && (!dashboardsOnly || g.key === "insights"),
            )
            .map((g) => {
              const href = dashboardsOnly
                ? "/dashboards"
                : g.key === "overview" && focus
                  ? "/projects/" + focus
                  : (g.links.find((l) => l.href === g.home)?.href ??
                    g.links[0]?.href);
              return (
                href &&
                item(
                  href,
                  menuLabel(g, t),
                  icons[g.key as keyof typeof icons] ?? Folder,
                  g === current,
                  g.blurb,
                )
              );
            })}
        </>
      ) : (
        <>
          {item("/projects", t("Projects"), Folder, path === "/projects")}
          {item(
            "/monitor",
            t("Operations"),
            Shield,
            current?.key === "monitor",
          )}
          {item("/guide", t("Learning guide"), BookOpen, path === "/guide")}
        </>
      )}
      {groups.find(g=>g.key==="admin")?.links.some(l=>l.href==="/admin/users") &&
        item("/admin/users",t("Users & Roles"),Users,path==="/admin/users")}
    </nav>
  );
}

export function WorkspaceTabs({ groups }: { groups: NavigationGroup[] }) {
  const { t } = useTranslation();
  const path = location.pathname;
  const g = selected(groups, path);
  if (!g || g.key === "overview" || path === "/workspace") return null;
  const standard = g.links.filter((l) => !l.advanced),
    advanced = g.links.filter((l) => l.advanced);
  const Icon = icons[g.key as keyof typeof icons] ?? Folder;
  return (
    <nav className="ws-bar" aria-label={g.label}>
      <span className="ws-name" title={g.blurb}>
        <Icon size={15} />
        {menuLabel(g, t)}
      </span>
      <div className="ws-tabs">
        {[...new Set(standard.map((l) => l.group))].map((name) => (
          <span className="ws-group" key={name}>
            {standard
              .filter((l) => l.group === name)
              .map((l) => (
                <a
                  key={l.href}
                  className={"ws-tab" + (matches(path, l.href) ? " on" : "")}
                  href={l.href}
                  title={l.hint || l.label}
                >
                  {l.label}
                </a>
              ))}
          </span>
        ))}
        {advanced.length > 0 && (
          <details className="ws-more">
            <summary className="ws-tab">
              {t("Advanced tools")}
              <ChevronDown size={12} />
            </summary>
            <ul>
              {advanced.map((l) => (
                <li key={l.href}>
                  <a href={l.href}>
                    <span>{l.label}</span>
                    <small>{l.hint}</small>
                  </a>
                </li>
              ))}
            </ul>
          </details>
        )}
      </div>
    </nav>
  );
}

export function AdminNavigation({ group }: { group?: NavigationGroup }) {
  const { t } = useTranslation();
  if (!group) return null;
  return (
    <details className="admin-menu">
      <summary title={group.label}>
        <Wrench size={15} />
        <span>{t("Admin")}</span>
      </summary>
      <div className="admin-pop">
        {[...new Set(group.links.map((l) => l.group))].map((name) => (
          <div className="admin-col" key={name}>
            <small>{name}</small>
            {group.links
              .filter((l) => l.group === name)
              .map((l) => (
                <a href={l.href} key={l.href}>
                  {l.label}
                </a>
              ))}
          </div>
        ))}
      </div>
    </details>
  );
}
