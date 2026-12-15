import "./analyticsArabic";
import { Predictions } from "./Predictions";
import { Experiments } from "./Experiments";
import { FeatureStore } from "./FeatureStore";
import { Ask } from "./Ask";
import { DataIq } from "./DataIq";
import { Charts, ChartEditor } from "./Charts";
import { Dashboard } from "./Dashboard";
export { matchAnalytics } from "./routes";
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
