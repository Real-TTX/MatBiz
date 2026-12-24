/* MatBiz as an installable app (K-23), on every page of the host's layouts (a static file: the content security policy forbids inline script).
   - Registers the service worker sw.js with the version of the build (data-sw on <html>: <build>-<hash of MatUi's sprite>).
   - Clears the kept pages (they hold the data of one person in one company): on the sign-in page (data-clear-kept on <html>), before
     signing out (POST /Account/Logout) and before switching the company (POST /Company/Switch, POST /Company/Resume).
   - Without a connection: the banner "Keine Verbindung" of the frame, a kept copy says from when it is, the page reloads when the connection
     is back, and a form is not sent (nothing would be saved; the page and what was typed stay).
   Its words come from the text catalogue as attributes of <html> (data-net-*, ShellRoot). */
(function () {
  'use strict';

  var doc = document;
  var root = doc.documentElement;
  var sw = navigator.serviceWorker;
  var PAGES = 'mbz-pages';

  function $(selector) { return doc.querySelector(selector); }
  function word(name) { return root.getAttribute('data-net-' + name) || ''; }
  function toast(message, tone) {
    if (message && window.MatUi && typeof window.MatUi.toast === 'function') { window.MatUi.toast(message, { tone: tone }); }
  }
  function format(text) {
    var values = Array.prototype.slice.call(arguments, 1);
    return text.replace(/\{(\d+)\}/g, function (all, i) { return values[i] !== undefined ? values[i] : all; });
  }

  // ------------------------------------------------------------------------------------------------ the worker

  if (sw && root.getAttribute('data-sw')) {
    var register = function () {
      sw.register('/sw.js?v=' + encodeURIComponent(root.getAttribute('data-sw')), { scope: '/' }).catch(function () { /* MatBiz works without it */ });
    };
    if (doc.readyState === 'complete') { register(); } else { window.addEventListener('load', register); }
  }

  // ------------------------------------------------------------------------------------------------ the kept pages

  /** Removes every kept page, in the worker and here; resolves when both are done (or after 1.5 s at the latest). */
  function clearKeptPages() {
    var work = [];
    if (window.caches) { work.push(caches.delete(PAGES).catch(function () { })); }
    if (sw && sw.controller) {
      work.push(new Promise(function (resolve) {
        var done = function (e) { if (e.data && e.data.type === 'pages-cleared') { sw.removeEventListener('message', done); resolve(); } };
        sw.addEventListener('message', done);
        sw.controller.postMessage({ type: 'clear-pages' });
      }));
    }
    var all = Promise.all(work);
    var late = new Promise(function (resolve) { setTimeout(resolve, 1500); });
    return Promise.race([all, late]);
  }
  window.MatBizPwa = { clearKeptPages: clearKeptPages };

  if (root.hasAttribute('data-clear-kept')) { clearKeptPages(); }

  /** Forms after which the kept pages belong to somebody else: signing out, another company. */
  function changesWhoseData(form) {
    var path;
    // the attribute: a field named "action" (the actions of a document) hides form.action
    try { path = new URL(form.getAttribute('action') || location.href, location.href).pathname.toLowerCase(); } catch (e) { return false; }
    return path === '/account/logout' || path === '/company/switch' || path === '/company/resume';
  }

  // ------------------------------------------------------------------------------------------------ without a connection

  var banner = $('[data-offline-banner]');
  var copyFrom = root.getAttribute('data-offline-copy');
  var retryTimer = null;
  var retryDelay = 3000;

  function setOffline(offline) {
    root.classList.toggle('is-offline', offline);
    if (banner) { banner.hidden = !offline && copyFrom === null; }
  }

  function ping() {
    return fetch('/api/health', { cache: 'no-store', credentials: 'same-origin' }).then(function (r) { return r.status < 500; }).catch(function () { return false; });
  }

  function back() {
    clearTimeout(retryTimer);
    retryDelay = 3000;
    setOffline(false);
    // a copy (or the offline page) is replaced by the real page: nothing stale stays on the screen
    if (copyFrom !== null || $('[data-offline-page]')) { location.reload(); return; }
    toast(word('back'), 'success');
  }

  function scheduleRetry() {
    clearTimeout(retryTimer);
    retryTimer = setTimeout(function () {
      ping().then(function (ok) {
        if (ok) { back(); } else { retryDelay = Math.min(retryDelay * 2, 60000); scheduleRetry(); }
      });
    }, retryDelay);
  }

  function reconnectNow(button) {
    var status = $('[data-offline-status]');
    if (button) { button.disabled = true; }
    if (status) { status.textContent = word('connecting'); }
    ping().then(function (ok) {
      if (button) { button.disabled = false; }
      if (ok) { back(); return; }
      if (status) { status.textContent = word('still'); }
      toast(word('still'), 'warning');
      scheduleRetry();
    });
  }

  window.addEventListener('offline', function () { setOffline(true); scheduleRetry(); });
  window.addEventListener('online', function () { ping().then(function (ok) { if (ok) { back(); } else { scheduleRetry(); } }); });
  doc.addEventListener('click', function (e) {
    var button = e.target && e.target.closest ? e.target.closest('[data-reconnect]') : null;
    if (button) { e.preventDefault(); reconnectNow(button); }
  });

  if (copyFrom !== null) {
    var text = $('[data-offline-text]');
    var when = copyFrom ? new Date(copyFrom) : null;
    if (text && when && !isNaN(when.getTime())) {
      var lang = root.getAttribute('lang') || undefined;
      text.textContent = format(word('copy'),
        when.toLocaleDateString(lang, { day: '2-digit', month: '2-digit', year: 'numeric' }),
        when.toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' }));
    }
    setOffline(true);
    scheduleRetry();
  } else if (!navigator.onLine) {
    setOffline(true);
    scheduleRetry();
  }
  if ($('[data-offline-page]')) { scheduleRetry(); }

  // ------------------------------------------------------------------------------------------------ forms

  doc.addEventListener('submit', function (e) {
    var form = e.target;
    // a form MatUi holds back (a field to fix, a question first) is not sent anyway; its confirmed send comes here again
    if (e.defaultPrevented || !form || (form.getAttribute('method') || form.method || '').toLowerCase() !== 'post') { return; }

    // without a connection a form would end in the browser's error page and lose what was typed: keep the page, say that nothing was saved
    if (!navigator.onLine || root.classList.contains('is-offline') || copyFrom !== null) {
      e.preventDefault();
      e.stopImmediatePropagation();
      toast(word('not-saved'), 'warning');
      scheduleRetry();
      return;
    }

    // signing out or another company: the kept pages go first, then the form is sent
    if (changesWhoseData(form) && sw && window.caches) {
      e.preventDefault();
      clearKeptPages().then(function () { HTMLFormElement.prototype.submit.call(form); });
    }
  }, true);
})();
