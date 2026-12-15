import { Charts, ChartEditor } from "./Charts";
import { Dashboard } from "./Dashboard";
export function matchAnalytics(path: string) {
  return (
    path === "/charts" ||
    path === "/charts/edit" ||
    /^\/dashboards\/[a-f0-9-]{36}$/i.test(path)
  );
}
export function AnalyticsPage() {
  const path = window.location.pathname.replace(/\/$/, "");
  if (path === "/charts") return <Charts />;
  if (path === "/charts/edit") return <ChartEditor />;
  return <Dashboard id={path.split("/").pop()!} />;
}
