import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { t } from "../i18n";
import {
  Heading,
  ErrorNotice,
  Loading,
  ops,
  Status,
  trHeaders,
  useScreen,
} from "./OperationUI";

type Opt = { name: string; value: number };
type Named = { id: string; name: string };
type Measure = { name: string; column?: string | null; function: number };
type Def = {
  id: string;
  projectId: string | null;
  name: string;
  description: string;
  sourceConnectionId: string;
  sourceObject: string;
  dateColumn: string;
  groupBy: string[];
  measures: Measure[];
  grains: number[];
  weekStart: number;
  timeZone: string;
  refreshMinutes: number;
  latePeriods: number;
  gulfCalendar: boolean;
  publishToBi: boolean;
  targetConnectionId: string;
  targetSchema: string;
  tablePrefix: string;
  enabled: boolean;
};
type Catalog = {
  defaults: Def;
  canEdit: boolean;
  sources: Named[];
  targets: (Named & { schema: string })[];
  projects: Named[];
  grains: Opt[];
  weeks: Opt[];
  functions: Opt[];
  zones: string[];
  items: Def[];
};
type Grain = {
  grain: number;
  table: string;
  openPeriod: string;
  readQuery?: string;
  nextFrom: string;
  nextTo: string;
  finalThroughLabel: string;
  pipelineId?: string;
  deployedVersion?: number;
  runStatus?: string;
  state: {
    lastRunId?: string;
    lastRows: number;
    lastSucceededAt?: string;
    lastNote?: string;
  };
};
type Details = {
  definition: Def;
  localNow: string;
  nextRefresh?: string;
  grains: Grain[];
};
type Draft = Pick<
  Def,
  "name" | "dateColumn" | "groupBy" | "measures" | "grains"
> & { explanation: string; problems: string[] };
const none = "00000000-0000-0000-0000-000000000000";
const nameOf = (opts: Opt[], v: number) =>
  opts.find((o) => o.value === v)?.name ?? String(v);
