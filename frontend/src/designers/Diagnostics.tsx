import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { api } from "../api";
import { t } from "../i18n";
import { useAction } from "./CatalogShared";
type Advice = { id: string; title: string; evidence: string; impact: string; change: string };
type Plan = {
  stages: {
    name: string;
    location: string;
    rowsIn: number | null;
    rowsOut: number | null;
    basis: string;
    heldBytes: number | null;
    lastRunRows: number | null;
    lastRunSeconds: number | null;
  }[];
  facts: string[];
  warnings: string[];
  recommendations: string[];
  strategies: {
    title: string;
    available: boolean;
    current: boolean;
    recommended: boolean;
    benefit: string;
    cost: string;
    blockers: string[];
  }[];
};
type Debug = {
  firstProblem: number | null;
  sourceRowsRead: number;
  sourceFailed: boolean;
  failed: boolean;
  branchesNotTraced: boolean;
  failure: string | null;
  steps: {
    index: number;
    name: string;
    status: string;
    reason: string | null;
    in: number | null;
    out: number | null;
    rejected: number | null;
    added: string[];
    removed: string[];
    changed: string[];
  }[];
};
export function Diagnostics({
  path,
  disabled, steps, canDebug, revision,
}: {
  path: string;
  disabled: boolean;
  steps: import("./pipelineGraph").Design["steps"];
  canDebug: boolean;
  revision: string;
}) {
  const [advice, setAdvice] = useState<Advice[]>();
  const a = useAction(),
    [plan, show] = useState<Plan>(),
    [sample, trace] = useState<{ steps: typeof steps; result: Debug }>();
  const debug = sample?.steps === steps ? sample.result : undefined;
  return (
    <section className="panel">
      <details id="advisor">
        <summary>{t("Pipeline advisor")}</summary>
        <button disabled={disabled || a.busy} onClick={() => a.run(async () => {
          setAdvice(undefined);
          setAdvice(await api<Advice[]>(path + "/advice"));
        })}>{t("Check this pipeline")}</button>
        {!disabled && advice?.length === 0 && <p>{t("Nothing to suggest")}</p>}
        {!disabled && advice?.map(item => <article key={item.id}>
          <h3>{item.title}</h3>
          <p>{item.evidence}</p>
          <p>{item.impact}</p>
          <p>{item.change}</p>
        </article>)}
      </details>
      <h2>{t("Execution plan and diagnostics")}</h2>
      <div className="toolbar">
        <button
          disabled={disabled || a.busy}
          onClick={() =>
            a.run(async () => show(await api<Plan>(path + "/plan")))
          }
        >
          {t("Estimate execution plan")}
        </button>
        <button
          id="debug-steps"
          disabled={!canDebug || a.busy}
          onClick={() =>
            a.run(async () => { trace(undefined); trace({ steps, result: await api<Debug>(path + "/debug", "POST", { revision, steps }) }); })
          }
        >
          {t("Debug current steps on saved source")}
        </button>
      </div>
      {a.busy && <p role="status">{t("Reading source evidence…")}</p>}
      {a.error && <p role="alert">{a.error.message}</p>}
      {plan && (
        <>
          <h3>{t("Estimated stages")}</h3>
          <div className="designer-table plan-estimate">
            <PagedTable className="data">
              <thead>
                <tr>
                  {[
                    "Stage",
                    "Location",
                    "Rows in",
                    "Rows out",
                    "Memory (bytes)",
                    "Basis",
                    "Last run rows",
                    "Last run seconds",
                  ].map((v) => (
                    <th key={v}>{t(v)}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {plan.stages.map((s, i) => (
                  <tr key={i}>
                    <td>{s.name}</td>
                    <td>{s.location}</td>
                    <td>{s.rowsIn ?? "—"}</td>
                    <td>{s.rowsOut ?? "—"}</td>
                    <td>{s.heldBytes ?? "—"}</td>
                    <td>{s.basis}</td>
                    <td>{s.lastRunRows ?? "—"}</td>
                    <td>{s.lastRunSeconds ?? "—"}</td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
          </div>
          <ul>
            {[...plan.facts, ...plan.warnings, ...plan.recommendations].map((v, i) => (
              <li key={i}>{v}</li>
            ))}
          </ul>
          {plan.strategies.map((s) => (
            <details key={s.title}>
              <summary>
                {s.title} {s.recommended && t("(recommended)")} ·{" "}
                {t(
                  s.current
                    ? "Current"
                    : s.available
                      ? "Available"
                      : "Unavailable",
                )}
              </summary>
              <p>{s.benefit}</p>
              <p>{s.cost}</p>
              <ul>
                {s.blockers.map((b) => (
                  <li key={b}>{b}</li>
                ))}
              </ul>
            </details>
          ))}
        </>
      )}
      {debug && (
        <div id="debug-trace">
          <h3>{t("Step trace")}</h3>
          <p>
            {debug.sourceRowsRead} {t("source row(s) read")}
          </p>
          {!debug.failed && !debug.sourceFailed && debug.firstProblem == null && debug.steps.every(s => ["Passed", "Disabled"].includes(s.status)) &&
            <p>{t("No problem found on the sample")}</p>}
          {debug.sourceFailed && (
            <p role="alert">{debug.failure ?? t("Source read failed.")}</p>
          )}
          {debug.branchesNotTraced && (
            <p>{t("The trace covers the main line.")}</p>
          )}
          <div className="designer-table">
            <PagedTable className="data">
              <thead>
                <tr>
                  {[
                    "Step",
                    "Status",
                    "Rows in",
                    "Rows out",
                    "Rejected",
                    "Schema changes",
                  ].map((v) => (
                    <th key={v}>{t(v)}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {debug.steps.map((s) => (
                  <tr key={s.index}>
                    <td>{s.name}</td>
                    <td>
                      {s.status} {s.reason}
                    </td>
                    <td>{s.in ?? "—"}</td>
                    <td>{s.out ?? "—"}</td>
                    <td>{s.rejected ?? "—"}</td>
                    <td>
                      {[
                        ...s.added.map((v) => "+ " + v),
                        ...s.removed.map((v) => "− " + v),
                        ...s.changed,
                      ].join(", ")}
                    </td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
          </div>
        </div>
      )}
    </section>
  );
}
