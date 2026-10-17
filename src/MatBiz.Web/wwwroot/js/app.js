/* MatBiz: the behaviour of the app itself. MatUi (wwwroot/ui/matui.js) does menus, dialogs, tabs, validation, pickers, toasts and copy buttons; this file adds only
   what is specific to MatBiz. Everything is wired by data attributes, so server-rendered and dynamically added markup behave the same. No inline scripts or styles
   anywhere (CSP default-src 'self'). */
(function () {
  'use strict';

  // ---- a select that applies at once: <select data-mb-autosubmit> sends its form when it changes (the tenant switcher of a page, a filter) --------------------
  document.addEventListener('change', function (event) {
    var el = event.target;
    if (el && el.matches && el.matches('[data-mb-autosubmit]') && el.form) {
      if (typeof el.form.requestSubmit === 'function') { el.form.requestSubmit(); } else { el.form.submit(); }
    }
  });

  // ---- the restart of the application (plugins): after the request the page waits until the site answers again, then reloads ---------------------------
  var waiting = document.querySelector('[data-mb-wait-restart]');
  if (waiting) {
    var tries = 0;
    var poll = function () {
      tries++;
      fetch('/api/health', { cache: 'no-store' }).then(function (response) {
        if (response.ok) { window.location.href = waiting.getAttribute('data-mb-wait-restart') || '/'; return; }
        throw new Error('not yet');
      }).catch(function () { if (tries < 90) { setTimeout(poll, 2000); } });
    };
    setTimeout(poll, 3000);
  }
})();
