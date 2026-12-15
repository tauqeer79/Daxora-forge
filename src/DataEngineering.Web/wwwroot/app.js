// Download text produced on the server (diagnostic report, audit export) without a round-trip URL.
window.bide = {
  download: function (fileName, mime, content) {
    const blob = new Blob([content], { type: mime });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url; a.download = fileName;
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
};
// A per-browser preference (guided/advanced mode and the like); returns the stored value when called without one.
window.bide.pref = function (key, value) {
  try {
    if (value === undefined) return window.localStorage.getItem("bide." + key);
    window.localStorage.setItem("bide." + key, value);
  } catch (e) { return null; }
  return value;
};
window.bide.downloadBase64 = function (fileName, mime, base64) {
  const bin = atob(base64); const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  const url = URL.createObjectURL(new Blob([bytes], { type: mime }));
  const a = document.createElement("a"); a.href = url; a.download = fileName;
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
};

// Navigation preferences (per browser): rail mode for the whole sidebar and collapsed groups.
(function () {
  function read(k, d) { try { const v = localStorage.getItem(k); return v === null ? d : JSON.parse(v); } catch { return d; } }
  function write(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch { } }
  if (read("bide.nav.rail", false)) document.documentElement.classList.add("nav-rail");
  if (read("bide.nav.hidden", false)) document.documentElement.classList.add("nav-hidden");
  document.documentElement.classList.remove("nav-rail"); write("bide.nav.rail", false);
  window.bide.toggleHidden = function () {
    const on = document.documentElement.classList.toggle("nav-hidden");
    write("bide.nav.hidden", on); return on;
  };
  if (read("bide.copilot", false)) document.documentElement.classList.add("copilot-open");
  window.bide.toggleCopilot = function () {
    const on = document.documentElement.classList.toggle("copilot-open");
    write("bide.copilot", on);
    if (on) setTimeout(function () { const i = document.querySelector(".copilot .cp-input input"); if (i) i.focus(); }, 50);
    return on;
  };
  window.bide.openCopilot = function () {
    if (!document.documentElement.classList.contains("copilot-open")) window.bide.toggleCopilot();
    else setTimeout(function () { const i = document.querySelector(".copilot .cp-input input"); if (i) i.focus(); }, 50);
  };
  window.bide.toggleRail = function () {
    const on = document.documentElement.classList.toggle("nav-rail");
    write("bide.nav.rail", on); return on;
  };
  window.bide.getClosedGroups = function () { const v = read("bide.nav.closed2", null); return Array.isArray(v) ? v : null; };
  window.bide.setClosedGroups = function (list) { write("bide.nav.closed2", list); };
})();
// The top menu button: on narrow screens it opens the menu as an overlay, otherwise it hides or shows the whole menu
// (the "Collapse menu" button at the bottom of the menu keeps the icons-only rail).
window.bide.menuButton = function () {
  if (window.matchMedia("(max-width:860px)").matches) document.documentElement.classList.toggle("nav-open");
  else window.bide.toggleHidden();
};
document.addEventListener("click", function (e) {
  if (!document.documentElement.classList.contains("nav-open")) return;
  if (e.target.closest(".side-nav a") || (!e.target.closest(".sidebar") && !e.target.closest(".menu-btn")))
    document.documentElement.classList.remove("nav-open");
});
// Buttons declare data-action instead of inline handlers, so the Content-Security-Policy can forbid inline script.
document.addEventListener("click", function (e) {
  const b = e.target.closest("[data-action]");
  if (!b) return;
  if (b.dataset.action === "rail") window.bide.toggleRail();
  else if (b.dataset.action === "menu") window.bide.menuButton();
  else if (b.dataset.action === "copilot") window.bide.toggleCopilot();
  else if (b.dataset.action === "theme" && window.dfTheme) {
    window.dfTheme.next();
    window.dfThemeLabel();
    if (window.dfCharts) window.dfCharts.retheme();
  }
});
// The theme button says which theme is chosen.
window.dfThemeLabel = function () {
  if (!window.dfTheme) return;
  const names = document.documentElement.lang === "ar" ? { system: "النظام", light: "فاتح", dark: "داكن" } : { system: "System", light: "Light", dark: "Dark" };
  const text = " " + names[window.dfTheme.choice()];
  document.querySelectorAll(".theme-btn .theme-label").forEach(function (s) { if (s.textContent !== text) s.textContent = text; });
};
document.addEventListener("DOMContentLoaded", window.dfThemeLabel);
new MutationObserver(function () { window.dfThemeLabel(); }).observe(document.documentElement, { childList: true, subtree: true });

// Landing page: reveal sections as they scroll into view and count numbers up. Content is visible
// without this script (the hiding class is only added here) and nothing moves with reduced motion.
(function () {
  const reduce = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  function countUp(el) {
    const target = parseFloat(el.dataset.count); const suffix = el.dataset.suffix || "";
    if (isNaN(target) || reduce || target === 0) return;
    const start = performance.now(), dur = 1200;
    function tick(now) {
      const t = Math.min(1, (now - start) / dur), v = Math.round(target * (1 - Math.pow(1 - t, 3)));
      el.textContent = v + suffix; if (t < 1) requestAnimationFrame(tick);
    }
    requestAnimationFrame(tick);
  }
  let io = null;
  function scan() {
    const items = document.querySelectorAll(".reveal:not(.seen)");
    if (!items.length) return;
    if (reduce || !("IntersectionObserver" in window)) { items.forEach(e => e.classList.add("seen")); return; }
    document.documentElement.classList.add("reveal-on");
    io = io || new IntersectionObserver(entries => entries.forEach(en => {
      if (!en.isIntersecting) return;
      en.target.classList.add("seen"); io.unobserve(en.target);
      en.target.querySelectorAll("[data-count]").forEach(countUp);
      if (en.target.matches("[data-count]")) countUp(en.target);
    }), { threshold: 0.15, rootMargin: "0px 0px -40px 0px" });
    items.forEach(e => io.observe(e));
  }
  // Show / hide password on the sign-in page.
  document.addEventListener("click", e => {
    const b = e.target.closest && e.target.closest("[data-toggle-password]");
    if (!b) return;
    const input = document.getElementById(b.dataset.togglePassword); if (!input) return;
    const show = input.type === "password"; input.type = show ? "text" : "password";
    b.textContent = show ? "Hide" : "Show";
  });
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", scan); else scan();
  let pending = false;
  new MutationObserver(() => { if (pending) return; pending = true; requestAnimationFrame(() => { pending = false; scan(); }); }).observe(document.documentElement, { childList: true, subtree: true });
})();

/* Loading feedback everywhere:
   - the button that started a long action shows a spinner until the action ends (driven by the server's busy state);
   - clicking a link to another page shows the top loading bar until the new page is on screen. */
(function () {
  var lastBtn = null, lastAt = 0;
  document.addEventListener('click', function (e) {
    var b = e.target.closest && e.target.closest('button, .btn');
    if (b) { lastBtn = b; lastAt = Date.now(); }
    var a = e.target.closest && e.target.closest('a[href]');
    if (a && !e.ctrlKey && !e.metaKey && !e.shiftKey && a.target !== '_blank') {
      var href = a.getAttribute('href') || '';
      if (href.startsWith('/') && !href.startsWith('//') && !a.hasAttribute('download') && href.split('#')[0] !== location.pathname + location.search) {
        document.documentElement.classList.add('nav-loading');
        clearTimeout(window.bide._navT);
        window.bide._navT = setTimeout(function () { document.documentElement.classList.remove('nav-loading'); }, 15000);
      }
    }
  }, true);
  window.bide.busy = function (on) {
    if (on) {
      if (lastBtn && Date.now() - lastAt < 1500 && !lastBtn.classList.contains('btn-loading')) lastBtn.classList.add('btn-loading');
    } else {
      document.querySelectorAll('.btn-loading').forEach(function (x) { x.classList.remove('btn-loading'); });
    }
  };
  function navDone() { document.documentElement.classList.remove('nav-loading'); }
  document.addEventListener('DOMContentLoaded', navDone);
  if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', navDone);
  else document.addEventListener('DOMContentLoaded', function () { if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener('enhancedload', navDone); });
  window.bide.navDone = navDone;
})();

// Drag and drop: Firefox only starts a drag when data is set.
document.addEventListener("dragstart", e => { const t = e.target && e.target.closest && e.target.closest("[data-dnd]"); if (t && e.dataTransfer) { e.dataTransfer.setData("text/plain", "dataforge-step"); e.dataTransfer.effectAllowed = "move"; } });

// Project canvas: lines from each box to what reads it, drawn over the lanes after every render (and on resize).
window.bide.flowLines = function (id) {
  const root = document.getElementById(id); if (!root) return;
  const svg = root.querySelector("svg.pf-lines"), path = svg && svg.querySelector(":scope > path"); if (!path) return;
  let edges = []; try { edges = JSON.parse(root.dataset.edges || "[]"); } catch { }
  svg.setAttribute("width", root.scrollWidth); svg.setAttribute("height", root.scrollHeight);
  const rb = root.getBoundingClientRect(); let d = "";
  for (const e of edges) {
    const a = root.querySelector('[data-node="' + e[0] + '"]'), b = root.querySelector('[data-node="' + e[1] + '"]'); if (!a || !b) continue;
    const ra = a.getBoundingClientRect(), rbb = b.getBoundingClientRect();
    const fwd = rbb.left >= ra.right - 4;
    const x1 = (fwd ? ra.right : ra.left) - rb.left + root.scrollLeft, y1 = ra.top + ra.height / 2 - rb.top + root.scrollTop;
    const x2 = (fwd ? rbb.left : rbb.right) - rb.left + root.scrollLeft, y2 = rbb.top + rbb.height / 2 - rb.top + root.scrollTop;
    const dx = Math.max(36, Math.abs(x2 - x1) / 2) * (fwd ? 1 : -1);
    d += "M" + x1 + "," + y1 + " C" + (x1 + dx) + "," + y1 + " " + (x2 - dx) + "," + y2 + " " + x2 + "," + y2 + " ";
  }
  path.setAttribute("d", d);
};
window.addEventListener("resize", function () { document.querySelectorAll(".pf-canvas").forEach(function (c) { window.bide.flowLines(c.id); }); });

// Ctrl+K / Cmd+K opens the command palette (its button lives in the top bar); "/" does too outside a text field.
document.addEventListener("keydown", function (e) {
  const tag = (e.target && e.target.tagName) || "";
  const typing = tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT" || (e.target && e.target.isContentEditable);
  if (((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") || (e.key === "/" && !typing)) {
    const b = document.querySelector(".pal-btn"); if (b) { e.preventDefault(); b.click(); }
  }
});
// Top-bar dropdowns (Admin, language) close when something else is clicked or chosen.
document.addEventListener("click", function (e) {
  document.querySelectorAll("details.admin-menu[open], details.lang-switch[open]").forEach(function (d) {
    if (!d.contains(e.target) || e.target.closest("a")) d.removeAttribute("open");
  });
});
