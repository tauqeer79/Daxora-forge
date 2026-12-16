import { useEffect, useRef, useState } from "react";
import { useQuery, useMutation } from "@tanstack/react-query";
import { api, useConnections } from "../api";
import { t } from "../i18n";
import { ChartView } from "./ChartView";
import {
  base,
  zeroGuid,
  type Chart,
  type Catalog,
  type Column,
  type Measure,
  type Filter,
} from "./types";

const title = (s: string) => t(s);
export function Charts() {
  const q = useQuery({
    queryKey: ["analytics-charts"],
    queryFn: () => api<{ items: Chart[]; canEdit: boolean }>(base),
  });
  const search = new URLSearchParams(location.search);
  const edit = search.has("conn") ? "/charts/edit?" + search : "/charts/edit";
  useEffect(() => {
    if (q.data?.canEdit && search.has("conn")) location.replace(edit);
  }, [q.data?.canEdit, edit]);
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{t("Charts")}</h1>
          <p className="muted">
            {t(
              "Charts over any table, file or API: bar, line, area, pie, heatmap, KPI and more, drawn with ECharts. Pin them to dashboards.",
            )}
          </p>
        </div>
        <div className="page-actions">
          <a className="btn" href="/dashboards">
            {t("Dashboards")}
          </a>
          {q.data?.canEdit && (
            <a className="btn primary" href={edit}>
              + {t("New chart")}
            </a>
          )}
        </div>
      </div>
      {q.error && <p role="alert">{q.error.message}</p>}
      {q.isLoading && <p role="status">{t("Loading…")}</p>}
      {q.data?.items.length === 0 && (
        <div className="empty-state">
          <h3>{t("No charts yet")}</h3>
          <p className="muted">
            {t(
              "Pick a table, choose what to count or sum and how to group it, and save. Charts update from the data each time they open.",
            )}
          </p>
          {q.data.canEdit && (
            <a className="btn primary" href={edit}>
              + {t("New chart")}
            </a>
          )}
        </div>
      )}
      <div className="chart-cards">
        {q.data?.items.map((c) => (
          <a key={c.id} className="chart-card" href={"/charts/edit?id=" + c.id}>
            <div className="cc-head">
              <b>{c.name}</b>
            </div>
            <div className="small muted">{c.objectPath}</div>
            <ChartView chart={c} height={170} tools={false} />
          </a>
        ))}
      </div>
    </>
  );
}

export function ChartEditor() {
  const id = new URLSearchParams(location.search).get("id");
  const opts = useQuery({
    queryKey: ["chart-options"],
    queryFn: () => api<Catalog>(base + "/options"),
  });
  const current = useQuery({
    queryKey: ["chart", id],
    queryFn: () => api<{ chart: Chart; canEdit: boolean }>(base + "/" + id),
    enabled: !!id,
  });
  const perms = useQuery({
    queryKey: ["chart-permission"],
    queryFn: () => api<{ items: Chart[]; canEdit: boolean }>(base),
    enabled: !id,
  });
  const err = opts.error ?? current.error ?? perms.error;
  if (err) return <p role="alert">{err.message}</p>;
  if (!opts.data || (id && !current.data) || (!id && !perms.data))
    return <p role="status">{t("Loading…")}</p>;
  const chosen = id
    ? current.data!.chart
    : {
        ...opts.data.template,
        id: crypto.randomUUID(),
        connectionId:
          new URLSearchParams(location.search).get("conn") || zeroGuid,
        objectPath: new URLSearchParams(location.search).get("path") || "",
      };
  return (
    <Editor
      key={id ?? "create"}
      original={chosen}
      catalog={opts.data}
      canEdit={id ? current.data!.canEdit : perms.data!.canEdit}
      saved={!!id}
    />
  );
}

