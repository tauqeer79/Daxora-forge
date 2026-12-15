import { RuntimeScreen } from "./Runtime";
import { AggregatesScreen } from "./Aggregates";
import { OrganizationScreen } from "./Organization";
import { ProductsScreen } from "./Products";
import { EmailScreen } from "./Email";
import { DiagnosticsScreen } from "./Diagnostics";
import { QualityScreen, CostScreen } from "./QualityCost";
import { DeploymentsScreen } from "./Deployments";
import { ScenariosScreen } from "./Scenarios";
import { LineageScreen, LineageExportScreen, ImpactScreen } from "./Lineage";
import { ConnectionOwnershipScreen, PluginsScreen } from "./Administration";
import {
  AttentionScreen,
  MonitorHubScreen,
  MonitoringScreen,
} from "./Monitoring";
import { RunDetailScreen } from "./RunDetail";
import { DriftScreen } from "./SchemaDrift";
import { FreshnessScreen, NotificationsScreen } from "./ServiceHealth";
import { ValidationScreen } from "./Validation";
import {
  BackupScreen,
  ChangeStreamsScreen,
  ComplianceScreen,
} from "./Governance";
import { AuditScreen } from "./Audit";
import { BackfillScreen, BackfillsScreen } from "./Backfills";
import { RunsScreen } from "./Runs";
import { SchedulesScreen } from "./Schedules";

export const operationsRoutes = [
  "/admin/runtime",
  "/rolling-aggregates",
  "/rolling-aggregates/:id",
  "/admin/organization",
  "/data-products",
  "/admin/email",
  "/diagnostics",
  "/data-quality",
  "/cost",
  "/deployments",
  "/scenarios",
  "/lineage",
  "/admin/lineage",
  "/impact",
  "/admin/connections",
  "/admin/plugins",
  "/runs/:id",
  "/attention",
  "/monitor",
  "/monitoring",
  "/schema-drift",
  "/freshness",
  "/notifications",
  "/admin/change-streams",
  "/admin/backup",
  "/admin/compliance",
  "/admin/validation",
  "/runs",
  "/schedules",
  "/admin/audit",
  "/backfills",
  "/backfills/:id",
];
export function OperationsScreen({ path }: { path: string }) {
  switch (path) {
    case "/admin/runtime":
      return <RuntimeScreen />;
    case "/rolling-aggregates":
      return <AggregatesScreen />;
    case "/admin/organization":
      return <OrganizationScreen />;
    case "/data-products":
      return <ProductsScreen />;
    case "/admin/email":
      return <EmailScreen />;
    case "/diagnostics":
      return <DiagnosticsScreen />;
    case "/data-quality":
      return <QualityScreen />;
    case "/cost":
      return <CostScreen />;
    case "/deployments":
      return <DeploymentsScreen />;
    case "/scenarios":
      return <ScenariosScreen />;
    case "/lineage":
      return <LineageScreen />;
    case "/admin/lineage":
      return <LineageExportScreen />;
    case "/impact":
      return <ImpactScreen />;
    case "/admin/connections":
      return <ConnectionOwnershipScreen />;
    case "/admin/plugins":
      return <PluginsScreen />;
    case "/attention":
      return <AttentionScreen />;
    case "/monitor":
      return <MonitorHubScreen />;
    case "/monitoring":
      return <MonitoringScreen />;
    case "/schema-drift":
      return <DriftScreen />;
    case "/freshness":
      return <FreshnessScreen />;
    case "/notifications":
      return <NotificationsScreen />;
    case "/admin/change-streams":
      return <ChangeStreamsScreen />;
    case "/admin/backup":
      return <BackupScreen />;
    case "/admin/compliance":
      return <ComplianceScreen />;
    case "/admin/validation":
      return <ValidationScreen />;
    case "/runs":
      return <RunsScreen />;
    case "/schedules":
      return <SchedulesScreen />;
    case "/admin/audit":
      return <AuditScreen />;
    case "/backfills":
      return <BackfillsScreen />;
  }
  const aggregate = /^\/rolling-aggregates\/([a-f\d-]+)$/i.exec(path);
  if (aggregate)
    return <AggregatesScreen key={aggregate[1]} id={aggregate[1]} />;
  const run = /^\/runs\/([a-f\d-]+)$/i.exec(path);
  if (run) return <RunDetailScreen key={run[1]} id={run[1]} />;
  const backfill = /^\/backfills\/([a-f\d-]+)$/i.exec(path);
  return backfill ? <BackfillScreen id={backfill[1]} /> : null;
}
