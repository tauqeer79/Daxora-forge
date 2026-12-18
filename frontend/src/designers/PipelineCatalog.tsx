import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, useConnections } from "../api";
import { t } from "../i18n";
import {
  SourcePicker,
  Title,
  QueryState,
  useAction,
  type Picked,
} from "./CatalogShared";
import { Editor } from "./PipelineDesigner";
import type { Document } from "./pipelineGraph";

type PipelineRow = {
  id: string;
  name: string;
  projectId: string | null;
  projectName: string | null;
  projectColor: string | null;
  scenario: string | null;
  sourceName: string;
  targetName: string;
  source: string;
  target: string;
  currentVersion: number;
  deployedVersion: number | null;
  isDisabled: boolean;
  canEdit: boolean;
  canRun: boolean;
  status: string | null;
  runId: string | null;
  ownerName: string;
  writeMode: string;
  lastQueuedAt: string | null;
  lastRowsWritten: number | null;
  inputs: {
    name: string;
    label: string;
    required: boolean;
    default: string | null;
    choices: string[];
    type: string;
    help: string | null;
  }[];
};
export function Pipelines() {
  const q = useQuery({
      queryKey: ["pipeline-catalog"],
      queryFn: () =>
        api<{ canManage: boolean; items: PipelineRow[] }>(
          "/designer/catalog/pipelines",
        ),
    }),
    a = useAction();
  const [search, find] = useState(""),
    [status, filter] = useState(""),
    [opened, open] = useState<Record<string, boolean>>({}),
    [remove, confirm] = useState(""),
    [request, runForm] = useState<PipelineRow>(),
    [values, params] = useState<Record<string, string>>({});
  const items = q.data?.items ?? [];
  const visible = items.filter(
    (r) =>
      (!status ||
        (status === "failed"
          ? r.status === "Failed"
          : r.isDisabled === (status === "disabled"))) &&
      [r.name, r.sourceName, r.source, r.targetName, r.target].some((s) =>
        s?.toLowerCase().includes(search.toLowerCase()),
      ),
  );
  const groups = new Map<
    string,
    { name: string; color: string; rows: PipelineRow[] }
  >();
  visible.forEach((r) => {
    const key = r.projectName && r.projectId ? r.projectId : "shared",
      g = groups.get(key) ?? {
        name: r.projectName ?? t("Shared (no project)"),
        color: r.projectColor ?? "var(--ink-3)",
        rows: [],
      };
    g.rows.push(r);
    groups.set(key, g);
  });
  const ordered = [...groups].sort(([a, x], [b, y]) =>
    a === "shared" ? 1 : b === "shared" ? -1 : x.name.localeCompare(y.name),
  );
  function run(r: PipelineRow, input: Record<string, string>) {
    void a.run(async () => {
      const result = await api<{ id: string; warning: string }>(
        "/designer/pipelines/" + r.id + "/execute",
        "POST",
        input,
      );
      location.assign(
        "/runs/" + result.id + (result.warning ? "?noagent=1" : ""),
      );
    });
  }
  function toggle(r: PipelineRow) {
    void a.run(async () => {
      await api("/designer/pipelines/" + r.id + "/disabled", "POST", {
        disabled: !r.isDisabled,
      });
      await q.refetch();
      a.notify(r.name + " · " + t(r.isDisabled ? "Enabled" : "Disabled"));
    });
  }
  return (
    <>
      <Title
        name="Pipelines"
        text="Load and transform data from a source into a destination."
      >
        {q.data?.canManage && (
          <a href="/pipelines/new" className="btn primary">
            {t("New pipeline")}
          </a>
        )}
      </Title>
      <QueryState loading={q.isLoading} error={q.error ?? a.error} />
      {a.message && <p role="status">{a.message}</p>}
      <section className="panel">
        <div className="toolbar">
          <input
            type="search"
            aria-label={t("Search pipelines")}
            placeholder={t("Search pipelines")}
            value={search}
            onChange={(e) => find(e.target.value)}
          />
          <select
            aria-label={t("Status")}
            value={status}
            onChange={(e) => filter(e.target.value)}
          >
            <option value="">{t("All statuses")}</option>
            <option value="active">{t("Enabled")}</option>
            <option value="disabled">{t("Disabled")}</option>
            <option value="failed">{t("Last run failed")}</option>
          </select>
          <span className="muted small push">
            {visible.length} / {items.length}
          </span>
        </div>
        <div className="toolbar pl-groupbar">
          <span>{t("Grouped by project, then by scenario.")}</span>
          {[true, false].map((on) => (
            <button
              className="btn small"
              key={String(on)}
              onClick={() =>
                open(Object.fromEntries(ordered.map(([id]) => [id, on])))
              }
            >
              {t(on ? "Expand all" : "Collapse all")}
            </button>
          ))}
        </div>
        {q.isSuccess && !items.length && (
          <div>
            <h3>{t("No pipelines yet")}</h3>
            {q.data?.canManage && (
              <a href="/pipelines/new">{t("Build a pipeline with AI")}</a>
            )}
          </div>
        )}
        {q.isSuccess && items.length > 0 && !visible.length && (
          <p>{t("No matching pipelines.")}</p>
        )}
        {ordered.map(([key, g]) => {
          const expanded =
            !!(search || status) || (opened[key] ?? items.length <= 25);
          return (
            <div className="pl-group" key={key}>
              <button
                className="pl-ghead"
                aria-expanded={expanded}
                onClick={() => open({ ...opened, [key]: !expanded })}
              >
                <span>{expanded ? "▾" : "▸"}</span>
                <i className="pl-dot" style={{ background: g.color }} />
                <b>{g.name}</b> · {g.rows.length} {t("pipelines")}
                {g.rows.some((r) => r.status === "Failed") && (
                  <span className="pill bad">
                    {g.rows.filter((r) => r.status === "Failed").length}{" "}
                    {t("failed")}
                  </span>
                )}
              </button>
              {expanded &&
                [...new Set(g.rows.map((r) => r.scenario))]
                  .sort((a, b) => (a ?? "\uffff").localeCompare(b ?? "\uffff"))
                  .map((s) => (
                    <div key={s ?? ""}>
                      <div className="pl-sub">
                        {s ? t("Scenario") + " · " + s : t("Not in a scenario")}
                      </div>
                      <div className="designer-table">
                        <PagedTable className="data">
                          <thead>
                            <tr>
                              {[
                                "Pipeline",
                                "Source",
                                "Destination",
                                "Version",
                                "Last run",
                                "Actions",
                              ].map((s) => (
                                <th key={s}>{t(s)}</th>
                              ))}
                            </tr>
                          </thead>
                          <tbody>
                            {g.rows
                              .filter((v) => v.scenario === s)
                              .sort((a, b) => a.name.localeCompare(b.name))
                              .map((r) => (
                                <tr
                                  key={r.id}
                                  className={
                                    r.isDisabled ? "row-disabled" : undefined
                                  }
                                >
                                  <td>
                                    <a href={"/pipelines/" + r.id}>{r.name}</a>
                                    {r.isDisabled && (
                                      <small> · {t("Disabled")}</small>
                                    )}
                                    <div className="muted small">
                                      {t("Owner")} {r.ownerName}
                                    </div>
                                  </td>
                                  <td>
                                    {r.sourceName}
                                    <div className="small muted">
                                      {r.source}
                                    </div>
                                  </td>
                                  <td>
                                    {r.targetName}
                                    <div className="small muted">
                                      {r.target} · {t(r.writeMode)}
                                    </div>
                                  </td>
                                  <td>
                                    {t("v")}
                                    {r.currentVersion}
                                    {r.deployedVersion != null && (
                                      <div className="small muted">
                                        {t("Deployed")} {t("v")}
                                        {r.deployedVersion}
                                      </div>
                                    )}
                                  </td>
                                  <td>
                                    {r.runId ? (
                                      <>
                                        <a href={"/runs/" + r.runId}>
                                          {t(r.status ?? "")}
                                        </a>
                                        <div className="muted small">
                                          {r.lastQueuedAt &&
                                            new Date(
                                              r.lastQueuedAt,
                                            ).toLocaleString()}{" "}
                                          ·{" "}
                                          {r.lastRowsWritten?.toLocaleString()}{" "}
                                          {t("rows")}
                                        </div>
                                      </>
                                    ) : (
                                      t("never")
                                    )}
                                  </td>
                                  <td>
                                    {r.canRun && !r.isDisabled && (
                                      <button
                                        className="btn small"
                                        disabled={a.busy}
                                        onClick={() => {
                                          if (r.inputs.length) {
                                            params(
                                              Object.fromEntries(
                                                r.inputs.map((v) => [
                                                  v.name,
                                                  v.default ?? "",
                                                ]),
                                              ),
                                            );
                                            runForm(r);
                                          } else run(r, {});
                                        }}
                                      >
                                        {t("Run now")}
                                      </button>
                                    )}
                                    <a
                                      className="btn small"
                                      href={"/pipelines/" + r.id}
                                    >
                                      {t(r.canEdit ? "Edit" : "View")}
                                    </a>
                                    {r.canEdit && (
                                      <>
                                        <button
                                          className="btn small"
                                          disabled={a.busy}
                                          onClick={() => toggle(r)}
                                        >
                                          {t(
                                            r.isDisabled ? "Enable" : "Disable",
                                          )}
                                        </button>
                                        {remove === r.id ? (
                                          <>
                                            <button
                                              disabled={a.busy}
                                              onClick={() =>
                                                a.run(async () => {
                                                  await api(
                                                    "/designer/pipelines/" +
                                                      r.id,
                                                    "DELETE",
                                                  );
                                                  confirm("");
                                                  await q.refetch();
                                                  a.notify(
                                                    t(
                                                      "Pipeline deleted. Run history is retained.",
                                                    ),
                                                  );
                                                })
                                              }
                                            >
                                              {t("Confirm delete")}
                                            </button>
                                            <button onClick={() => confirm("")}>
                                              {t("Keep")}
                                            </button>
                                          </>
                                        ) : (
                                          <button
                                            className="btn small"
                                            onClick={() => confirm(r.id)}
                                          >
                                            {t("Delete")}
                                          </button>
                                        )}
                                      </>
                                    )}
                                  </td>
                                </tr>
                              ))}
                          </tbody>
                        </PagedTable>
                      </div>
                    </div>
                  ))}
            </div>
          );
        })}
      </section>
      {request && (
        <section className="panel">
          <h2>
            {t("Run inputs")} · {request.name}
          </h2>
          <form
            onSubmit={(e) => {
              e.preventDefault();
              run(request, values);
            }}
          >
            {request.inputs.map((v) => (
              <label key={v.name}>
                {v.label || v.name}
                {v.choices?.length ? (
                  <select
                    required={v.required}
                    value={values[v.name] ?? ""}
                    onChange={(e) =>
                      params({ ...values, [v.name]: e.target.value })
                    }
                  >
                    <option value="" />
                    {v.choices.map((c) => (
                      <option key={c}>{c}</option>
                    ))}
                  </select>
                ) : (
                  <input
                    required={v.required}
                    type={v.type === "Number" ? "number" : v.type === "Date" ? "date" : "text"}
                    step={v.type === "Number" ? "any" : undefined}
                    title={v.help ?? undefined}
                    value={values[v.name] ?? ""}
                    onChange={(e) =>
                      params({ ...values, [v.name]: e.target.value })
                    }
                  />
                )}
              </label>
            ))}
            <button disabled={a.busy}>{t("Queue run")}</button>
            <button type="button" onClick={() => runForm(undefined)}>
              {t("Cancel")}
            </button>
          </form>
        </section>
      )}
    </>
  );
}
export function NewPipeline() {
  const args = new URLSearchParams(location.search),
    connections = useConnections(),
    a = useAction();
  const [source, src] = useState(args.get("c") ?? ""),
    [picked, choose] = useState<Picked[]>(() =>
      args.get("o") && args.get("c")
        ? [
            {
              connectionId: args.get("c")!,
              connectionName: "",
              path: args.get("o")!,
            },
          ]
        : [],
    );
  const [target, dest] = useState(""),
    [name, title] = useState(""),
    [schema, sch] = useState(""),
    [table, tbl] = useState(""),
    [goal, describe] = useState(args.get("goal") ?? "");
  const [document, prepare] = useState<Document>(),
    [original, reset] = useState<Document>(),
    [note, explain] = useState("");
  const fileDestination = connections.data?.find(c => c.id === target)?.connectorKey === "csvexport";
  async function draft(useAI: boolean) {
    await a.run(async () => {
      const path = picked[0]?.path;
      if (!path || !target || !name.trim() || !table.trim())
        throw Error(t("Select source, destination, pipeline name and table."));
      const initial = await api<Document>(
        "/designer/pipelines/prepare",
        "POST",
        {
          name,
          connection: source,
          objectPath: path,
          destination: target,
          schema,
          table,
        },
      );
      if (useAI) {
        const res = await api<{
          document: Document;
          explanation: string;
          applied: string[];
          dropped: string[];
        }>("/designer/pipelines/draft", "POST", {
          design: initial.design,
          goal,
        });
        reset(initial);
        explain(
          [res.explanation, ...res.applied, ...res.dropped]
            .filter(Boolean)
            .join(" "),
        );
        prepare(res.document);
      } else {
        prepare(initial);
        reset(undefined);
        explain("");
      }
    });
  }
  if (document)
    return (
      <>
        {note && (
          <section className="panel">
            <h2>{t("AI draft")}</h2>
            <p>{note}</p>
            {original && (
              <button
                onClick={() => {
                  prepare(original);
                  explain("");
                  reset(undefined);
                }}
              >
                {t("Undo AI draft")}
              </button>
            )}
          </section>
        )}
        <Editor
          key={document.design.id + (original ? "-ai" : "")}
          doc={document}
          path="/designer/pipelines/draft"
          creating
        />
        <button onClick={() => prepare(undefined)}>
          {t("Back to source selection")}
        </button>
      </>
    );
  return (
    <>
      <Title
        name="New pipeline"
        text="Choose a source, map its columns, and review the destination before saving."
      />
      <details className="panel">
        <summary>{t("Save and run")}</summary>
        <p>{t("Map source columns and validate the design before saving. Check the deployed version before running. If deployment needs approval, request it first.")}</p>
      </details>
      <QueryState error={a.error ?? connections.error} />
      <section className="panel">
        <h2>{t("Source")}</h2>
        <SourcePicker
          source={source}
          setSource={(s) => {
            src(s);
            choose([]);
          }}
          selected={picked}
          choose={choose}
          single
        />
      </section>
      <section className="panel">
        <h2>{t("Destination")}</h2>
        <div className="designer-fields">
          <label>
            {t("Pipeline name")}
            <input
              required
              value={name}
              onChange={(e) => title(e.target.value)}
            />
          </label>
          <label>
            {t("Destination connection")}
            <select
              required
              value={target}
              onChange={(e) => dest(e.target.value)}
            >
              <option value="">{t("Select a destination")}</option>
              {connections.data
                ?.filter((c) => c.canWrite)
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
            </select>
          </label>
          {!fileDestination && <label>
            {t("Destination schema")}
            <input required value={schema} onChange={(e) => sch(e.target.value)} />
          </label>}
          <label>
            {t(fileDestination ? "File name (without .csv)" : "Destination table")}
            <input
              required
              value={table}
              onChange={(e) => tbl(e.target.value)}
            />
          </label>
        </div>
        <div className="toolbar">
          <button
            className="btn primary"
            disabled={a.busy || !picked.length || !target || !name || !table}
            onClick={() => void draft(false)}
          >
            {t("Map source columns")}
          </button>
        </div>
        <details open={!!args.get("goal")}>
          <summary>{t("Draft with AI")}</summary>
        <label>
          {t("Transformation goal")}
          <textarea value={goal} onChange={(e) => describe(e.target.value)} />
        </label>
          <button
            aria-label={t("Draft with AI")}
            disabled={
              a.busy || !goal || !picked.length || !target || !name || !table
            }
            onClick={() => void draft(true)}
          >
            {t("Draft with AI")}
          </button>
        </details>
      </section>
    </>
  );
}
