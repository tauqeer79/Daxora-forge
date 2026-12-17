import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { Title, QueryState, useAction } from "./CatalogShared";

type StepRow = {
  pipelineId: string;
  pipeline: string;
  branch: string | null;
  index: number;
  id: string;
  name: string;
  kind: string;
  enabled: boolean;
  description: string;
};
export function StepsCatalog({ aggregates }: { aggregates: boolean }) {
  const q = useQuery({
    queryKey: ["step-catalog"],
    queryFn: () => api<StepRow[]>("/designer/catalog/steps"),
  });
  const [search, filter] = useState(""),
    [kind, select] = useState(""),
    [branches, showBranches] = useState(false);
  const rows = (q.data ?? []).filter(
      (r) =>
        aggregates === ["Aggregate", "Pivot"].includes(r.kind) &&
        (branches || !r.branch),
    ),
    options = [...new Set(rows.map((r) => r.kind))].sort();
  const found = rows.filter(
    (r) =>
      (!kind || r.kind === kind) &&
      [r.name, r.pipeline, r.description, r.branch].some((s) =>
        s?.toLowerCase().includes(search.toLowerCase()),
      ),
  );
  return (
    <>
      <Title
        name={aggregates ? "Aggregations" : "Transformations"}
        text={
          aggregates
            ? "Group, sum, count and pivot steps across your pipelines."
            : "Every transformation step across your pipelines."
        }
      >
        <a className="btn primary" href="/pipelines/new">
          {t(aggregates ? "New aggregate pipeline" : "New pipeline")}
        </a>
      </Title>
      <QueryState loading={q.isLoading} error={q.error} />
      <section className="panel">
        <div className="toolbar">
          <input
            aria-label={t("Search steps")}
            placeholder={t("Search steps")}
            type="search"
            value={search}
            onChange={(e) => filter(e.target.value)}
          />
          <select
            aria-label={t("Step type")}
            value={kind}
            onChange={(e) => select(e.target.value)}
          >
            <option value="">{t("All types")}</option>
            {options.map((k) => (
              <option key={k}>{k}</option>
            ))}
          </select>
          <label>
            <input
              type="checkbox"
              checked={branches}
              onChange={(e) => showBranches(e.target.checked)}
            />
            {t("Include branch steps")}
          </label>
          <span>
            {found.length} {t("steps")} ·{" "}
            {new Set(found.map((r) => r.pipelineId)).size} {t("pipelines")}
          </span>
        </div>
        {!found.length && q.isSuccess ? (
          <p>{t("No matching steps.")}</p>
        ) : (
          <div className="designer-table">
            <PagedTable className="data">
              <thead>
                <tr>
                  {[
                    "Pipeline",
                    "Step",
                    "Name",
                    "Type",
                    "Configuration",
                    "State",
                  ].map((n) => (
                    <th key={n}>{t(n)}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {found.map((r) => (
                  <tr key={r.pipelineId + r.id}>
                    <td>
                      <a href={"/pipelines/" + r.pipelineId + "?step=" + r.id}>
                        {r.pipeline}
                      </a>
                      {r.branch && (
                        <div className="small muted">{r.branch}</div>
                      )}
                    </td>
                    <td>{r.index}</td>
                    <td>{r.name || r.kind}</td>
                    <td>{r.kind}</td>
                    <td className="mono small">{r.description}</td>
                    <td>{t(r.enabled ? "On" : "Off")}</td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
          </div>
        )}
      </section>
    </>
  );
}
type Relation = {
  modelId: string;
  model: string;
  revision: string;
  id: string;
  join: string;
  status: string;
  origin: string;
  evidence: string | null;
  sufficient: boolean;
  overrideReason: string | null;
  canEdit: boolean;
};
export function Relationships() {
  const q = useQuery({
      queryKey: ["relationship-catalog"],
      queryFn: () =>
        api<{ items: Relation[]; origins: string[]; statuses: string[] }>(
          "/designer/catalog/relationships?includeOptions=true",
        ),
    }),
    a = useAction();
  const [status, state] = useState(""),
    [origin, source] = useState(""),
    [overrides, only] = useState(false);
  const rows = q.data?.items ?? [],
    visible = rows.filter(
      (r) =>
        (!status || r.status === status) &&
        (!origin || r.origin === origin) &&
        (!overrides || r.overrideReason),
    );
  function decide(row: Relation, accept: boolean) {
    void a.run(async () => {
      const d = await api<{ accepted: boolean; message: string }>(
        "/designer/models/" + row.modelId + "/relationships/" + row.id,
        "POST",
        { revision: row.revision, accept },
      );
      if (accept && !d.accepted) throw Error(d.message);
      await q.refetch();
      a.notify(d.message);
    });
  }
  return (
    <>
      <Title
        name="Relationships"
        text="Review relationship evidence and decisions across your models."
      >
        <a className="btn" href="/models">
          {t("Models")}
        </a>
        <a className="btn primary" href="/models/new">
          {t("Find relationships in a new model")}
        </a>
      </Title>
      <QueryState loading={q.isLoading} error={q.error ?? a.error} />
      {a.message && <p role="status">{a.message}</p>}
      <section className="panel">
        <div className="toolbar">
          <select
            aria-label={t("Status")}
            value={status}
            onChange={(e) => state(e.target.value)}
          >
            <option value="">{t("All statuses")}</option>
            {(q.data?.statuses ?? []).map((k) => (
              <option key={k}>{k}</option>
            ))}
          </select>
          <select
            aria-label={t("Origin")}
            value={origin}
            onChange={(e) => source(e.target.value)}
          >
            <option value="">{t("All origins")}</option>
            {(q.data?.origins ?? []).map((k) => (
              <option key={k}>{k}</option>
            ))}
          </select>
          <label className="check">
            <input
              type="checkbox"
              checked={overrides}
              onChange={(e) => only(e.target.checked)}
            />
            {t("Accepted by override only")}
          </label>
          <span className="muted small push">
            {visible.length} {t("relationships")}
          </span>
        </div>
        {visible.length === 0 && q.isSuccess ? (
          <p>
            {t("No matching relationships.")}{" "}
            <a href="/models/new">{t("New model")}</a> ·{" "}
            <a href="/quick-load">{t("Quick load")}</a>
          </p>
        ) : (
          <div className="designer-table">
            <PagedTable className="data">
              <thead>
                <tr>
                  {[
                    "Model",
                    "Join",
                    "Origin",
                    "Evidence",
                    "Status",
                    "Actions",
                  ].map((s) => (
                    <th key={s}>{t(s)}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {visible.map((r) => (
                  <tr key={r.modelId + r.id}>
                    <td>
                      <a href={"/models/" + r.modelId}>{r.model}</a>
                    </td>
                    <td>{r.join}</td>
                    <td>{r.origin}</td>
                    <td>
                      {r.evidence ?? t("No measured evidence")}
                      {r.overrideReason && <p>{r.overrideReason}</p>}
                    </td>
                    <td>{r.status}</td>
                    <td>
                      {r.canEdit && r.status !== "Accepted" && (
                        <button
                          disabled={a.busy}
                          onClick={() => decide(r, true)}
                        >
                          {t("Accept")}
                        </button>
                      )}
                      {r.canEdit && r.status !== "Rejected" && (
                        <button
                          disabled={a.busy}
                          onClick={() => decide(r, false)}
                        >
                          {t("Reject")}
                        </button>
                      )}{" "}
                      <a
                        href={"/models/" + r.modelId + "?relationship=" + r.id}
                      >
                        {t("Open model")}
                      </a>
                    </td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
          </div>
        )}
      </section>
    </>
  );
}
