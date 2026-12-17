import { PagedTable } from "../PagedTable";
import { useEffect, useId, useRef, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { base, type Chart, type Computed, type Filter } from "./types";

type Bridge = {
  render(id: string, option: unknown, click?: (key: string) => void): boolean;
  dispose(id: string): void;
  savePng(id: string, file: string): void;
  saveText(file: string, text: string, mime: string): void;
};
declare global {
  interface Window {
    dfCharts?: Bridge;
    echarts?: unknown;
    L?: unknown;
  }
}
const scripts = new Map<string, Promise<void>>();
function loadScript(path: string) {
  if (!scripts.has(path))
    scripts.set(
      path,
      new Promise<void>((resolve, reject) => {
        const el = document.createElement("script");
        el.src = path;
        el.onload = () => resolve();
        el.onerror = () => {
          scripts.delete(path);
          el.remove();
          reject(new Error(t("Chart library could not load.")));
        };
        document.head.appendChild(el);
      }),
    );
  return scripts.get(path)!;
}
async function loadLibrary(map: boolean) {
  if (!window.echarts) await loadScript("/lib/echarts/echarts.min.js");
  if (map && !window.L) {
    if (!document.querySelector('link[href="/lib/leaflet/leaflet.css"]')) {
      const css = document.createElement("link");
      css.rel = "stylesheet";
      css.href = "/lib/leaflet/leaflet.css";
      document.head.appendChild(css);
    }
    await loadScript("/lib/leaflet/leaflet.js");
  }
  if (!window.dfCharts) await loadScript("/chart-view.js");
}
function csv(value: unknown) {
  const text = String(value ?? "");
  // Spreadsheet apps interpret formula prefixes in text cells when opening CSV.
  const escaped =
    typeof value === "string" && /^[=+@\-\t\r]/.test(text) ? "'" + text : text;
  return '"' + escaped.replaceAll('"', '""') + '"';
}
function saveCsv(result: Computed, name: string) {
  const lines = [result.columns, ...result.rows].map((row) =>
    row.map(csv).join(","),
  );
  const href = URL.createObjectURL(
    new Blob(["\ufeff" + lines.join("\r\n")], {
      type: "text/csv;charset=utf-8",
    }),
  );
  const link = document.createElement("a");
  link.download = (name || "chart") + ".csv";
  link.href = href;
  link.click();
  setTimeout(() => URL.revokeObjectURL(href), 1000);
}
const noFilters: Filter[] = [];
export function ChartView({
  chart,
  filters = noFilters,
  height = 320,
  tools = true,
  draft = false,
  refresh = 0,
  onDrill,
}: {
  chart: Chart;
  filters?: Filter[];
  height?: number;
  tools?: boolean;
  draft?: boolean;
  refresh?: number;
  onDrill?: (column: string, value: string) => void;
}) {
  const id = "analytics-" + useId().replaceAll(":", "");
  const drill = useRef(onDrill);
  drill.current = onDrill;
  const [error, report] = useState("");
  const [theme, updateTheme] = useState(document.documentElement.dataset.theme);
  const result = useQuery({
    queryKey: ["chart-result", draft ? chart : chart.id, filters, refresh],
    queryFn: () =>
      api<Computed>(
        draft ? base + "/preview" : base + "/" + chart.id + "/render",
        "POST",
        draft
          ? { chart, filters, refresh: refresh > 0 }
          : { filters, refresh: refresh > 0 },
      ),
    enabled: !!chart.objectPath,
    staleTime: 30000,
  });
  const data = result.data;
  const kpi = chart.type === 9 || !chart.x,
    table = chart.type === 10,
    map = chart.type === 12;
  useEffect(() => {
    const obs = new MutationObserver(() =>
      updateTheme(document.documentElement.dataset.theme),
    );
    obs.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ["data-theme"],
    });
    return () => obs.disconnect();
  }, []);
  useEffect(() => {
    if (!data || kpi || table) return;
    let alive = true;
    report("");
    loadLibrary(map)
      .then(() => {
        if (!alive) return;
        const option = structuredClone(data.option);
        if (
          map &&
          typeof option.tiles === "string" &&
          new URL(option.tiles, location.origin).origin !== location.origin
        )
          option.tiles = "";
        if (
          !window.dfCharts!.render(id, option, (key) => {
            if (chart.x && key) drill.current?.(chart.x, key);
          })
        )
          throw new Error(t("Unable to display chart."));
      })
      .catch((e) => {
        if (alive) report(String(e.message));
      });
    return () => {
      alive = false;
      window.dfCharts?.dispose(id);
    };
  }, [data, kpi, table, map, id, theme, chart.x]);
  if (result.error)
    return (
      <p role="alert" className="chart-msg bad-text">
        {result.error.message}
      </p>
    );
  if (!data)
    return (
      <div className="chart-msg muted" style={{ height }} role="status">
        {t(chart.objectPath ? "Loading…" : "Choose a table to preview.")}
      </div>
    );
  return (
    <div className="chart-wrap">
      {kpi ? (
        <div className="kpi-tile" style={{ height }}>
          <b>
            {data.kpi?.toLocaleString(document.documentElement.lang) ?? "—"}
          </b>
          <span>{data.kpiLabel}</span>
        </div>
      ) : table ? (
        <div className="table-scroll" style={{ maxHeight: height }}>
          <PagedTable className="data compact">
            <thead>
              <tr>
                {data.columns.map((c, i) => (
                  <th key={i}>{c}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {data.rows.slice(0, 500).map((r, i) => (
                <tr key={i}>
                  {r.map((v, j) => (
                    <td key={j}>{String(v ?? "")}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </PagedTable>
        </div>
      ) : (
        <div
          className="echart"
          id={id}
          style={{ height, width: "100%" }}
          role="img"
          aria-label={chart.name}
        />
      )}
      {data.note && <p className="small muted">{data.note}</p>}
      {error && <p role="alert">{error}</p>}
      {tools && (
        <div className="chart-tools">
          {!kpi && !table && !map && (
            <button
              className="btn small ghost"
              onClick={() => window.dfCharts?.savePng(id, chart.name + ".png")}
            >
              PNG
            </button>
          )}
          <button
            className="btn small ghost"
            onClick={() => saveCsv(data, chart.name)}
          >
            CSV
          </button>
        </div>
      )}
    </div>
  );
}
export function ComputedPlot({
  label,
  option,
  height = 250,
}: {
  label: string;
  option: Record<string, unknown>;
  height?: number;
}) {
  const id = "plot-" + useId().replaceAll(":", "");
  const [error, report] = useState("");
  const key = JSON.stringify(option);
  useEffect(() => {
    let alive = true;
    report("");
    const draw = () => {
      if (
        alive &&
        window.dfCharts &&
        !window.dfCharts.render(id, JSON.parse(key))
      )
        report(t("Unable to display chart."));
    };
    loadLibrary(false)
      .then(draw)
      .catch((e) => {
        if (alive) report(e.message);
      });
    const observer = new MutationObserver(() => {
      window.dfCharts?.dispose(id);
      draw();
    });
    observer.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ["data-theme"],
    });
    return () => {
      alive = false;
      observer.disconnect();
      window.dfCharts?.dispose(id);
    };
  }, [id, key]);
  return (
    <>
      {error && <p role="alert">{error}</p>}
      <div
        className="echart"
        role="img"
        aria-label={label}
        id={id}
        style={{ height, width: "100%" }}
      />
    </>
  );
}
