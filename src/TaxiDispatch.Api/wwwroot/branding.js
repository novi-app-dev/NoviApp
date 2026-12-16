// Customer pages (rate, track): the installation's default colour theme (admin Appearance) as data-theme on <html>.
// The colours are the --page-* variables in each page's <style>. Remembered between visits so the page doesn't flash.
(function () {
  var themes = ["light", "dark", "taxi", "contrast"];
  function apply(t) { if (themes.indexOf(t) >= 0) document.documentElement.setAttribute("data-theme", t); }
  try { apply(localStorage.getItem("taxi.theme.default")); } catch (e) { /* storage blocked */ }
  fetch("/api/branding").then(function (r) { return r.ok ? r.json() : null; }).then(function (b) {
    if (!b) return;
    apply(b.defaultTheme);
    try { localStorage.setItem("taxi.theme.default", b.defaultTheme); } catch (e) { /* storage blocked */ }
  }).catch(function () { /* API down: keep the look */ });
})();