export function AggregatesScreen({ id }: { id?: string }) {
  const cat = useScreen<Catalog>("aggregates"),
    [creating, C] = useState(false);
  const detail = useQuery({
    queryKey: ["operations", "aggregates/" + id],
    queryFn: () => ops<Details>("aggregates/" + id),
    enabled: !!id,
    retry: false,
  });
  return (
    <>
      <Heading
        title="Rolling aggregates"
        subtitle="Refresh summary tables by period and preserve the history of closed periods."
      >
        {cat.data?.canEdit && (
          <button className="btn primary" onClick={() => C(true)}>
            + {t("New rolling aggregate")}
          </button>
        )}
      </Heading>
      <ErrorNotice error={cat.error ?? detail.error} />
      {cat.isPending || (id && detail.isPending) ? (
        <Loading />
      ) : (
        cat.data && (
          <>
            <section className="panel">
              <PagedTable className="data">
                <thead>
                  <tr>
                    {trHeaders([
                      "Name",
                      "Project",
                      "Source",
                      "Grains",
                      "Refresh",
                      "Status",
                    ])}
                  </tr>
                </thead>
                <tbody>
                  {cat.data.items.map((a) => (
                    <tr key={a.id}>
                      <td>
                        <a href={"/rolling-aggregates/" + a.id}>{a.name}</a>
                      </td>
                      <td>
                        {cat.data.projects.find((p) => p.id === a.projectId)
                          ?.name ?? t("Shared")}
                      </td>
                      <td>{a.sourceObject}</td>
                      <td>
                        {a.grains
                          .map((g) => nameOf(cat.data!.grains, g))
                          .join(", ")}
                      </td>
                      <td>{a.refreshMinutes} min</td>
                      <td>
                        <Status value={a.enabled ? "Active" : "Disabled"} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
              {!cat.data.items.length && (
                <p>{t("No rolling aggregates yet.")}</p>
              )}
            </section>
            {creating ? (
              <AggregateForm
                key="new"
                initial={cat.data.defaults}
                cat={cat.data}
                isNew
                cancel={() => C(false)}
              />
            ) : (
              detail.data && (
                <>
                  <AggregateForm
                    key={detail.data.definition.id}
                    initial={detail.data.definition}
                    cat={cat.data}
                    isNew={false}
                  />
                  <section className="panel">
                    <h2>{t("Status")}</h2>
                    <p>
                      {t("Local time")} ·{" "}
                      {new Date(detail.data.localNow).toLocaleString(
                        document.documentElement.lang,
                      )}{" "}
                      · {t("Next refresh")} ·{" "}
                      {detail.data.nextRefresh
                        ? new Date(detail.data.nextRefresh).toLocaleString(
                            document.documentElement.lang,
                          )
                        : t("Automatic refresh is off")}
                    </p>
                    <PagedTable className="grid">
                      <thead>
                        <tr>
                          {trHeaders([
                            "Grain",
                            "Table",
                            "Open period",
                            "Final through",
                            "Next range",
                            "Pipeline",
                            "Last run",
                            "Rows written",
                          ])}
                        </tr>
                      </thead>
                      <tbody>
                        {detail.data.grains.map((g) => (
                          <tr key={g.grain}>
                            <td>{nameOf(cat.data!.grains, g.grain)}</td>
                            <td>{g.table}</td>
                            <td>{g.openPeriod}</td>
                            <td>{g.finalThroughLabel}</td>
                            <td>
                              {g.nextFrom} – {g.nextTo}
                            </td>
                            <td>
                              {g.pipelineId && (
                                <a href={"/pipelines/" + g.pipelineId}>
                                  v{g.deployedVersion ?? 0}
                                </a>
                              )}
                            </td>
                            <td>
                              {g.state.lastRunId && (
                                <a href={"/runs/" + g.state.lastRunId}>
                                  {g.runStatus}
                                </a>
                              )}
                              <small>{g.state.lastNote}</small>
                            </td>
                            <td>{g.state.lastRows}</td>
                          </tr>
                        ))}
                      </tbody>
                    </PagedTable>
                  </section>
                  <section className="panel">
                    <h2>{t("For front-end developers")}</h2>
                    <p>
                      {t("One row per period")}
                      {detail.data.definition.groupBy.length
                        ? " · " + detail.data.definition.groupBy.join(", ")
                        : ""}
                      .
                    </p>
                    <p>
                      <code>
                        {[
                          "PeriodStart",
                          "PeriodEnd",
                          "Grain",
                          ...detail.data.definition.groupBy,
                          ...detail.data.definition.measures.map((m) => m.name),
                          "Status",
                          "RefreshedAt",
                        ].join(", ")}
                      </code>
                    </p>
                    <p className="small muted">
                      {t(
                        "Period end is exclusive. Open periods are still receiving data. Final periods are closed.",
                      )}{" "}
                      {t("Refresh time zone")} ·{" "}
                      {detail.data.definition.timeZone}
                    </p>
                    {detail.data.grains
                      .filter((g) => g.readQuery)
                      .map((g) => (
                        <div key={g.grain}>
                          <small>
                            {nameOf(cat.data!.grains, g.grain)} ·{" "}
                            {t("Last 30 periods, including the open period")}
                          </small>
                          <pre className="code small">{g.readQuery}</pre>
                        </div>
                      ))}
                  </section>
                </>
              )
            )}
          </>
        )
      )}
    </>
  );
}
function AggregateForm({
  initial,
  cat,
  isNew,
  cancel,
}: {
  initial: Def;
  cat: Catalog;
  isNew: boolean;
  cancel?: () => void;
}) {
  const [d, D] = useState<Def>(() => ({
      ...initial,
      id: isNew ? crypto.randomUUID() : initial.id,
    })),
    [prompt, P] = useState(""),
    [notice, N] = useState(""),
    client = useQueryClient();
  const field = <K extends keyof Def>(key: K, v: Def[K]) =>
    D((p) => ({ ...p, [key]: v }));
  const objects = useQuery({
    queryKey: ["operations", "aggregateObjects", d.sourceConnectionId],
    queryFn: () => ops<string[]>("aggregates/source/" + d.sourceConnectionId),
    enabled: d.sourceConnectionId !== none,
    retry: false,
  });
  const columns = useQuery({
    queryKey: [
      "operations",
      "aggregateColumns",
      d.sourceConnectionId,
      d.sourceObject,
    ],
    queryFn: () =>
      ops<{ name: string; type: string }[]>(
        "aggregates/columns/" +
          d.sourceConnectionId +
          "?sourceObject=" +
          encodeURIComponent(d.sourceObject),
      ),
    enabled: d.sourceConnectionId !== none && !!d.sourceObject,
    retry: false,
  });
  const action = useMutation({
    mutationFn: async (mode: string) => {
      if (mode === "save") {
        const saved = await ops<{ id: string }>("aggregates", "POST", d);
        if (isNew) {
          window.location.assign("/rolling-aggregates/" + saved.id);
          return;
        }
        N(t("Saved."));
      } else if (mode === "delete") {
        await ops("aggregates/" + d.id, "DELETE");
        window.location.assign("/rolling-aggregates");
        return;
      } else if (mode === "draft") {
        const v = await ops<Draft>("aggregates/draft", "POST", {
          connectionId: d.sourceConnectionId,
          sourceObject: d.sourceObject,
          request: prompt,
        });
        D((old) => ({
          ...old,
          name: v.name || old.name,
          tablePrefix: v.name
            ? "Agg_" + v.name.replace(/[^a-zA-Z0-9_]/g, "_").slice(0, 50)
            : old.tablePrefix,
          dateColumn: v.dateColumn || old.dateColumn,
          groupBy: v.groupBy,
          measures: v.measures,
          grains: v.grains,
        }));
        N([v.explanation, ...v.problems].join(" "));
        return;
      } else {
        const r = await ops<{ queued: number }>(
          "aggregates/" + d.id + "/refresh",
          "POST",
          { rebuild: mode === "rebuild" },
        );
        N(t("Queued") + ": " + r.queued);
      }
      await client.invalidateQueries({ queryKey: ["operations"] });
    },
  });
  const toggle = <T,>(old: T[], v: T, on: boolean) =>
    on ? [...new Set([...old, v])] : old.filter((x) => x !== v);
  const measure = (i: number, m: Measure) =>
    field(
      "measures",
      d.measures.map((old, j) => (j === i ? m : old)),
    );
  const option = (v: Opt) => (
    <option key={v.value} value={v.value}>
      {t(v.name)}
    </option>
  );
  const txt = (
    k: "name" | "description" | "tablePrefix" | "targetSchema",
    label: string,
  ) => (
    <label>
      {t(label)}
      <input value={d[k]} onChange={(e) => field(k, e.target.value)} />
    </label>
  );
  const choices = (cols = columns.data ?? []) =>
    cols.map((c) => (
      <option key={c.name} value={c.name}>
        {c.name} · {c.type}
      </option>
    ));
  return (
    <section className="panel">
      <h2>{t(isNew ? "New rolling aggregate" : "Aggregate definition")}</h2>
      <ErrorNotice error={objects.error ?? columns.error ?? action.error} />
      {notice && (
        <p role="status" className="notice">
          {notice}
        </p>
      )}
      <form
        onSubmit={(e) => {
          e.preventDefault();
          action.mutate("save");
        }}
      >
        <fieldset disabled={!cat.canEdit || action.isPending}>
          <div className="form-grid">
            {txt("name", "Name")}
            {txt("description", "Description")}
            <label>
              {t("Project")}
              <select
                value={d.projectId ?? ""}
                onChange={(e) => field("projectId", e.target.value || null)}
              >
                <option value="">{t("Shared")}</option>
                {cat.projects.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t("Source connection")}
              <select
                value={d.sourceConnectionId}
                onChange={(e) =>
                  D((p) => ({
                    ...p,
                    sourceConnectionId: e.target.value,
                    sourceObject: "",
                    dateColumn: "",
                    groupBy: [],
                    measures: [...cat.defaults.measures],
                  }))
                }
              >
                <option value={none}>{t("Choose")}</option>
                {cat.sources.map((s) => (
                  <option value={s.id} key={s.id}>
                    {s.name}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t("Source object")}
              <select
                value={d.sourceObject}
                onChange={(e) =>
                  D((p) => ({
                    ...p,
                    sourceObject: e.target.value,
                    dateColumn: "",
                    groupBy: [],
                    measures: [...cat.defaults.measures],
                  }))
                }
              >
                <option value="">{t("Choose")}</option>
                {(objects.data ?? (d.sourceObject ? [d.sourceObject] : [])).map(
                  (o) => (
                    <option key={o}>{o}</option>
                  ),
                )}
              </select>
            </label>
            <label>
              {t("Date column")}
              <select
                value={d.dateColumn}
                onChange={(e) => field("dateColumn", e.target.value)}
              >
                <option value="">{t("Choose")}</option>
                {choices()}
              </select>
            </label>
          </div>
          {cat.canEdit && columns.data?.length ? (
            <div className="inline-form">
              <label>
                {t("Describe your summary")}
                <input
                  maxLength={1000}
                  value={prompt}
                  onChange={(e) => P(e.target.value)}
                />
              </label>
              <button
                type="button"
                className="btn"
                disabled={!prompt.trim()}
                onClick={() => action.mutate("draft")}
              >
                {t("Fill with AI")}
              </button>
            </div>
          ) : null}
          <h3>{t("Group by")}</h3>
          {columns.data?.map((c) => (
            <label key={c.name} className="check">
              <input
                type="checkbox"
                checked={d.groupBy.includes(c.name)}
                onChange={(e) =>
                  field("groupBy", toggle(d.groupBy, c.name, e.target.checked))
                }
              />
              {c.name}
            </label>
          ))}
          <h3>{t("Measures")}</h3>
          {d.measures.map((m, i) => (
            <div className="inline-form" key={i}>
              <label>
                {t("Function")}
                <select
                  value={m.function}
                  onChange={(e) =>
                    measure(i, { ...m, function: Number(e.target.value) })
                  }
                >
                  {cat.functions.map(option)}
                </select>
              </label>
              <label>
                {t("Column")}
                <select
                  value={m.column ?? ""}
                  onChange={(e) =>
                    measure(i, { ...m, column: e.target.value || null })
                  }
                >
                  <option value="">{t("Rows")}</option>
                  {choices()}
                </select>
              </label>
              <label>
                {t("Output name")}
                <input
                  value={m.name}
                  onChange={(e) => measure(i, { ...m, name: e.target.value })}
                />
              </label>
              <button
                type="button"
                className="btn small"
                onClick={() =>
                  field(
                    "measures",
                    d.measures.filter((_, j) => i !== j),
                  )
                }
              >
                {t("Remove")}
              </button>
            </div>
          ))}
          <button
            type="button"
            className="btn small"
            onClick={() =>
              field("measures", [
                ...d.measures,
                {
                  name: "",
                  function: cat.functions.find((f) => f.name === "Sum")!.value,
                },
              ])
            }
          >
            + {t("Measure")}
          </button>
          <h3>{t("Grains")}</h3>
          {cat.grains.map((g) => (
            <label className="check" key={g.value}>
              <input
                type="checkbox"
                checked={d.grains.includes(g.value)}
                onChange={(e) =>
                  field("grains", toggle(d.grains, g.value, e.target.checked))
                }
              />
              {t(g.name)}
            </label>
          ))}
          <div className="form-grid">
            <label>
              {t("Weeks start on")}
              <select
                value={d.weekStart}
                onChange={(e) => field("weekStart", Number(e.target.value))}
              >
                {cat.weeks.map(option)}
              </select>
            </label>
            <label>
              {t("Time zone")}
              <input
                list="aggregate-zones"
                value={d.timeZone}
                onChange={(e) => field("timeZone", e.target.value)}
              />
              <datalist id="aggregate-zones">
                {cat.zones.map((z) => (
                  <option key={z}>{z}</option>
                ))}
              </datalist>
            </label>
            <label>
              {t("Refresh minutes")}
              <input
                type="number"
                min={5}
                max={1440}
                value={d.refreshMinutes}
                onChange={(e) =>
                  field("refreshMinutes", Number(e.target.value))
                }
              />
            </label>
            <label>
              {t("Late periods")}
              <input
                type="number"
                min={0}
                max={31}
                value={d.latePeriods}
                onChange={(e) => field("latePeriods", Number(e.target.value))}
              />
            </label>
            <label>
              {t("Destination")}
              <select
                value={d.targetConnectionId}
                onChange={(e) =>
                  D((p) => ({
                    ...p,
                    targetConnectionId: e.target.value,
                    targetSchema:
                      cat.targets.find((s) => s.id === e.target.value)
                        ?.schema ?? "",
                  }))
                }
              >
                <option value={none}>{t("Choose")}</option>
                {cat.targets.map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.name}
                  </option>
                ))}
              </select>
            </label>
            {txt("targetSchema", "Schema")}
            {txt("tablePrefix", "Table prefix")}
          </div>
          {(
            [
              ["enabled", "Refresh automatically"],
              ["gulfCalendar", "Gulf calendar"],
              ["publishToBi", "Publish to BI catalog"],
            ] as const
          ).map(([k, l]) => (
            <label key={k} className="check">
              <input
                type="checkbox"
                checked={d[k]}
                onChange={(e) => field(k, e.target.checked)}
              />
              {t(l)}
            </label>
          ))}
          {cat.canEdit && (
            <div className="actions">
              <button className="btn primary">
                {t(isNew ? "Create" : "Save")}
              </button>
              {isNew ? (
                <button type="button" className="btn" onClick={cancel}>
                  {t("Cancel")}
                </button>
              ) : (
                <>
                  <button
                    type="button"
                    className="btn"
                    onClick={() => action.mutate("refresh")}
                  >
                    {t("Refresh now")}
                  </button>
                  <button
                    type="button"
                    className="btn"
                    onClick={() =>
                      window.confirm(t("Rebuild all periods?")) &&
                      action.mutate("rebuild")
                    }
                  >
                    {t("Rebuild all periods")}
                  </button>
                  <button
                    type="button"
                    className="btn danger"
                    onClick={() =>
                      window.confirm(
                        t("Delete this aggregate and disable its pipelines?"),
                      ) && action.mutate("delete")
                    }
                  >
                    {t("Delete")}
                  </button>
                </>
              )}
            </div>
          )}
        </fieldset>
      </form>
    </section>
  );
}
