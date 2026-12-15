// ECharts bridge (Daxora ETL 1.16). Options come from the server as JSON; clicks go back to .NET when a reference is given.
window.dfCharts = (function () {
  const charts = new Map();
  const palette = ["#0e9f4f", "#2563eb", "#f59e0b", "#7c3aed", "#ef4444", "#0891b2", "#84cc16", "#db2777", "#64748b", "#14b8a6"];
  function ensure(id) {
    const el = document.getElementById(id);
    if (!el || !window.echarts) return null;
    let c = charts.get(id);
    if (c && c.getDom() !== el) { c.dispose(); c = null; }
    if (!c) {
      c = echarts.init(el, window.dfTheme && window.dfTheme.isDark() ? "dark" : null, { renderer: "canvas" });
      if (window.dfTheme && window.dfTheme.isDark()) c.setOption({ backgroundColor: "transparent" });
      charts.set(id, c);
      if (window.ResizeObserver) new ResizeObserver(() => c.resize()).observe(el);
    }
    return c;
  }
  const last = new Map();
  // Map charts (Leaflet): points coloured by group, fitted to the data. Tiles need internet; points show regardless.
  const maps = new Map();
  function renderMap(id, opt) {
    const el = document.getElementById(id);
    if (!el || !window.L) return false;
    const old = charts.get(id); if (old) { old.dispose(); charts.delete(id); }
    let m = maps.get(id);
    if (m && m.getContainer() !== el) { m.remove(); m = null; }
    if (!m) {
      m = L.map(el, { scrollWheelZoom: false, preferCanvas: true });
      if (opt.tiles) L.tileLayer(opt.tiles, { maxZoom: 19, attribution: "© OpenStreetMap contributors" }).addTo(m);
      maps.set(id, m);
      if (window.ResizeObserver) new ResizeObserver(() => m.invalidateSize()).observe(el);
    }
    m.eachLayer(l => { if (!(l instanceof L.TileLayer)) m.removeLayer(l); });
    const layer = L.featureGroup();
    for (const p of opt.points || []) {
      const color = palette[(p[2] || 0) % palette.length];
      L.circleMarker([p[0], p[1]], { radius: 5, weight: 1, color: color, fillColor: color, fillOpacity: 0.75 })
        .bindTooltip((p[3] ? p[3] + "<br>" : "") + p[0] + ", " + p[1]).addTo(layer);
    }
    layer.addTo(m);
    if ((opt.points || []).length > 0) m.fitBounds(layer.getBounds().pad(0.1), { maxZoom: 15 }); else m.setView([24.4, 54.4], 6);
    if (m._dfLegend) { m.removeControl(m._dfLegend); m._dfLegend = null; }
    if ((opt.groups || []).length > 1) {
      const lg = L.control({ position: "bottomright" });
      lg.onAdd = () => { const d = L.DomUtil.create("div", "map-legend"); d.innerHTML = opt.groups.map((g, i) => '<div><i style="background:' + palette[i % palette.length] + '"></i>' + (g || "(blank)").replace(/[<>&]/g, "") + "</div>").join(""); return d; };
      lg.addTo(m); m._dfLegend = lg;
    }
    setTimeout(() => m.invalidateSize(), 50);
    return true;
  }
  return {
    // A theme change re-creates the charts with the matching ECharts theme and draws them again.
    retheme: function () {
      for (const [id, c] of charts) { c.dispose(); charts.delete(id); const prev = last.get(id); if (prev) this.render(id, prev.json, prev.dotnet); }
    },
    render: function (id, json, dotnet) {
      last.set(id, { json: json, dotnet: dotnet });
      const parsed = typeof json === "string" ? JSON.parse(json) : json;
      if (parsed && parsed.dfMap) return renderMap(id, parsed);
      const c = ensure(id);
      if (!c) return false;
      const opt = typeof json === "string" ? JSON.parse(json) : json;
      if (!opt.color) opt.color = palette;
      opt.textStyle = Object.assign({ fontFamily: "Inter, 'Segoe UI', system-ui, sans-serif" }, opt.textStyle || {});
      c.setOption(opt, true);
      c.off("click");
      if (dotnet) c.on("click", p => {
        const key = (p.data && p.data.id) || p.name || "";
        const type = p.dataType || p.componentSubType || "";
        if (typeof dotnet === "function") dotnet(key, type);
        else dotnet.invokeMethodAsync("OnChartClick", key, type);
      });
      return true;
    },
    dispose: function (id) {
      const c = charts.get(id); if (c) { c.dispose(); charts.delete(id); }
      const m = maps.get(id); if (m) { m.remove(); maps.delete(id); }
    },
    savePng: function (id, name) {
      const c = charts.get(id); if (!c) return;
      const a = document.createElement("a"); a.href = c.getDataURL({ pixelRatio: 2, backgroundColor: "#fff" }); a.download = name; a.click();
    },
    saveText: function (name, text, mime) {
      const url = URL.createObjectURL(new Blob(["\ufeff" + text], { type: mime + ";charset=utf-8" }));
      const a = document.createElement("a"); a.href = url; a.download = name; a.click(); setTimeout(() => URL.revokeObjectURL(url), 2000);
    },
    png: function (id) { const c = charts.get(id); return c ? c.getDataURL({ pixelRatio: 2, backgroundColor: "#fff" }) : null; }
  };
})();

