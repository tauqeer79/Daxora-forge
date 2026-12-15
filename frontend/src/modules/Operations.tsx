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
  const backfill = /^\/backfills\/([a-f\d-]+)$/i.exec(path);
  return backfill ? <BackfillScreen id={backfill[1]} /> : null;
}
