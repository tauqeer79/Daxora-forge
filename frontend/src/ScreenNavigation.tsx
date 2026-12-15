import { t } from "./i18n";
import { Component, type ReactNode } from "react";
import { matchPath, useNavigate } from "react-router-dom";
import routes from "./screenRoutes.json";

export class ScreenBoundary extends Component<
  { children: ReactNode },
  { failed: boolean }
> {
  state = { failed: false };
  static getDerivedStateFromError() {
    return { failed: true };
  }
  render() {
    if (this.state.failed) {
      const rollback = new URL(location.href);
      rollback.searchParams.set("classic", "1");
      return (
        <div className="notice bad" role="alert">
          <h2>{t("This screen could not be displayed")}</h2>
          <button onClick={() => location.reload()}>
            {t("Reload screen")}
          </button>
          <a
            className="btn"
            href={rollback.pathname + rollback.search + rollback.hash}
          >
            {t("Open previous interface")}
          </a>
        </div>
      );
    }
    return this.props.children;
  }
}
export function ScreenLinks({ children }: { children: ReactNode }) {
  const navigate = useNavigate();
  return (
    <div
      onClick={(e) => {
        if (
          e.defaultPrevented ||
          e.button !== 0 ||
          e.ctrlKey ||
          e.altKey ||
          e.metaKey ||
          e.shiftKey
        )
          return;
        const a = (e.target as Element).closest(
          "a[href]",
        ) as HTMLAnchorElement | null;
        if (!a || a.target || a.hasAttribute("download")) return;
        const url = new URL(a.href, location.href);
        // The warehouse workbench keeps its bookmarked hash routes. Public authentication
        // and administrator entry points always traverse ASP.NET authorization middleware.
        if (
          url.origin !== location.origin ||
          url.hash ||
          url.searchParams.has("classic") ||
          ["/workspace", "/login", "/setup"].includes(url.pathname) ||
          url.pathname.startsWith("/admin/")
        )
          return;
        if (!routes.some((template) => matchPath(template, url.pathname)))
          return;
        e.preventDefault();
        navigate(url.pathname + url.search);
      }}
    >
      {children}
    </div>
  );
}
