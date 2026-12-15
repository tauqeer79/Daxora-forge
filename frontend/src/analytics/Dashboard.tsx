import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { ChartView } from "./ChartView";
import { type Board, type Tile, type Filter } from "./types";
import { DashboardMail } from "./DashboardMail";

export function Dashboard({ id }: { id: string }) {
  const key = ["open-dashboard", id];
  const client = useQueryClient();
  const endpoint = "/analytics/dashboards/" + id;
  const q = useQuery({ queryKey: key, queryFn: () => api<Board>(endpoint) });
  const [editing, edit] = useState(
    new URLSearchParams(location.search).get("edit") === "1",
  );
  const [mail, showMail] = useState(false),
    [refresh, bump] = useState(0),
    [selected, select] = useState("");
  const [filters, setFilters] = useState<Record<string, string>>({});
  const options = useQuery({
    queryKey: ["dashboard-filters", id, q.data?.tiles],
    queryFn: () => api<Record<string, string[]>>(endpoint + "/filters"),
    enabled: !!q.data?.tiles.length,
  });
  const [draft, setDraft] = useState<Board | null>(null);
  const board = draft ?? q.data;
  const timer = board?.refreshMinutes || 0;
  useEffect(() => {
    if (!timer) return;
    const n = setInterval(() => bump((v) => v + 1), timer * 60000);
    return () => clearInterval(n);
  }, [timer]);
  const save = useMutation({
    mutationFn: async (d: Board) => {
      await api(endpoint, "PUT", d);
      return d;
    },
    onSuccess: async (d) => {
      client.setQueryData(key, d);
      setDraft(null);
      await client.invalidateQueries({ queryKey: key });
    },
  });
  const remove = useMutation({
    mutationFn: () => api(endpoint, "DELETE"),
    onSuccess: () => location.assign("/dashboards"),
  });
  if (q.error) return <p role="alert">{q.error.message}</p>;
  if (!board) return <p role="status">{t("Loading…")}</p>;
  const b = board,
    editingAllowed = editing && b.canEdit;
  const write = (patch: Partial<Board>) => setDraft({ ...b, ...patch });
  const persist = (patch: Partial<Board>) => {
    const next = { ...b, ...patch };
    setDraft(next);
    save.mutate(next);
  };
  const resize = (index: number, patch: Partial<Tile>) =>
    persist({
      tiles: b.tiles.map((tile, i) =>
        i === index ? { ...tile, ...patch } : tile,
      ),
    });
  const move = (i: number, by: number) => {
    const tiles = [...b.tiles];
    [tiles[i], tiles[i + by]] = [tiles[i + by], tiles[i]];
    persist({ tiles });
  };
  const putFilter = (col: string, val: string) =>
    setFilters((old) => {
      const next = { ...old };
      if (val) next[col] = val;
      else delete next[col];
      return next;
    });
  const active: Filter[] = Object.entries(filters).map(([column, value]) => ({
    column,
    value,
    op: 0,
  }));
  const error = save.error ?? remove.error ?? options.error;
  return (
    <>
      <div className="page-head">
        <div>
          <h1>{b.name}</h1>
          <p className="muted">
            {b.description ||
              t("Click a bar or slice to filter the dashboard.")}
          </p>
        </div>
        <div className="page-actions">
          <button className="btn" onClick={() => bump((v) => v + 1)}>
            ↻ {t("Refresh")}
          </button>
          <button className="btn" onClick={() => showMail(!mail)}>
            {t("Email")}
          </button>
          <a className="btn" href="/dashboards">
            {t("Dashboards")}
          </a>
          {b.canEdit && (
            <button
              className="btn primary"
              disabled={save.isPending}
              onClick={() => {
                if (editing && draft)
                  save.mutate(draft, { onSuccess: () => edit(false) });
                else edit(!editing);
              }}
            >
              {t(editing ? "Done" : "Edit")}
            </button>
          )}
        </div>
      </div>
      {error && <p role="alert">{error.message}</p>}
      {mail && <DashboardMail id={id} canEdit={b.canEdit} />}
      {editingAllowed && (
        <section className="panel dash-edit">
          <fieldset disabled={save.isPending} style={{ border: 0, padding: 0 }}>
            <div className="form-grid three">
              <label>
                {t("Name")}
                <input
                  value={b.name}
                  onChange={(e) => write({ name: e.target.value })}
                />
              </label>
              <label>
                {t("Description")}
                <input
                  value={b.description}
                  onChange={(e) => write({ description: e.target.value })}
                />
              </label>
              <label>
                {t("Auto refresh (minutes, 0 = off)")}
                <input
                  type="number"
                  min={0}
                  max={1440}
                  value={b.refreshMinutes}
                  onChange={(e) => write({ refreshMinutes: +e.target.value })}
                />
              </label>
            </div>
            <div className="toolbar">
              <label>
                {t("Chart")}
                <select
                  value={selected}
                  onChange={(e) => select(e.target.value)}
                >
                  <option value="">{t("Choose")}</option>
                  {b.charts.map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.name}
                    </option>
                  ))}
                </select>
              </label>
              <button
                className="btn"
                disabled={!selected}
                onClick={() => {
                  const kpi =
                    b.charts.find((c) => c.id === selected)?.type === 9;
                  persist({
                    tiles: [
                      ...b.tiles,
                      {
                        chartId: selected,
                        width: kpi ? 3 : 6,
                        height: kpi ? 160 : 320,
                      },
                    ],
                  });
                }}
              >
                + {t("Add chart")}
              </button>
            </div>
            <label>{t("Dashboard filters")}</label>
            <div className="toolbar">
              {Object.keys(options.data ?? {}).map((col) => (
                <button
                  className={
                    "btn small " +
                    (b.filterColumns.includes(col) ? "primary" : "")
                  }
                  key={col}
                  aria-pressed={b.filterColumns.includes(col)}
                  onClick={() =>
                    persist({
                      filterColumns: b.filterColumns.includes(col)
                        ? b.filterColumns.filter((c) => c !== col)
                        : [...b.filterColumns, col],
                    })
                  }
                >
                  {col}
                </button>
              ))}
            </div>
            <button
              className="btn danger"
              onClick={() => {
                if (confirm(t("Delete this dashboard?"))) remove.mutate();
              }}
            >
              {t("Delete dashboard")}
            </button>
          </fieldset>
        </section>
      )}
      {(b.filterColumns.length > 0 || active.length > 0) && (
        <div className="dash-filters">
          {b.filterColumns.map((col, i) => (
            <label key={col}>
              {col}
              <input
                value={filters[col] ?? ""}
                list={"filter-options-" + i}
                placeholder={t("All")}
                onChange={(e) => putFilter(col, e.target.value)}
              />
              <datalist id={"filter-options-" + i}>
                {options.data?.[col]?.map((val) => (
                  <option key={val} value={val} />
                ))}
              </datalist>
            </label>
          ))}
          {active
            .filter((f) => !b.filterColumns.includes(f.column))
            .map((f) => (
              <button
                key={f.column}
                className="drill-chip"
                onClick={() => putFilter(f.column, "")}
              >
                {f.column}: {f.value} ×
              </button>
            ))}
          {!!active.length && (
            <button className="btn small ghost" onClick={() => setFilters({})}>
              {t("Clear filters")}
            </button>
          )}
        </div>
      )}
      {!b.tiles.length && (
        <div className="empty-state">
          <h3>{t("This dashboard is empty")}</h3>
          <p>
            {t(
              b.canEdit
                ? "Click Edit, then add charts."
                : "Ask an editor to add charts.",
            )}
          </p>
        </div>
      )}
      <div className="dash-grid">
        {b.tiles.map((tile, i) => {
          const c = b.charts.find((c) => c.id === tile.chartId);
          return (
            <section
              className="panel dash-tile"
              key={tile.chartId + "-" + i}
              style={{ gridColumn: "span " + tile.width }}
            >
              <div className="panel-head">
                <h2>
                  {c ? (
                    <a href={"/charts/edit?id=" + c.id}>{c.name}</a>
                  ) : (
                    t("Chart unavailable")
                  )}
                </h2>
              </div>
              {c && (
                <ChartView
                  chart={c}
                  height={tile.height}
                  filters={active}
                  refresh={refresh}
                  onDrill={putFilter}
                />
              )}
              {editingAllowed && (
                <div className="toolbar">
                  {(
                    [
                      ["Move earlier", i === 0, () => move(i, -1)],
                      [
                        "Move later",
                        i + 1 === b.tiles.length,
                        () => move(i, 1),
                      ],
                      [
                        "Narrower",
                        tile.width <= 3,
                        () => resize(i, { width: Math.max(3, tile.width - 3) }),
                      ],
                      [
                        "Wider",
                        tile.width >= 12,
                        () =>
                          resize(i, { width: Math.min(12, tile.width + 3) }),
                      ],
                      [
                        "Shorter",
                        tile.height <= 160,
                        () =>
                          resize(i, {
                            height: Math.max(160, tile.height - 80),
                          }),
                      ],
                      [
                        "Taller",
                        tile.height >= 720,
                        () =>
                          resize(i, {
                            height: Math.min(720, tile.height + 80),
                          }),
                      ],
                      [
                        "Remove",
                        false,
                        () =>
                          persist({ tiles: b.tiles.filter((_, j) => j !== i) }),
                      ],
                    ] as const
                  ).map(([text, disabled, act]) => (
                    <button
                      className="btn small ghost"
                      key={text}
                      disabled={disabled || save.isPending}
                      onClick={act}
                    >
                      {t(text)}
                    </button>
                  ))}
                </div>
              )}
            </section>
          );
        })}
      </div>
    </>
  );
}
