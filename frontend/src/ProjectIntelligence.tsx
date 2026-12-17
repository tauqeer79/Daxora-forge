import { PagedTable } from "./PagedTable";
import { t as uiText } from "./i18n";
import { useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { api } from "./api";
type Finding = {
  id: string;
  pipelineId: string | null;
  pipelineName: string;
  kind: string;
  category: string;
  status: string;
  severity: string;
  confidence: string;
  certainty: string;
  title: string;
  discovery: string;
  reason: string;
  impact: string[];
  recommendation: string;
  expected: string;
  actionable: boolean;
  signature: string;
  evidenceHash: string;
  history: {
    at: string;
    by: string;
    from: string | null;
    to: string;
    note: string;
  }[];
  evidence: { label: string; value: string; link: string; at: string | null }[];
};
type Plan = {
  id: string;
  findingId: string;
  pipelineName: string;
  state: string;
  breaking: boolean;
  fromVersion: number;
  toVersion: number | null;
  changes: string[];
  steps: { kind: string; state: string; notes: string[] }[];
  measures: {
    label: string;
    before: string;
    estimated: string;
    actual: string;
  }[];
};
type View = {
  projectName: string;
  summary: string;
  canAct: boolean;
  canChange: boolean;
  reviewedDeploys: boolean;
  open: Finding[];
  closed: Finding[];
  plans: Plan[];
  recent: {
    id: string;
    at: string; by: string; triggers: string[];
    pipelinesChecked: number;
    created: number;
    reopened: number;
    updated: number;
    resolved: number;
  }[];
};
export function ProjectIntelligence({ id }: { id: string }) {
  const base = "/projects/" + id + "/intelligence";
  const q = useQuery({
    queryKey: ["project-intelligence", id],
    queryFn: () => api<View>(base),
  });
  const [analyses, showAnalyses] = useState(new URLSearchParams(location.search).get("tab")==="analyses");
  const [showClosed, closed] = useState(
      () => new URLSearchParams(location.search).get("tab") === "closed",
    ),
    [selected, select] = useState(""),
    [reason, setReason] = useState(""),
    [consent, accept] = useState(false);
  const finding = q.data?.open
    .concat(q.data.closed)
    .find((f) => f.id === selected);
  const flow = useQuery({
    queryKey: ["finding-flow", id, selected],
    enabled: !!finding?.pipelineId,
    queryFn: () =>
      api<{ source: string; destination: string; steps: string[] }>(
        base + "/findings/" + selected + "/flow",
      ),
  });
  const change = useMutation({
    mutationFn: ({ path, action }: { path: string; action: string }) =>
      api(base + path, "POST", { action, reason, acceptBreaking: consent }),
    onSuccess: async () => {
      setReason("");
      accept(false);
      await q.refetch();
    },
  });
  const v = q.data,
    error = change.error ?? q.error;
  const act = (path: string, action: string) => change.mutate({ path, action });
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{uiText("Project Intelligence")}</h1>
          <a href={"/projects/" + id}>{v?.projectName}</a>
        </div>
        {v?.canAct && (
          <button
            className="btn"
            disabled={change.isPending}
            onClick={() => act("/analyze", "analyze")}
          >
            {uiText("Analyze project")}
          </button>
        )}
      </div>
      {change.isSuccess && change.variables.action === "dismiss" && (
        <p className="notice" role="status">{uiText("Dismissed.")}</p>
      )}
      {change.isSuccess && change.variables?.action === "analyze" && (
        <p className="notice good" role="status">
          {uiText("Analysis finished")}
        </p>
      )}
      {change.isSuccess && change.variables.action === "acknowledge" && (
        <p className="notice" role="status">
          {uiText("Acknowledged. The pipeline was not changed.")}
        </p>
      )}
      {change.isSuccess &&
        change.variables.action === "apply" &&
        v?.plans
          .filter(
            (p) =>
              change.variables.path === "/plans/" + p.id &&
              p.state === "Applied" &&
              p.toVersion,
          )
          .map((p) => (
            <p key={p.id} className="notice" role="status">
              {uiText("Saved as version")} {p.toVersion}{" "}
              {uiText("and deployed")}
            </p>
          ))}
      {error && (
        <div role="alert" className="notice bad">
          {error.message}
        </div>
      )}
      {q.isLoading && <p role="status">{uiText("Loading findings…")}</p>}
      {v && (
        <>
          <section className="intel-summary panel">
            <p>{v.summary}</p>
            <p className="small muted">
              {uiText(
                "Built from recorded runs, logs, schema changes, freshness, profiles, models and quality checks.",
              )}
            </p>
          </section>
          <div className="tabs">
            <button onClick={() => {showAnalyses(false); closed(false)}}>
              {uiText("Needs a look") + " ("}
              {v.open.length})
            </button>
            <button onClick={() => {showAnalyses(false); closed(true)}}>
              {uiText("Closed (")}
              {v.closed.length})
            </button>
            <button aria-pressed={analyses} onClick={()=>showAnalyses(true)}>{uiText("Analyses")}</button>
          </div>
          {analyses && <section className="panel">
            <h2>{uiText("Recent investigations")}</h2>
            <div className="scroll"><PagedTable className="data">
              <thead><tr>{["Date","User","Reason","Pipelines","New","Reopened","Updated","Resolved"].map(h=><th key={h}>{uiText(h)}</th>)}</tr></thead>
              <tbody>{v.recent.map(r=><tr key={r.id}>
                <td>{new Date(r.at).toLocaleString()}</td><td>{r.by}</td><td>{r.triggers.join(" · ")}</td>
                <td>{r.pipelinesChecked}</td><td>{r.created}</td><td>{r.reopened}</td><td>{r.updated}</td><td>{r.resolved}</td>
              </tr>)}</tbody>
            </PagedTable></div>
          </section>}
          <div hidden={analyses} className="intel-cards">
            {(showClosed ? v.closed : v.open).map((f) => (
              <section key={f.id} className="panel intel-card">
                <div className="panel-head">
                  <h2 className="intel-title">{f.title}</h2>
                  <span className="chip">
                    {uiText(
                      f.certainty === "Possible"
                        ? "Possible anomaly"
                        : f.category === "Problem" &&
                            f.certainty === "Confirmed"
                          ? "Problem"
                          : f.category === "Improvement"
                            ? "Improvement"
                            : "Information",
                    )}{" "}
                    · {f.severity} · {f.status}
                  </span>
                </div>
                <p>{f.discovery}</p>
                <button
                  onClick={() => {
                    select(selected === f.id ? "" : f.id);
                    accept(false);
                    setReason("");
                  }}
                >
                  {uiText(selected === f.id ? "Hide details" : "Review evidence")}
                </button>
                {selected === f.id && (
                  <>
                    <h3>{uiText("Evidence")}</h3>
                    <p>
                      {f.certainty} · {f.confidence} · {f.reason}
                    </p>
                    <PagedTable className="data">
                      <tbody>
                        {f.evidence.map((e, i) => (
                          <tr key={i}>
                            <th scope="row" style={{ textTransform: "none" }}>
                              {e.label}
                            </th>
                            <td>
                              {e.link ? (
                                <a href={e.link}>{e.value}</a>
                              ) : (
                                e.value
                              )}
                            </td>
                            <td>{e.at && new Date(e.at).toLocaleString()}</td>
                          </tr>
                        ))}
                      </tbody>
                    </PagedTable>
                    <h3>{uiText("Business impact")}</h3>
                    {f.impact.map((i) => (
                      <p key={i}>{i}</p>
                    ))}
                    <h3>{uiText("Recommended solution")}</h3>
                    <p>{f.recommendation}</p>
                    <h3>{uiText("Expected outcome")}</h3>
                    <p>{f.expected}</p>
                    <h3>{uiText("Confidence")}</h3>
                    <p>
                      {f.confidence} · {f.reason}
                    </p>
                    {flow.error && <p role="alert">{flow.error.message}</p>}
                    {flow.data && (
                      <div className="intel-flow">
                        {[
                          flow.data.source,
                          ...flow.data.steps,
                          flow.data.destination,
                        ].map((label, i) => (
                          <span className="node" key={i}>
                            {label}
                          </span>
                        ))}
                      </div>
                    )}
                    <h3>{uiText("History")}</h3>
                    <ul>
                      {f.history.map((h, i) => (
                        <li key={i}>
                          {new Date(h.at).toLocaleString()} · {h.by} ·{" "}
                          {h.from && h.from + " → "}
                          {h.to} {h.note}
                        </li>
                      ))}
                    </ul>
                    <details className="intel-advanced">
                      <summary>{uiText("Advanced details")}</summary>
                      <p>
                        {f.kind} · {f.signature}
                      </p>
                      <code>{f.evidenceHash}</code>
                    </details>
                    {f.pipelineId && (
                      <a href={"/pipelines/" + f.pipelineId}>
                        {uiText("Open")} {f.pipelineName}
                      </a>
                    )}
                    {v.plans
                      .filter((p) => p.findingId === f.id)
                      .map((p) => (
                        <section key={p.id} className="panel intel-plan">
                          <div className="panel-head">
                            <h2>{p.pipelineName}</h2>
                            <span className="chip">
                              {p.state === "Draft"
                                ? uiText("Previewed")
                                : p.state}
                            </span>
                          </div>
                          <p>
                            {uiText("Built on a copy of version")}{" "}
                            {p.fromVersion}
                            {p.toVersion ? " → " + p.toVersion : ""}
                          </p>
                          {p.state === "Tested" && (
                            <p>
                              {uiText(
                                "Nothing was written to the destination.",
                              )}
                            </p>
                          )}
                          {p.changes.map((x) => (
                            <p key={x}>{x}</p>
                          ))}
                          <ol>
                            {p.steps.map((s, i) => (
                              <li key={i}>
                                {s.kind} · {s.state} {s.notes.join(" · ")}
                              </li>
                            ))}
                          </ol>
                          <PagedTable className="data">
                            <thead>
                              <tr>
                                <th>{uiText("Measure")}</th>
                                <th>{uiText("Before")}</th>
                                <th>{uiText("Estimated")}</th>
                                <th>{uiText("Actual")}</th>
                              </tr>
                            </thead>
                            <tbody>
                              {p.measures.map((m) => (
                                <tr key={m.label}>
                                  <th>{m.label}</th>
                                  <td>{m.before}</td>
                                  <td>{m.estimated}</td>
                                  <td>{m.actual}</td>
                                </tr>
                              ))}
                            </tbody>
                          </PagedTable>
                          {v.canChange && (
                            <div className="toolbar">
                              {["Draft", "Tested"].includes(p.state) && (
                                <button
                                  onClick={() => act("/plans/" + p.id, "test")}
                                  disabled={change.isPending}
                                >
                                  {uiText("Test on sample rows")}
                                </button>
                              )}
                              {p.state === "Tested" && (
                                <>
                                  {p.breaking && (
                                    <label>
                                      <input
                                        type="checkbox"
                                        checked={consent}
                                        onChange={(e) =>
                                          accept(e.target.checked)
                                        }
                                      />
                                      {uiText("Accept breaking changes")}
                                    </label>
                                  )}
                                  <button
                                    disabled={
                                      change.isPending ||
                                      (p.breaking && !consent)
                                    }
                                    onClick={() =>
                                      act("/plans/" + p.id, "apply")
                                    }
                                  >
                                    {uiText(
                                      v.reviewedDeploys
                                        ? "Submit for approval"
                                        : "Approve: save and deploy",
                                    )}
                                  </button>
                                </>
                              )}
                              {[
                                "Applied",
                                "Verified",
                                "VerificationFailed",
                              ].includes(p.state) && (
                                <button
                                  disabled={change.isPending}
                                  onClick={() =>
                                    act("/plans/" + p.id, "rollback")
                                  }
                                >
                                  {uiText("Roll back")}
                                </button>
                              )}
                              {["Draft", "Tested"].includes(p.state) && (
                                <button
                                  disabled={change.isPending}
                                  onClick={() =>
                                    act("/plans/" + p.id, "abandon")
                                  }
                                >
                                  {uiText("Abandon")}
                                </button>
                              )}
                            </div>
                          )}
                        </section>
                      ))}
                    {v.canAct && (
                      <div className="toolbar">
                        {showClosed ? (
                          <button
                            disabled={change.isPending}
                            onClick={() => act("/findings/" + f.id, "reopen")}
                          >
                            {uiText("Reopen")}
                          </button>
                        ) : (
                          <>
                            <button
                              disabled={change.isPending}
                              onClick={() =>
                                act("/findings/" + f.id, "acknowledge")
                              }
                            >
                              {uiText("Acknowledge")}
                            </button>
                            <label>
                              {uiText("Dismissal reason")}
                              <input
                                value={reason}
                                onChange={(e) => setReason(e.target.value)}
                              />
                            </label>
                            <button
                              disabled={change.isPending || !reason.trim()}
                              onClick={() =>
                                act("/findings/" + f.id, "dismiss")
                              }
                            >
                              {uiText("Dismiss")}
                            </button>
                          </>
                        )}
                        {f.actionable && v.canChange && (
                          <button
                            disabled={change.isPending}
                            onClick={() => act("/findings/" + f.id, "preview")}
                          >
                            {uiText("Preview improvement")}
                          </button>
                        )}
                      </div>
                    )}
                  </>
                )}
              </section>
            ))}
          </div>

        </>
      )}
    </>
  );
}
