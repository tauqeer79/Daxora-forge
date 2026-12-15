import { Predictions } from "./Predictions";
import { Experiments } from "./Experiments";
import { FeatureStore } from "./FeatureStore";
import { Ask } from "./Ask";
import { DataIq } from "./DataIq";
import { Charts, ChartEditor } from "./Charts";
import { Dashboard } from "./Dashboard";
export function matchAnalytics(path: string) {
  return (
    path === "/predictions" || path === "/experiments" ||
    path === "/feature-store" ||
    path === "/ask" ||
    path === "/data-iq" ||
    path === "/charts" ||
    path === "/charts/edit" ||
    /^\/dashboards\/[a-f0-9-]{36}$/i.test(path)
  );
}
export function AnalyticsPage() {
  const path = window.location.pathname.replace(/\/$/, "");
  if (path === "/predictions") return <Predictions />;
  if (path === "/experiments") return <Experiments />;
  if (path === "/feature-store") return <FeatureStore />;
  if (path === "/ask") return <Ask />;
  if (path === "/data-iq") return <DataIq />;
  if (path === "/charts") return <Charts />;
  if (path === "/charts/edit") return <ChartEditor />;
  return <Dashboard id={path.split("/").pop()!} />;
}
