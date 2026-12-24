/* MatBiz service worker (K-23, a port of MatBill's): makes MatBiz installable and keeps what was read readable without a connection.
   - The files of the interface (MatUi, styles, scripts, pictures, the manifest) come from the cache first: their addresses carry a version
     (?v=), and a new build is a new worker that removes the caches of the old one.
   - Pages (navigations) come from the network first, with a limit of 6 s. A page that loaded normally is kept (at most 60), so without a
     connection the last state of a list stays readable. Such a copy is marked (data-offline-copy on <html>, with the time it was loaded);
     pwa.js says so and reloads it when the connection is back. Without a copy the offline page /Offline explains it.
   - Never from the cache and never kept: anything but GET, the APIs, the sign-in and the account, files, the API contract, the sign-out of
     MatIdentity, this worker, the documents behind a link and the page that shows the links (V-11), every answer that is not an HTML page (PDF, XML, CSV) and every redirect. Writing without a connection does
     not exist: numbers, stock and documents are decided by the server.
   - The kept pages hold the data of one person in one company: pwa.js clears them (message clear-pages) when somebody signs out, on the
     sign-in page and when the company changes; a link that opens another company (/Company/Open) has no page of its own, so this worker
     clears them itself, once the server has answered with the way on. Without a connection nothing changed: they stay, and /Offline says so.
   The version comes from the address the layout registers (sw.js?v=<build>-<hash of the sprite>). */
'use strict';

var VERSION = new URL(self.location.href).searchParams.get('v') || 'dev';
var STATIC_PREFIX = 'mbz-static-';
var STATIC = STATIC_PREFIX + VERSION;
var PAGES = 'mbz-pages';
var OFFLINE = '/Offline';
var MAX_PAGES = 60;
var NETWORK_TIMEOUT = 6000;

/* Paths that are never answered from a cache and never kept (tests/MatBiz.Tests/Pwa/PwaTests.cs reads this list). */
var NEVER = ['/api', '/Account', '/Files', '/openapi', '/signout-backchannel', '/signin-oidc', '/signout-callback-oidc', '/Company', '/Offline', '/sw.js', '/s', '/doc/Dispatch'];

/* The address that opens a page in another company (D-04): the kept pages belong to the company before. */
var OPENS_COMPANY = '/Company/Open';

/* Files of the interface that come from the cache first. */
var STATIC_FOLDERS = ['/_content/MatUi/', '/_content/MatBiz.Web/', '/css/', '/js/', '/img/'];

self.addEventListener('install', function (event) {
  event.waitUntil(
    caches.open(STATIC)
      .then(function (cache) {
        // the offline page with the files it draws itself with (its stylesheets and scripts carry their version), so it looks right without a connection
        return fetch(OFFLINE, { credentials: 'same-origin', cache: 'no-store' }).then(function (response) {
          if (!response.ok) { throw new Error('offline page ' + response.status); }
          return response.clone().text().then(function (html) {
            var files = ['/favicon.svg', '/logo.svg', '/img/icon-192.png', '/manifest.webmanifest'];
            var pattern = /(?:href|src)="(\/[^"\/][^"]*)"/g;
            var match;
            while ((match = pattern.exec(html)) !== null) {
              var file = match[1].replace(/&amp;/g, '&');
              if (isStatic(new URL(file, self.location.origin)) && files.indexOf(file) < 0) { files.push(file); }
            }
            return cache.put(OFFLINE, response).then(function () { return cache.addAll(files); });
          });
        });
      })
      .then(function () { return self.skipWaiting(); })
  );
});

self.addEventListener('activate', function (event) {
  event.waitUntil(
    caches.keys().then(function (keys) {
      return Promise.all(keys.filter(function (k) { return k.indexOf(STATIC_PREFIX) === 0 && k !== STATIC; }).map(function (k) { return caches.delete(k); }));
    }).then(function () { return self.clients.claim(); })
  );
});

self.addEventListener('message', function (event) {
  var data = event.data || {};
  if (data.type === 'clear-pages') {
    event.waitUntil(caches.delete(PAGES).then(function () {
      if (event.source && event.source.postMessage) { event.source.postMessage({ type: 'pages-cleared' }); }
    }));
  }
});

