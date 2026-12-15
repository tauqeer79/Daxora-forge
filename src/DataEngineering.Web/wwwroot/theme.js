// Applies the chosen theme before the page paints (no white flash): "light", "dark", or the system setting.
(function () {
  var KEY = "df-theme";
  function read() { try { return localStorage.getItem(KEY) || "system"; } catch (e) { return "system"; } }
  function effective(choice) {
    if (choice === "light" || choice === "dark") return choice;
    return window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
  }
  function apply(choice) {
    var root = document.documentElement;
    root.setAttribute("data-theme", effective(choice));
    root.setAttribute("data-theme-choice", choice);
  }
  apply(read());
  if (window.matchMedia) {
    var mq = window.matchMedia("(prefers-color-scheme: dark)");
    var onChange = function () { if (read() === "system") apply("system"); };
    if (mq.addEventListener) mq.addEventListener("change", onChange); else if (mq.addListener) mq.addListener(onChange);
  }
  window.dfTheme = {
    choice: read,
    isDark: function () { return document.documentElement.getAttribute("data-theme") === "dark"; },
    next: function () {
      var order = ["system", "light", "dark"];
      var c = order[(order.indexOf(read()) + 1) % order.length];
      try { localStorage.setItem(KEY, c); } catch (e) { }
      apply(c);
      return c;
    },
  };
})();