function Editor({
  original,
  catalog,
  canEdit,
  saved,
}: {
  original: Chart;
  catalog: Catalog;
  canEdit: boolean;
  saved: boolean;
}) {
  const [chart, set] = useState(original),
    [preview, setPreview] = useState(original);
  const [objectInput, setInput] = useState(original.objectPath),
    [target, setTarget] = useState(""),
    [refresh, bump] = useState(0);
  const suggest = useRef(!saved);
  const [notice, notify] = useState("");
  useEffect(() => {
    if (saved && sessionStorage.getItem("daxora.chart.saved") === original.id) {
      sessionStorage.removeItem("daxora.chart.saved");
      notify(t("Chart saved."));
    }
  }, [saved, original.id]);
  const connections = useConnections();
  const objects = useQuery({
    queryKey: ["objects", chart.connectionId],
    queryFn: () =>
      api<{ objects: { path: string }[] }>(
        "/connections/" + chart.connectionId + "/objects",
      ),
    enabled: canEdit && chart.connectionId !== zeroGuid,
  });
  const columns = useQuery({
    queryKey: ["chart-columns", chart.connectionId, chart.objectPath],
    queryFn: () =>
      api<{
        columns: Column[];
        rowCount: number;
        suggestion: Chart;
        map: Chart;
      }>(
        base +
          "/columns?" +
          new URLSearchParams({
            connectionId: chart.connectionId,
            path: chart.objectPath,
          }),
      ),
    enabled: canEdit && chart.connectionId !== zeroGuid && !!chart.objectPath,
  });
  const dashboards = useQuery({
    queryKey: ["chart-pin-targets"],
    queryFn: () =>
      api<{ items: { id: string; name: string }[] }>("/dashboards"),
    enabled: canEdit && saved,
  });
  const patch = (v: Partial<Chart>) => set((c) => ({ ...c, ...v }));
  useEffect(() => {
    if (suggest.current && columns.data) {
      const c = columns.data.suggestion;
      set((old) => ({
        ...old,
        name: old.name || c.name,
        x: c.x,
        grain: c.grain,
        measures: c.measures,
        type: c.type,
        sortByValue: c.sortByValue,
      }));
      suggest.current = false;
    }
  }, [columns.data]);
  useEffect(() => {
    if (!chart.objectPath && objects.data?.objects.length === 1) {
      const path = objects.data.objects[0].path;
      setInput(path);
      patch({ objectPath: path });
    }
  }, [objects.data, chart.objectPath]);
  useEffect(() => {
    const h = setTimeout(() => setPreview(chart), 250);
    return () => clearTimeout(h);
  }, [chart]);
  const save = useMutation({
    mutationFn: () => api<Chart>(base, "POST", chart),
    onSuccess: (c) => {
      if (!saved) {
        sessionStorage.setItem("daxora.chart.saved", c.id);
        location.assign("/charts/edit?id=" + c.id);
      }
      else {
        set(c);
        notify(t("Chart saved."));
      }
    },
  });
  const remove = useMutation({
    mutationFn: () => api(base + "/" + chart.id, "DELETE"),
    onSuccess: () => location.assign("/charts"),
  });
  const pin = useMutation({
    mutationFn: () =>
      api<{ id: string }>(base + "/" + chart.id + "/pin", "POST", {
        dashboardId: target || null,
      }),
    onSuccess: (d) => location.assign("/dashboards/" + d.id),
  });
  const cols = columns.data?.columns ?? [];
  const cOpts = (numeric = false) =>
    cols
      .filter((c) => !numeric || c.kind === 1)
      .map((c) => <option key={c.name}>{c.name}</option>);
  const enumOpts = (values: string[]) =>
    values.map((v, i) => (
      <option value={i} key={v}>
        {title(v)}
      </option>
    ));
  const measure = (i: number, v: Partial<Measure>) =>
    patch({
      measures: chart.measures.map((m, j) => (j === i ? { ...m, ...v } : m)),
    });
  const filter = (i: number, v: Partial<Filter>) =>
    patch({
      filters: chart.filters.map((m, j) => (j === i ? { ...m, ...v } : m)),
    });
  const err =
    columns.error ??
    objects.error ??
    connections.error ??
    save.error ??
    remove.error ??
    pin.error;
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{saved ? chart.name : t("New chart")}</h1>
          <p className="muted">
            {t(
              "Pick a table, what to measure and how to group it. The preview updates as you change it.",
            )}
          </p>
        </div>
        <div className="page-actions">
          <a className="btn ghost" href="/charts">
            {t("All charts")}
          </a>
          {canEdit && saved && (
            <button
              className="btn ghost"
              onClick={() => {
                if (confirm(t("Delete this chart?"))) remove.mutate();
              }}
            >
              {t("Delete")}
            </button>
          )}
          {canEdit && (
            <button
              className="btn primary"
              disabled={save.isPending}
              onClick={() => save.mutate()}
            >
              {t("Save chart")}
            </button>
          )}
        </div>
      </div>
      {err && (
        <p role="alert" className="notice bad">
          {err.message}
        </p>
      )}
      {notice && <p role="status">{notice}</p>}
      <div className="chart-editor">
        {canEdit && (
          <section className="panel ce-config">
            <label>
              {t("Name")}
              <input
                value={chart.name}
                onChange={(e) => patch({ name: e.target.value })}
              />
            </label>
            <label>
              {t("Connection")}
              <select
                value={chart.connectionId}
                onChange={(e) => {
                  suggest.current = true;
                  setInput("");
                  patch({ connectionId: e.target.value, objectPath: "" });
                }}
              >
                <option value={zeroGuid}>{t("Choose")}</option>
                {connections.data
                  ?.filter((c) => c.canRead)
                  .map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
              </select>
            </label>
            <label>
              {t("Table, file or endpoint")}
              <input
                list="chart-objects"
                value={objectInput}
                onChange={(e) => setInput(e.target.value)}
                onBlur={() => {
                  if (objectInput.trim() !== chart.objectPath) {
                    suggest.current = true;
                    patch({ objectPath: objectInput.trim() });
                  }
                }}
                onKeyDown={(e) => {
                  if (e.key === "Enter") e.currentTarget.blur();
                }}
              />
              <datalist id="chart-objects">
                {objects.data?.objects.map((o) => (
                  <option key={o.path} value={o.path} />
                ))}
              </datalist>
            </label>
            {columns.isFetching && <p role="status">{t("Loading columns…")}</p>}
            {!!cols.length && (
              <>
                <span className="small">{t("Chart type")}</span>
                <div className="ce-types">
                  {catalog.types.map((v, i) => (
                    <button
                      className={"ce-type " + (chart.type === i ? "sel" : "")}
                      aria-pressed={chart.type === i}
                      key={v}
                      onClick={() => {
                        if (i === 12 && columns.data) {
                          const m = columns.data.map;
                          patch({
                            type: i,
                            x: m.x,
                            grain: m.grain,
                            measures: m.measures,
                          });
                        } else patch({ type: i });
                      }}
                    >
                      {t(v)}
                    </button>
                  ))}
                </div>
                {chart.type !== 9 && (
                  <label>
                    {t(
                      chart.type === 12
                        ? "Longitude column"
                        : chart.type === 7
                          ? "X (number)"
                          : "Group by (X)",
                    )}
                    <select
                      value={chart.x ?? ""}
                      onChange={(e) => {
                        const x = e.target.value;
                        patch({
                          x: x || null,
                          grain:
                            cols.some((c) => c.name === x && c.kind === 2) &&
                            !chart.grain
                              ? 3
                              : chart.grain,
                        });
                      }}
                    >
                      <option value="">{t("Choose")}</option>
                      {cOpts()}
                    </select>
                  </label>
                )}
                {chart.x && (
                  <label>
                    {t("Axis title")}
                    <input
                      value={chart.xTitle ?? ""}
                      onChange={(e) =>
                        patch({ xTitle: e.target.value || null })
                      }
                    />
                  </label>
                )}
                {cols.find((c) => c.name === chart.x)?.kind === 2 && (
                  <label>
                    {t("Date grain")}
                    <select
                      value={chart.grain}
                      onChange={(e) => patch({ grain: +e.target.value })}
                    >
                      {enumOpts(catalog.grains)}
                    </select>
                  </label>
                )}
                <label>
                  {t("Series")}
                  <select
                    value={chart.series ?? ""}
                    onChange={(e) => patch({ series: e.target.value || null })}
                  >
                    <option value="">{t("None")}</option>
                    {cOpts()}
                  </select>
                </label>
                <h3>{t("Measures")}</h3>
                {chart.measures.map((m, i) => (
                  <div className="ce-measure" key={i}>
                    <select
                      aria-label={t("Aggregation")}
                      value={m.agg}
                      onChange={(e) => measure(i, { agg: +e.target.value })}
                    >
                      {enumOpts(catalog.aggregations)}
                    </select>
                    <select
                      aria-label={t("Measure column")}
                      value={m.column ?? ""}
                      onChange={(e) =>
                        measure(i, { column: e.target.value || null })
                      }
                    >
                      <option value="">
                        {m.agg === 0 ? t("Rows") : t("Choose")}
                      </option>
                      {cOpts(m.agg !== 0 && m.agg !== 5)}
                    </select>
                    <input
                      aria-label={t("Measure label")}
                      value={m.label ?? ""}
                      onChange={(e) =>
                        measure(i, { label: e.target.value || null })
                      }
                    />
                    {chart.measures.length > 1 && (
                      <button
                        aria-label={t("Remove measure")}
                        onClick={() =>
                          patch({
                            measures: chart.measures.filter((_, j) => i !== j),
                          })
                        }
                      >
                        ×
                      </button>
                    )}
                  </div>
                ))}
                {chart.measures.length < 4 && (
                  <button
                    className="btn small"
                    onClick={() =>
                      patch({
                        measures: [
                          ...chart.measures,
                          { agg: 0, column: null, label: null },
                        ],
                      })
                    }
                  >
                    + {t("Measure")}
                  </button>
                )}
                <h3>{t("Filters")}</h3>
                {chart.filters.map((f, i) => (
                  <div className="ce-filter" key={i}>
                    <select
                      aria-label={t("Filter column")}
                      value={f.column}
                      onChange={(e) => filter(i, { column: e.target.value })}
                    >
                      {cOpts()}
                    </select>
                    <select
                      aria-label={t("Filter operator")}
                      value={f.op}
                      onChange={(e) => filter(i, { op: +e.target.value })}
                    >
                      {enumOpts(catalog.operators)}
                    </select>
                    {f.op !== 6 && (
                      <input
                        aria-label={t("Filter value")}
                        list={"filter-" + i}
                        value={f.value}
                        onChange={(e) => filter(i, { value: e.target.value })}
                      />
                    )}
                    <datalist id={"filter-" + i}>
                      {cols
                        .find((c) => c.name === f.column)
                        ?.topValues.map((v) => (
                          <option key={v} value={v} />
                        ))}
                    </datalist>
                    <button
                      aria-label={t("Remove filter")}
                      onClick={() =>
                        patch({
                          filters: chart.filters.filter((_, j) => i !== j),
                        })
                      }
                    >
                      ×
                    </button>
                  </div>
                ))}
                <button
                  className="btn small"
                  onClick={() =>
                    patch({
                      filters: [
                        ...chart.filters,
                        { column: cols[0].name, op: 0, value: "" },
                      ],
                    })
                  }
                >
                  + {t("Filter")}
                </button>
                <label>
                  {t("Top N")}
                  <input
                    type="number"
                    min={1}
                    value={chart.topN ?? ""}
                    onChange={(e) =>
                      patch({ topN: e.target.value ? +e.target.value : null })
                    }
                  />
                </label>
                {(
                  [
                    ["sortByValue", "Sort by value"],
                    ["descending", "Descending"],
                    ["showLabels", "Show labels"],
                    ["allowPartialData", "Allow partial data"],
                  ] as const
                ).map(([k, label]) => (
                  <label className="check" key={k}>
                    <input
                      type="checkbox"
                      checked={chart[k]}
                      onChange={(e) => patch({ [k]: e.target.checked })}
                    />
                    {t(label)}
                  </label>
                ))}
              </>
            )}
          </section>
        )}
        <section className="panel ce-preview">
          <div className="panel-head">
            <h2>{chart.name || t("Preview")}</h2>
            <span className="small muted">
              {chart.objectPath}
              {columns.data &&
                " · " +
                  columns.data.rowCount.toLocaleString() +
                  " " +
                  t("rows")}
            </span>
          </div>
          <ChartView
            chart={preview}
            height={420}
            draft={canEdit}
            refresh={refresh}
          />
          <button className="btn small" onClick={() => bump((v) => v + 1)}>
            {t("Refresh data")}
          </button>
          {canEdit && saved && (
            <div className="toolbar">
              <label>
                {t("Dashboard")}
                <select
                  value={target}
                  onChange={(e) => setTarget(e.target.value)}
                >
                  <option value="">{t("New dashboard")}</option>
                  {dashboards.data?.items.map((d) => (
                    <option key={d.id} value={d.id}>
                      {d.name}
                    </option>
                  ))}
                </select>
              </label>
              <button
                className="btn"
                disabled={pin.isPending}
                onClick={() => pin.mutate()}
              >
                {t("Add to dashboard")}
              </button>
            </div>
          )}
        </section>
      </div>
    </>
  );
}