function startsWithSegment(path, prefix) {
  var p = path.toLowerCase();
  var x = prefix.toLowerCase();
  return p === x || p.indexOf(x + '/') === 0 || p.indexOf(x + '?') === 0;
}

function isNever(url) {
  return NEVER.some(function (prefix) { return startsWithSegment(url.pathname, prefix); });
}

function isStatic(url) {
  var p = url.pathname;
  return STATIC_FOLDERS.some(function (folder) { return p.indexOf(folder) === 0; })
    || /\.(svg|woff2)$/i.test(p)
    || p === '/manifest.webmanifest';
}

self.addEventListener('fetch', function (event) {
  var request = event.request;
  if (request.method !== 'GET') { return; }
  var url = new URL(request.url);
  if (url.origin === self.location.origin && request.mode === 'navigate' && startsWithSegment(url.pathname, OPENS_COMPANY)) { openCompany(event); return; }
  if (url.origin !== self.location.origin || isNever(url)) { return; }

  if (isStatic(url)) {
    event.respondWith(caches.open(STATIC).then(function (cache) {
      return cache.match(request).then(function (hit) {
        return hit || fetch(request).then(function (response) {
          if (response.ok && response.type === 'basic') { cache.put(request, response.clone()); }
          return response;
        });
      });
    }));
    return;
  }

  if (request.mode !== 'navigate') { return; }
  event.respondWith(networkFirst(request));
});

function timeout(ms) {
  return new Promise(function (_, reject) { setTimeout(function () { reject(new Error('timeout')); }, ms); });
}

function isPage(response) {
  return response.ok && response.type === 'basic' && !response.redirected
    && (response.headers.get('content-type') || '').toLowerCase().indexOf('text/html') === 0;
}

function networkFirst(request) {
  return Promise.race([fetch(request), timeout(NETWORK_TIMEOUT)]).then(function (response) {
    // keep a page that loaded normally: no redirect (to the sign-in), no error, no file
    if (isPage(response)) {
      var copy = response.clone();
      caches.open(PAGES).then(function (cache) { return cache.put(request, copy).then(function () { return trim(cache); }); });
    }
    return response;
  }).catch(function () {
    return caches.open(PAGES).then(function (cache) { return cache.match(request, { ignoreVary: true }); }).then(function (hit) {
      if (hit) { return markAsCopy(hit); }
      return offlinePage();
    });
  });
}

/* A link into another company: the kept pages go when the server answers with a redirect (it switched); an error page switched nothing. No copy
   stands in for the page asked for, it could be the one of the company before. An answer after the limit still clears the pages. */
function openCompany(event) {
  var answer = fetch(event.request).then(function (response) {
    if (response.type !== 'opaqueredirect' && !response.redirected) { return response; }
    return caches.delete(PAGES).catch(function () { }).then(function () { return response; });
  });
  event.waitUntil(answer.catch(function () { }));
  event.respondWith(Promise.race([answer, timeout(NETWORK_TIMEOUT)]).catch(offlinePage));
}

function offlinePage() {
  return caches.match(OFFLINE).then(function (offline) {
    return offline || new Response('', { status: 503, statusText: 'Offline' });
  });
}

/* The kept page says that it is a copy and from when; pwa.js shows it and reloads when the connection is back. */
function markAsCopy(response) {
  var when = (response.headers.get('date') || '').replace(/["<>&]/g, '');
  var headers = { 'Content-Type': 'text/html; charset=utf-8' };
  // the copy keeps the rules of the page it was: no inline script or style, no frame
  ['Content-Security-Policy', 'X-Content-Type-Options', 'X-Frame-Options', 'Referrer-Policy', 'Permissions-Policy'].forEach(function (name) {
    var value = response.headers.get(name);
    if (value) { headers[name] = value; }
  });
  return response.text().then(function (html) {
    var marked = html.replace('<html ', '<html data-offline-copy="' + when + '" ');
    return new Response(marked, { status: 200, headers: headers });
  });
}

function trim(cache) {
  return cache.keys().then(function (keys) {
    if (keys.length <= MAX_PAGES) { return; }
    return Promise.all(keys.slice(0, keys.length - MAX_PAGES).map(function (k) { return cache.delete(k); }));
  });
}
