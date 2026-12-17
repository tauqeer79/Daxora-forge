import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  Stats,
  trHeaders,
  useScreen,
} from "./OperationUI";
type Validation = {
  days: number;
  runs: number;
  succeeded: number;
  failed: number;
  cancelled: number;
  connectors: {
    key: string;
    name: string;
    category: string;
    connections: number;
    connectionsTestedOk: number;
    connectionsFailingTest: number;
    connectionsNeverTested: number;
    runsAsSource: number;
    runsAsTarget: number;
    succeeded: number;
    failed: number;
    successRate: number | null;
    rowsWritten: number;
    medianRowsPerSecond: number | null;
    lastSuccess: string;
    proven: string[];
  }[];
  recovery: {
    failedRuns: number;
    retries: number;
    retriesSucceeded: number;
    agentLost: number;
    lateResultsAccepted: number;
    driftStops: number;
    cancelled: number;
  };
  reconciliation: { passed: number; failed: number; notChecked: number };
  agents: {
    id: string;
    name: string;
    version: string;
    host: string;
    lastSeen: string;
    online: boolean;
    revoked: boolean;
    runs: number;
    failed: number;
    lost: number;
  }[];
  unverified: { connector: string; reason: string; what: string; at: string }[];
};
export function ValidationScreen() {
  const [days, setDays] = useState(30);
  const q = useScreen<Validation>("admin/validation?days=" + days);
  const d = q.data;
  return (
    <>
      <Heading
        title="Enterprise validation"
        subtitle="What this installation has actually run: connectors, success rates, throughput, recovery, reconciliation and agent health, and what has never been exercised."
      >
        <select
          aria-label={t("Period")}
          value={days}
          onChange={(e) => setDays(+e.target.value)}
        >
          {[7, 30, 90].map((n) => (
            <option value={n} key={n}>
              {t("Last " + n + " days")}
            </option>
          ))}
        </select>
      </Heading>
      <ErrorNotice error={q.error} />
      {q.isLoading && <Loading />}
      {d && (
        <>
          <Stats
            items={[
              ["finished runs", d.runs],
              [
                "succeeded (cancelled runs excluded)",
                d.succeeded + d.failed
                  ? ((100 * d.succeeded) / (d.succeeded + d.failed)).toFixed(
                      1,
                    ) + "%"
                  : "—",
              ],
              ["failed", d.failed],
              [
                "connectors with a successful run",
                d.connectors.filter((c) => c.succeeded > 0).length,
              ],
            ]}
          />
          <section className="panel">
            <h2>{t("Connector evidence")}</h2>
            {d.connectors.length ? (
              <div style={{ overflowX: "auto" }}>
                <PagedTable className="data">
                  <thead>
                    <tr>
                      {trHeaders([
                        "Connector",
                        "Connections",
                        "Source runs",
                        "Target runs",
                        "Success",
                        "Rows written",
                        "Median rows/s",
                        "Last success",
                        "Proven",
                      ])}
                    </tr>
                  </thead>
                  <tbody>
                    {d.connectors.map((c) => (
                      <tr key={c.key}>
                        <td>
                          <b>{c.name}</b> <small>{c.category}</small>
                        </td>
                        <td
                          title={
                            c.connectionsTestedOk +
                            " OK, " +
                            c.connectionsFailingTest +
                            " failed, " +
                            c.connectionsNeverTested +
                            " never tested"
                          }
                        >
                          {c.connections}
                        </td>
                        <td>{c.runsAsSource}</td>
                        <td>{c.runsAsTarget}</td>
                        <td>
                          {c.successRate === null
                            ? "—"
                            : c.successRate.toFixed(1) +
                              "% (" +
                              c.succeeded +
                              "/" +
                              (c.succeeded + c.failed) +
                              ")"}
                        </td>
                        <td>{c.rowsWritten.toLocaleString()}</td>
                        <td>
                          {c.medianRowsPerSecond?.toLocaleString() ?? "—"}
                        </td>
                        <td>{c.lastSuccess}</td>
                        <td>{c.proven.map((s) => t(s)).join(", ")}</td>
                      </tr>
                    ))}
                  </tbody>
                </PagedTable>
              </div>
            ) : (
              <p>{t("No connector activity recorded.")}</p>
            )}
          </section>
          <section className="panel">
            <h2>{t("Recovery and reconciliation")}</h2>
            <PagedTable className="data">
              <tbody>
                {Object.entries({
                  "Failed runs": d.recovery.failedRuns,
                  "Automatic retries that succeeded":
                    d.recovery.retriesSucceeded + " / " + d.recovery.retries,
                  "Runs whose agent stopped reporting": d.recovery.agentLost,
                  "Late successful results accepted (retry cancelled, nothing loaded twice)":
                    d.recovery.lateResultsAccepted,
                  "Runs stopped by schema drift": d.recovery.driftStops,
                  "Cancelled runs": d.recovery.cancelled,
                  "Reconciliation passed": d.reconciliation.passed,
                  "Reconciliation found a difference": d.reconciliation.failed,
                  "Successful runs not reconciled": d.reconciliation.notChecked,
                }).map(([k, v]) => (
                  <tr key={k}>
                    <td>{t(k)}</td>
                    <td className="right">{v}</td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
          </section>
          <section className="panel">
            <h2>{t("Agents")}</h2>
            {!d.agents.length ? (
              <p>{t("No agents registered.")}</p>
            ) : (
              <PagedTable className="data">
                <thead>
                  <tr>
                    {trHeaders([
                      "Agent",
                      "Version",
                      "Status",
                      "Last seen",
                      "Runs",
                      "Failed",
                      "Stopped reporting",
                    ])}
                  </tr>
                </thead>
                <tbody>
                  {d.agents.map((a) => (
                    <tr key={a.id}>
                      <td>
                        {a.name} <small>{a.host}</small>
                      </td>
                      <td>{a.version}</td>
                      <td>
                        {t(
                          a.revoked
                            ? "Revoked"
                            : a.online
                              ? "Online"
                              : "Offline",
                        )}
                      </td>
                      <td>{a.lastSeen}</td>
                      <td>{a.runs}</td>
                      <td>{a.failed}</td>
                      <td>{a.lost}</td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            )}
          </section>
          <section className="panel">
            <h2>{t("Not verified on this installation")}</h2>
            {!d.unverified.length ? (
              <p>{t("Nothing outstanding in this period.")}</p>
            ) : (
              <PagedTable className="data">
                <thead>
                  <tr>{trHeaders(["Connector", "What", "Why"])}</tr>
                </thead>
                <tbody>
                  {d.unverified.map((u, i) => (
                    <tr key={i}>
                      <td>{u.connector}</td>
                      <td>
                        {u.reason === "NotExercised"
                          ? t(u.what)
                          : t("Connection") + " " + u.what}
                      </td>
                      <td>
                        {u.reason === "NotExercised"
                          ? t(
                              "Declared by the connector; no successful run used it in the selected period.",
                            )
                          : u.reason === "NeverTested"
                            ? t("Never tested.")
                            : t("Last test failed.") + " " + u.at}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            )}
          </section>
        </>
      )}
    </>
  );
}
