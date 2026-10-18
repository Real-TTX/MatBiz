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

  // ---- a reference field (custom fields): <input data-mb-record-picker="crm.customer" data-mb-record-target="hidden-id" list="…"> suggests records of that
  //      kind from /api/v1/platform/records while typing; choosing one puts its id into the hidden field, changing the text afterwards takes it out again --------
  var pickerTimers = new WeakMap();
  var pickerHits = new WeakMap();
  document.addEventListener('input', function (event) {
    var el = event.target;
    if (!el || !el.matches || !el.matches('[data-mb-record-picker]')) { return; }
    var hidden = document.getElementById(el.getAttribute('data-mb-record-target'));
    var list = document.getElementById(el.getAttribute('list'));
    var hits = pickerHits.get(el) || [];
    var chosen = hits.filter(function (h) { return h.label === el.value; })[0];
    if (hidden) { hidden.value = chosen ? String(chosen.id) : ''; }
    if (chosen || el.value.trim().length < 2 || !list) { return; }
    clearTimeout(pickerTimers.get(el));
    pickerTimers.set(el, setTimeout(function () {
      var url = '/api/v1/platform/records?type=' + encodeURIComponent(el.getAttribute('data-mb-record-picker')) + '&q=' + encodeURIComponent(el.value.trim());
      fetch(url, { credentials: 'same-origin', headers: { Accept: 'application/json' } })
        .then(function (r) { return r.ok ? r.json() : []; })
        .then(function (found) {
          pickerHits.set(el, found);
          list.textContent = '';
          found.forEach(function (h) {
            var option = document.createElement('option');
            option.value = h.label;
            if (h.detail) { option.label = h.detail; }
            list.appendChild(option);
          });
        })
        .catch(function () { /* no suggestions */ });
    }, 250));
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
