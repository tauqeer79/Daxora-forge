// Flow viewport: pan, zoom (wheel, buttons, pinch), fit, keyboard moves between boxes, drag to arrange, full screen.
// The boxes and lines are drawn by Blazor; this file only moves the camera and reports taps and moves back to the page.
window.flowView = (function () {
  const MIN = 0.04, MAX = 3;
  const views = {};

  function view(id) { return views[id]; }

  function apply(v) {
    v.vp.setAttribute("transform", "translate(" + v.x.toFixed(2) + "," + v.y.toFixed(2) + ") scale(" + v.k.toFixed(4) + ")");
    v.stage.dataset.zoom = v.k.toFixed(2);
    v.stage.classList.toggle("lod-low", v.k < 0.42);
    v.stage.classList.toggle("lod-mid", v.k >= 0.42 && v.k < 0.7);
    try { sessionStorage.setItem("flow-view:" + v.key, JSON.stringify({ x: v.x, y: v.y, k: v.k })); } catch (e) { }
  }

  function size(v) { const r = v.stage.getBoundingClientRect(); return { w: r.width, h: r.height }; }

  function bounds(v) {
    const g = v.vp.querySelector(".fx-nodes");
    let x1 = Infinity, y1 = Infinity, x2 = -Infinity, y2 = -Infinity;
    const list = g ? Array.from(g.children) : [];
    list.forEach(function (n) {
      const x = parseFloat(n.dataset.x), y = parseFloat(n.dataset.y), w = parseFloat(n.dataset.w), h = parseFloat(n.dataset.h);
      if (isNaN(x)) return;
      x1 = Math.min(x1, x); y1 = Math.min(y1, y); x2 = Math.max(x2, x + w); y2 = Math.max(y2, y + h);
    });
    return list.length && isFinite(x1) ? { x: x1, y: y1, w: x2 - x1, h: y2 - y1 } : null;
  }

  // Opening view: the whole graph when it stays readable; otherwise a readable zoom from its left edge (Fit still shows everything).
  function initial(v) {
    const b = bounds(v), s = size(v);
    if (!b || s.w < 10) return;
    const reserve = v.panelWidth || 0, pad = 40;
    const k = Math.min(1.25, (s.w - reserve - pad * 2) / b.w, (s.h - pad * 2) / b.h);
    if (k >= 0.5) { fit(v); return; }
    v.k = 0.62;
    v.x = pad - b.x * v.k + (v.rtlPanel ? reserve : 0);
    v.y = (b.h * v.k > s.h - pad * 2) ? pad - b.y * v.k : (s.h - b.h * v.k) / 2 - b.y * v.k;
    apply(v);
  }

  function zoomAt(v, factor, cx, cy) {
    const k = Math.min(MAX, Math.max(MIN, v.k * factor));
    const f = k / v.k;
    v.x = cx - (cx - v.x) * f; v.y = cy - (cy - v.y) * f; v.k = k;
    apply(v);
  }

  function fit(v, pad) {
    const b = bounds(v), s = size(v);
    if (!b || s.w < 10) return;
    pad = pad == null ? 40 : pad;
    const reserve = v.panelWidth || 0;
    const k = Math.min(1.25, Math.max(MIN, Math.min((s.w - reserve - pad * 2) / b.w, (s.h - pad * 2) / b.h)));
    v.k = k;
    v.x = (s.w - reserve - b.w * k) / 2 - b.x * k + (v.rtlPanel ? reserve : 0);
    v.y = (s.h - b.h * k) / 2 - b.y * k;
    apply(v);
  }

  function nodeEl(v, id) { return v.vp.querySelector('.fx-node[data-id="' + CSS.escape(id) + '"]'); }

  function reveal(v, el) {
    const x = parseFloat(el.dataset.x), y = parseFloat(el.dataset.y), w = parseFloat(el.dataset.w), h = parseFloat(el.dataset.h), s = size(v);
    const left = x * v.k + v.x, top = y * v.k + v.y, right = left + w * v.k, bottom = top + h * v.k;
    const m = 24, avail = s.w - (v.panelWidth || 0);
    let dx = 0, dy = 0;
    if (left < m) dx = m - left; else if (right > avail - m) dx = avail - m - right;
    if (top < m) dy = m - top; else if (bottom > s.h - m) dy = s.h - m - bottom;
    if (dx || dy) { v.x += dx; v.y += dy; apply(v); }
  }

  function neighbours(el, dir) {
    const attr = dir === "right" ? "out" : "in";
    return (el.dataset[attr] || "").split("|").filter(Boolean);
  }

  function column(v, el) {
    const x = el.dataset.x;
    return Array.from(v.vp.querySelectorAll(".fx-node")).filter(function (n) { return n.dataset.x === x; })
      .sort(function (a, b) { return parseFloat(a.dataset.y) - parseFloat(b.dataset.y); });
  }

  function move(v, el, dir) {
    let target = null;
    if (dir === "left" || dir === "right") {
      const ids = neighbours(el, dir);
      const cands = ids.map(function (i) { return nodeEl(v, i); }).filter(Boolean);
      if (cands.length) {
        const cy = parseFloat(el.dataset.y);
        target = cands.sort(function (a, b) { return Math.abs(parseFloat(a.dataset.y) - cy) - Math.abs(parseFloat(b.dataset.y) - cy); })[0];
      }
    } else {
      const col = column(v, el), i = col.indexOf(el);
      target = col[i + (dir === "down" ? 1 : -1)] || null;
    }
    if (target) { target.focus({ preventScroll: true }); reveal(v, target); }
  }

  function init(id, dotnet, opts) {
    dispose(id);
    const root = document.getElementById(id);
    if (!root) return;
    const stage = root.querySelector(".fx-stage"), vp = root.querySelector("#" + id + "-vp");
    if (!stage || !vp) return;
    const v = views[id] = { id: id, root: root, stage: stage, vp: vp, dotnet: dotnet, x: 0, y: 0, k: 1, key: opts.key || "all", arrange: !!opts.arrange, panelWidth: 0, rtlPanel: false, pointers: new Map(), handlers: [] };
    try { const s = JSON.parse(sessionStorage.getItem("flow-view:" + v.key) || "null"); if (s && isFinite(s.k)) { v.x = s.x; v.y = s.y; v.k = s.k; v.restored = true; } } catch (e) { }
    function on(target, type, fn, o) { target.addEventListener(type, fn, o); v.handlers.push([target, type, fn, o]); }

    let drag = null, pinch = null;
    on(stage, "pointerdown", function (e) {
      if (e.pointerType === "mouse" && e.button !== 0) return;
      v.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      const node = e.target.closest ? e.target.closest(".fx-node") : null;
      const grp = e.target.closest ? e.target.closest(".fx-toggle") : null;
      if (grp) return;
      if (v.pointers.size === 2) {
        const p = Array.from(v.pointers.values());
        pinch = { d: Math.hypot(p[0].x - p[1].x, p[0].y - p[1].y), cx: (p[0].x + p[1].x) / 2, cy: (p[0].y + p[1].y) / 2 };
        drag = null; return;
      }
      drag = { id: e.pointerId, sx: e.clientX, sy: e.clientY, ox: v.x, oy: v.y, node: node, moved: false, touch: e.pointerType !== "mouse" };
      try { stage.setPointerCapture(e.pointerId); } catch (x) { }
    });
    on(stage, "pointermove", function (e) {
      if (!v.pointers.has(e.pointerId)) return;
      v.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      if (pinch && v.pointers.size >= 2) {
        const p = Array.from(v.pointers.values()), d = Math.hypot(p[0].x - p[1].x, p[0].y - p[1].y);
        const cx = (p[0].x + p[1].x) / 2, cy = (p[0].y + p[1].y) / 2, r = stage.getBoundingClientRect();
        if (pinch.d > 0) zoomAt(v, d / pinch.d, cx - r.left, cy - r.top);
        v.x += cx - pinch.cx; v.y += cy - pinch.cy; apply(v);
        pinch.d = d; pinch.cx = cx; pinch.cy = cy; return;
      }
      if (!drag || drag.id !== e.pointerId) return;
      const dx = e.clientX - drag.sx, dy = e.clientY - drag.sy, limit = drag.touch ? 12 : 6;
      if (!drag.moved && Math.hypot(dx, dy) > limit) { drag.moved = true; stage.classList.add("dragging"); }
      if (!drag.moved) return;
      if (drag.node && v.arrange) {
        const ox = parseFloat(drag.node.dataset.x), oy = parseFloat(drag.node.dataset.y);
        drag.node.setAttribute("transform", "translate(" + (ox + dx / v.k).toFixed(1) + "," + (oy + dy / v.k).toFixed(1) + ")");
        drag.node.classList.add("moving");
      } else { v.x = drag.ox + dx; v.y = drag.oy + dy; apply(v); }
    });
    function end(e) {
      v.pointers.delete(e.pointerId);
      if (v.pointers.size < 2) pinch = null;
      if (!drag || drag.id !== e.pointerId) return;
      const d = drag; drag = null; stage.classList.remove("dragging");
      try { stage.releasePointerCapture(e.pointerId); } catch (x) { }
      if (e.type === "pointercancel") { if (d.node) d.node.classList.remove("moving"); return; }
      if (!d.moved) {
        if (d.node) { d.node.focus({ preventScroll: true }); dotnet.invokeMethodAsync("NodeTapped", d.node.dataset.id); }
        else dotnet.invokeMethodAsync("BackgroundTapped");
      } else if (d.node && v.arrange) {
        d.node.classList.remove("moving");
        const dx = (e.clientX - d.sx) / v.k, dy = (e.clientY - d.sy) / v.k;
        dotnet.invokeMethodAsync("NodeMoved", d.node.dataset.id, dx, dy);
      }
    }
    on(stage, "pointerup", end); on(stage, "pointercancel", end);
    on(stage, "wheel", function (e) {
      e.preventDefault();
      const r = stage.getBoundingClientRect();
      const f = Math.exp(-e.deltaY * (e.ctrlKey ? 0.01 : 0.0015));
      zoomAt(v, f, e.clientX - r.left, e.clientY - r.top);
    }, { passive: false });
    on(stage, "dblclick", function (e) {
      const node = e.target.closest ? e.target.closest(".fx-node") : null;
      if (node) dotnet.invokeMethodAsync("NodeOpened", node.dataset.id);
    });
    on(root, "keydown", function (e) {
      const tag = (e.target.tagName || "").toLowerCase();
      if (tag === "input" || tag === "select" || tag === "textarea") return;
      const el = e.target.closest ? e.target.closest(".fx-node") : null;
      const s = size(v), c = [(s.w - v.panelWidth) / 2, s.h / 2];
      const dirs = { ArrowLeft: "left", ArrowRight: "right", ArrowUp: "up", ArrowDown: "down" };
      if (dirs[e.key] && el) { e.preventDefault(); move(v, el, dirs[e.key]); return; }
      if (dirs[e.key] && e.target === stage) { e.preventDefault(); const st = 60; if (e.key === "ArrowLeft") v.x += st; if (e.key === "ArrowRight") v.x -= st; if (e.key === "ArrowUp") v.y += st; if (e.key === "ArrowDown") v.y -= st; apply(v); return; }
      if ((e.key === "Enter" || e.key === " ") && el) { e.preventDefault(); dotnet.invokeMethodAsync("NodeTapped", el.dataset.id); return; }
      if ((e.key === "o" || e.key === "O") && el && !e.ctrlKey && !e.metaKey) { dotnet.invokeMethodAsync("NodeOpened", el.dataset.id); return; }
      if (e.key === "+" || e.key === "=") { e.preventDefault(); zoomAt(v, 1.25, c[0], c[1]); }
      else if (e.key === "-" || e.key === "_") { e.preventDefault(); zoomAt(v, 0.8, c[0], c[1]); }
      else if (e.key === "0") { e.preventDefault(); fit(v); }
      else if ((e.key === "p" || e.key === "P") && !e.ctrlKey && !e.metaKey) { dotnet.invokeMethodAsync("TogglePresentation"); }
      else if (e.key === "/") { e.preventDefault(); dotnet.invokeMethodAsync("FocusSearch"); }
      else if (e.key === "Escape") { dotnet.invokeMethodAsync("EscapePressed"); }
    });
    on(document, "keydown", function (e) {
      if (e.key === "Escape" && !root.contains(e.target) && root.dataset.present === "1") dotnet.invokeMethodAsync("EscapePressed");
    });
    on(document, "fullscreenchange", function () { if (!document.fullscreenElement) dotnet.invokeMethodAsync("LeftFullscreen"); });
    if (window.ResizeObserver) { const ro = new ResizeObserver(function () { v.resized = true; }); ro.observe(stage); v.ro = ro; }
    apply(v);
    if (!v.restored) initial(v);
  }

  function dispose(id) {
    const v = views[id]; if (!v) return;
    v.handlers.forEach(function (h) { h[0].removeEventListener(h[1], h[2], h[3]); });
    if (v.ro) v.ro.disconnect();
    delete views[id];
  }

  return {
    init: init, dispose: dispose,
    fit: function (id) { const v = view(id); if (v) fit(v); },
    initial: function (id) { const v = view(id); if (v) initial(v); },
    zoom: function (id, f) { const v = view(id); if (!v) return; const s = size(v); zoomAt(v, f, (s.w - v.panelWidth) / 2, s.h / 2); },
    setArrange: function (id, on) { const v = view(id); if (v) { v.arrange = !!on; v.stage.classList.toggle("arrange", !!on); } },
    setPanel: function (id, width, rtl) { const v = view(id); if (v) { v.panelWidth = width || 0; v.rtlPanel = !!rtl; } },
    center: function (id, nodeId) {
      const v = view(id); if (!v) return;
      const el = nodeEl(v, nodeId); if (!el) return;
      const s = size(v), x = parseFloat(el.dataset.x), y = parseFloat(el.dataset.y), w = parseFloat(el.dataset.w), h = parseFloat(el.dataset.h);
      const k = Math.max(v.k, 0.8);
      v.k = k; v.x = (s.w - v.panelWidth) / 2 - (x + w / 2) * k; v.y = s.h / 2 - (y + h / 2) * k; apply(v);
    },
    reveal: function (id, nodeId) { const v = view(id); if (!v) return; const el = nodeEl(v, nodeId); if (el) reveal(v, el); },
    focusNode: function (id, nodeId) { const v = view(id); if (!v) return; const el = nodeEl(v, nodeId); if (el) { el.focus({ preventScroll: true }); reveal(v, el); } },
    focusSearch: function (id) { const i = document.querySelector("#" + id + " .fx-search"); if (i) i.focus(); },
    focusStage: function (id) { const v = view(id); if (v) v.stage.focus(); },
    fullscreen: function (id, on) {
      const v = view(id); if (!v) return false;
      try {
        if (on && !document.fullscreenElement && v.root.requestFullscreen) { v.root.requestFullscreen().catch(function () { }); return true; }
        if (!on && document.fullscreenElement && document.exitFullscreen) { document.exitFullscreen().catch(function () { }); }
      } catch (e) { }
      return false;
    },
    state: function (id) { const v = view(id); return v ? { x: v.x, y: v.y, k: v.k } : null; }
  };
})();
