import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  ops,
  Stats,
  Status,
  trHeaders,
  useScreen,
} from "./OperationUI";

type Check = {
  category: string;
  name: string;
  status: string;
  message: string;
};
type Failure = {
  when: string;
  target: string;
  action: string;
  actor: string;
  details: string;
  correlationId: string;
};
type Report = {
  correlationId: string;
  generatedDisplay: string;
  zone: string;
  checks: Check[];
  recentFailures: Failure[];
};
function fix(c: Check): [string, string] | null {
  if (c.status === "Healthy") return null;
  if (c.category === "Connections")
    return ["Open Data Sources", "/data-sources"];
  if (c.category === "Runtime")
    return c.name.startsWith("Agent")
      ? ["Runtime Settings", "/admin/runtime"]
      : ["Open Runs", "/runs?status=Failed"];
  if (c.category === "Services" && c.name === "SMTP")
    return ["Email Settings", "/admin/email"];
  if (c.category === "Services" && c.name.includes("LLM"))
    return ["LLM Settings", "/admin/llm"];
  return null;
}
export function DiagnosticsScreen() {
  const access = useScreen<{ canRun: boolean }>("diagnostics");
  const run = useMutation({
    mutationFn: () => ops<Report>("diagnostics", "POST"),
  });
  const [all, setAll] = useState(false),
    [expanded, setExpanded] = useState<number>(),
    [page, setPage] = useState(0);
  const report = run.data,
    problems =
      report?.checks.filter((c) => ["Failed", "Warning"].includes(c.status)) ??
      [];
  const download = () => {
    if (!report) return;
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(report, null, 2)], { type: "application/json" }),
    );
    const link = document.createElement("a");
    link.href = url;
    link.download = "diagnostics-" + report.correlationId + ".json";
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  };
  return (
    <>
      <Heading
        title="Diagnostics"
        subtitle="Live checks of the metadata store, encryption, every enabled connection, the LLM and SMTP."
      >
        {access.data?.canRun && (
          <button
            className="btn primary"
            disabled={run.isPending}
            onClick={() => {
              setPage(0);
              setExpanded(undefined);
              run.mutate();
            }}
          >
            {t(run.isPending ? "Running checks…" : "Run environment test")}
          </button>
        )}
        {report && (
          <button className="btn" onClick={download}>
            {t("Download report")}
          </button>
        )}
      </Heading>
      <ErrorNotice error={access.error ?? run.error} />
      {access.isPending ? (
        <Loading />
      ) : !access.data?.canRun ? (
        <p>{t("Your role cannot run diagnostics.")}</p>
      ) : !report ? (
        <section className="panel">
          {t(
            "Run the environment test to check each component. Connection checks contact the real systems and update each connection's last test result.",
          )}
        </section>
      ) : (
        <>
          <Stats
            items={[
              [
                "Healthy",
                report.checks.filter((c) => c.status === "Healthy").length,
              ],
              [
                "Failed",
                report.checks.filter((c) => c.status === "Failed").length,
              ],
              [
                "Not configured",
                report.checks.filter((c) => c.status === "NotConfigured")
                  .length,
              ],
              ["Run ID", report.correlationId],
            ]}
          />
          <section className="panel">
            <div className="panel-head">
              <h2>
                {problems.length
                  ? problems.length + " " + t("thing(s) need a look")
                  : t("Everything checked is working")}
              </h2>
              <label className="check">
                <input
                  type="checkbox"
                  checked={all}
                  onChange={(e) => setAll(e.target.checked)}
                />
                {t("Show all checks")}
              </label>
            </div>
            <small>
              {report.generatedDisplay} {report.zone}
            </small>
            <PagedTable className="data">
              <thead>
                <tr>
                  {trHeaders([
                    "Area",
                    "Check",
                    "Status",
                    "Detail",
                    "What to do",
                  ])}
                </tr>
              </thead>
              <tbody>
                {(all ? report.checks : problems)
                  .slice()
                  .sort((a, b) => rank(a.status) - rank(b.status))
                  .map((c, i) => {
                    const action = fix(c);
                    return (
                      <tr key={i}>
                        <td>{c.category}</td>
                        <td>{c.name}</td>
                        <td>
                          <Status value={c.status} />
                        </td>
                        <td>{c.message}</td>
                        <td>
                          {action && (
                            <a href={action[1]} className="btn small">
                              {t(action[0])}
                            </a>
                          )}
                        </td>
                      </tr>
                    );
                  })}
              </tbody>
            </PagedTable>
          </section>
          <section className="panel">
            <h2>{t("Recent errors")}</h2>
            {report.recentFailures.length === 0 ? (
              <p>{t("No failed actions in the audit trail.")}</p>
            ) : (
              <>
                <PagedTable className="data">
                  <thead>
                    <tr>{trHeaders(["When", "What", "Error"])}</tr>
                  </thead>
                  <tbody>
                    {report.recentFailures
                      .slice(page * 10, page * 10 + 10)
                      .map((f, i) => (
                        <tr key={i}>
                          <td>{f.when}</td>
                          <td>
                            {f.target}
                            <small>
                              {f.action} · {f.actor}
                            </small>
                          </td>
                          <td>
                            <button
                              className="btn small"
                              aria-expanded={expanded === i}
                              onClick={() =>
                                setExpanded(expanded === i ? undefined : i)
                              }
                            >
                              {expanded === i
                                ? f.details
                                : f.details.length > 110
                                  ? f.details.slice(0, 110) + "…"
                                  : f.details}
                            </button>
                            {expanded === i && <small>{f.correlationId}</small>}
                          </td>
                        </tr>
                      ))}
                  </tbody>
                </PagedTable>
                <button
                  disabled={!page}
                  onClick={() => {
                    setPage(page - 1);
                    setExpanded(undefined);
                  }}
                >
                  {t("Previous")}
                </button>
                <button
                  disabled={(page + 1) * 10 >= report.recentFailures.length}
                  onClick={() => {
                    setPage(page + 1);
                    setExpanded(undefined);
                  }}
                >
                  {t("Next")}
                </button>
              </>
            )}
          </section>
        </>
      )}
    </>
  );
}
const rank = (s: string) => (s === "Failed" ? 0 : s === "Warning" ? 1 : 2);
