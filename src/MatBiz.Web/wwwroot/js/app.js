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

  // ---- the toolbar of a text with simple formatting (article descriptions): <div data-md-toolbar data-md-for="textarea id"> with buttons data-md="bold|italic|
  // heading|list|preview" and a [data-md-preview] beside the textarea. The formatting is the one the server renders (## heading, - list, **bold**, *italic*);
  // the preview draws it the same way, from text only (no markup of the text gets through). Ctrl+B and Ctrl+I work in the textarea. ---------------------------
  var mdArea = function (bar) { return document.getElementById(bar.getAttribute('data-md-for')); };

  var mdWrap = function (area, mark) {
    var start = area.selectionStart, end = area.selectionEnd, text = area.value;
    var chosen = text.slice(start, end) || (mark === '**' ? 'fett' : 'kursiv');
    area.setRangeText(mark + chosen + mark, start, end, 'end');
    area.setSelectionRange(start + mark.length, start + mark.length + chosen.length);
  };

  var mdLines = function (area, prefix) {
    var text = area.value, start = text.lastIndexOf('\n', area.selectionStart - 1) + 1, end = text.indexOf('\n', area.selectionEnd);
    if (end < 0) { end = text.length; }
    var lines = text.slice(start, end).split('\n');
    var all = lines.every(function (l) { return l.indexOf(prefix) === 0; });
    var changed = lines.map(function (l) { return all ? l.slice(prefix.length) : (l.indexOf(prefix) === 0 ? l : prefix + l); }).join('\n');
    area.setRangeText(changed, start, end, 'select');
  };

  var mdInline = function (text) {
    var div = document.createElement('div');
    div.textContent = text;
    return div.innerHTML.replace(/\*\*(.+?)\*\*/g, '<strong>$1</strong>').replace(/(^|[^*\w])\*(?!\s)(.+?)(?<!\s)\*(?![*\w])/g, '$1<em>$2</em>');
  };

  var mdRender = function (text) {
    var out = [];
    text.replace(/\r\n/g, '\n').split(/\n{2,}/).forEach(function (block) {
      var list = false;
      block.split('\n').forEach(function (line) {
        if (line.indexOf('- ') === 0) {
          if (!list) { out.push('<ul>'); list = true; }
          out.push('<li>' + mdInline(line.slice(2)) + '</li>');
          return;
        }
        if (list) { out.push('</ul>'); list = false; }
        if (line.indexOf('## ') === 0) { out.push('<h3>' + mdInline(line.slice(3)) + '</h3>'); }
        else if (line.trim()) { out.push('<p>' + mdInline(line) + '</p>'); }
      });
      if (list) { out.push('</ul>'); }
    });
    return out.join('');
  };

  var mdAct = function (bar, action) {
    var area = mdArea(bar);
    if (!area) { return; }
    if (action === 'preview') {
      var preview = bar.parentNode.querySelector('[data-md-preview]');
      var button = bar.querySelector('[data-md="preview"]');
      var show = preview.hidden;
      if (show) { preview.innerHTML = mdRender(area.value) || '<p class="mat-hint">Noch kein Text.</p>'; }
      preview.hidden = !show;
      area.hidden = show;
      button.setAttribute('aria-pressed', show ? 'true' : 'false');
      button.textContent = show ? 'Bearbeiten' : 'Vorschau';
      return;
    }
    if (area.hidden) { return; }
    area.focus();
    if (action === 'bold') { mdWrap(area, '**'); }
    else if (action === 'italic') { mdWrap(area, '*'); }
    else if (action === 'heading') { mdLines(area, '## '); }
    else if (action === 'list') { mdLines(area, '- '); }
    area.dispatchEvent(new Event('input', { bubbles: true }));
  };

  document.addEventListener('click', function (event) {
    var button = event.target.closest && event.target.closest('[data-md-toolbar] [data-md]');
    if (button) { event.preventDefault(); mdAct(button.closest('[data-md-toolbar]'), button.getAttribute('data-md')); }
  });

  document.addEventListener('keydown', function (event) {
    if (!(event.ctrlKey || event.metaKey) || event.altKey || event.target.tagName !== 'TEXTAREA') { return; }
    var bar = document.querySelector('[data-md-toolbar][data-md-for="' + event.target.id + '"]');
    var key = event.key.toLowerCase();
    if (bar && (key === 'b' || key === 'i')) { event.preventDefault(); mdAct(bar, key === 'b' ? 'bold' : 'italic'); }
  });

  // ---- "Weiteres Merkmal": shows the next hidden row of the attribute editor of an article ([data-mb-options] with [data-mb-option] rows) --------------
  document.addEventListener('click', function (event) {
    var add = event.target.closest && event.target.closest('[data-mb-option-add]');
    if (!add) { return; }
    var list = add.closest('.mat-card').querySelector('[data-mb-options]');
    var next = list && list.querySelector('[data-mb-option][hidden]');
    if (next) { next.hidden = false; var field = next.querySelector('input'); if (field) { field.focus(); } }
    if (!list || !list.querySelector('[data-mb-option][hidden]')) { add.hidden = true; }
  });
})();
