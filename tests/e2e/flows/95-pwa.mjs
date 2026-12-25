// MatBiz as an installable app (K-23): the manifest and the worker load, the worker takes over, a list that was open comes back without a
// connection as a marked copy, a page that was never open shows /Offline, a form is not sent without a connection, and after switching the
// company and after signing out no kept page is left. All of it in a browser of its own (the administrator signs in there and out again),
// so the page of the other flows keeps its session; the worker of that page is the same one, it only passes everything through.
// The pictures of /Offline and of the marked copy at 390 px, light and dark, go to tests/e2e/artifacts (pwa-*.png).
import { shot as picture } from '../lib.mjs';

/** The README pictures of this flow (shots.mjs): the offline page on a phone, light and dark. */
export const shots = [
  { name: 'pwa-offline-phone', path: '/Offline', width: 390 },
  { name: 'pwa-offline-phone-dark', path: '/Offline', width: 390, dark: true },
];

/** Below 900 px the menu is a drawer: opens it through the burger; nothing on a wide screen. */
async function openMenu(page, view) {
  if (view.width >= 900) {
    return;
  }

  await page.click('.mat-burger');
  await page.waitForSelector('.mat-app.is-nav-open .mat-nav', { state: 'visible' });
  await page.waitForTimeout(400);
}

/** The addresses (path and query) of the pages the worker keeps. */
async function kept(page) {
  return page.evaluate(async () => {
    if (!(await caches.has('mbz-pages'))) {
      return [];
    }

    const cache = await caches.open('mbz-pages');
    return (await cache.keys()).map(r => { const u = new URL(r.url); return u.pathname + u.search; });
  });
}

/** Waits until the worker has kept the page at path. */
async function waitKept(page, path) {
  for (let i = 0; i < 50; i++) {
    if ((await kept(page)).includes(path)) {
      return true;
    }

    await page.waitForTimeout(100);
  }

  return false;
}

/** Waits until no page is kept (pwa.js clears them a moment after the page loaded). */
async function waitNoneKept(page, paths) {
  for (let i = 0; i < 50; i++) {
    const now = await kept(page);
    if (!paths.some(p => now.includes(p))) {
      return true;
    }

    await page.waitForTimeout(100);
  }

  return false;
}

/**
 * Goes offline the way a phone does: the browser has no network and says so. It says by itself when the network is back: a second event of the
 * flow would load the page twice, and the first of the two loads, broken off, ends a waitForURL at once.
 */
async function offline(context, page, on) {
  await context.setOffline(on);
  if (on) {
    await page.evaluate(() => window.dispatchEvent(new Event('offline'))).catch(() => {});
  }
}

export default async function pwa({ page, base, view, account, check, noOverflow }) {
  // the manifest and the worker
  const manifest = await page.request.get(base + '/manifest.webmanifest');
  check(manifest.ok() && (manifest.headers()['content-type'] || '').startsWith('application/manifest+json'), 'the manifest is served as application/manifest+json');
  const data = manifest.ok() ? await manifest.json() : {};
  check(data.display === 'standalone' && data.start_url === '/?source=pwa' && data.icons?.length >= 4, 'the manifest names the app, its start and its icons');
  for (const icon of data.icons || []) {
    check((await page.request.get(base + icon.src)).ok(), `${icon.src} loads`);
  }

  const worker = await page.request.get(base + '/sw.js');
  check(worker.ok() && (worker.headers()['cache-control'] || '').includes('no-cache'), 'the worker is served and never cached by the browser');

  const browser = page.context().browser();
  const context = await browser.newContext({
    viewport: { width: view.width, height: view.height },
    isMobile: view.isMobile,
    hasTouch: view.isMobile,
    colorScheme: view.colorScheme,
    locale: 'de-DE',
    timezoneId: 'Europe/Berlin',
    serviceWorkers: 'allow',
  });
  const own = await context.newPage();
  const policy = [];
  own.on('console', m => { if (/Content.Security.Policy/i.test(m.text())) { policy.push(m.text()); } });

  try {
    // sign in, the worker takes over
    await own.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
    await own.fill('#login-form input[name="Email"]', account.email);
    await own.fill('#login-form input[name="Password"]', account.password);
    await Promise.all([own.waitForNavigation({ waitUntil: 'networkidle' }), own.click('#login-form button[type="submit"]')]);
    check(!new URL(own.url()).pathname.startsWith('/Account/Login'), `the administrator signs in (${own.url()})`);

    const version = await own.getAttribute('html', 'data-sw');
    check(!!version, `the page names the worker's version (${version})`);
    const active = await own.evaluate(async () => { const r = await navigator.serviceWorker.ready; return r.active?.scriptURL || null; });
    check(!!active && active.includes('/sw.js?v=' + encodeURIComponent(version)), `the worker is active (${active})`);
    await own.reload({ waitUntil: 'networkidle' });
    check(await own.evaluate(() => !!navigator.serviceWorker.controller), 'the worker controls the page');

    // a list that was open is kept
    await own.goto(base + '/sample', { waitUntil: 'networkidle' });
    check(await waitKept(own, '/sample'), 'the list /sample is kept');
    check(!(await kept(own)).some(p => p.startsWith('/Account') || p.startsWith('/api')), 'nothing of /Account or /api is kept');

    // without a connection: the banner, the list as a marked copy
    await offline(context, own, true);
    check(await own.isVisible('[data-offline-banner]'), 'the page says that there is no connection');
    await own.goto(base + '/sample').catch(() => {});
    await own.waitForLoadState('domcontentloaded');
    check((await own.getAttribute('html', 'data-offline-copy')) !== null, 'the list comes back as a marked copy');
    check(await own.isVisible('[data-offline-banner]'), 'the copy shows the banner');
    check(/Kopie vom \d\d\.\d\d\.\d{4}/.test((await own.textContent('[data-offline-text]')) || ''), 'the banner says from when the copy is');
    check(await own.locator('main table, main .mat-table-wrap, main .mat-empty').count() > 0, 'the copy shows the list');
    check(await noOverflow(own), `the copy fits ${view.width} px`);
    if (view.width === 390) {
      await picture(own, 'pwa-copy-' + view.colorScheme);
      await own.emulateMedia({ colorScheme: view.colorScheme === 'dark' ? 'light' : 'dark' });
      await picture(own, 'pwa-copy-' + (view.colorScheme === 'dark' ? 'light' : 'dark'));
      await own.emulateMedia({ colorScheme: view.colorScheme });
    }

    // a page that was never open: the offline page
    await own.goto(base + '/Settings/Users?never=' + Date.now()).catch(() => {});
    await own.waitForLoadState('domcontentloaded');
    check(await own.locator('[data-offline-page]').count() === 1, 'a page that was never open shows /Offline');
    check(await noOverflow(own), `/Offline fits ${view.width} px`);
    if (view.width === 390) {
      await own.waitForTimeout(300);
      await picture(own, 'pwa-offline-' + view.colorScheme);
      await own.emulateMedia({ colorScheme: view.colorScheme === 'dark' ? 'light' : 'dark' });
      await picture(own, 'pwa-offline-' + (view.colorScheme === 'dark' ? 'light' : 'dark'));
      await own.emulateMedia({ colorScheme: view.colorScheme });
    }

    // a form is not sent without a connection: the page and the input stay
    await offline(context, own, false);
    await own.goto(base + '/sample/Edit', { waitUntil: 'networkidle' });
    await offline(context, own, true);
    await own.fill('main form input[name="Title"]', 'Ohne Netz');
    let left = false;
    const away = () => { left = true; };
    own.on('framenavigated', away);
    await own.click('main form button[type="submit"]:not([formaction])');
    await own.waitForTimeout(800);
    own.off('framenavigated', away);
    check(!left && new URL(own.url()).pathname === '/sample/Edit', 'the form is not sent without a connection');
    check(await own.inputValue('main form input[name="Title"]') === 'Ohne Netz', 'what was typed stays');
    check(((await own.locator('.mat-toast').allInnerTexts()).join(' ')).includes('nichts gespeichert'), 'a message says that nothing was saved');
    await offline(context, own, false);

    // switching the company clears the kept pages (the copy of another company's list must not appear)
    await own.goto(base + '/sample', { waitUntil: 'networkidle' });
    check(await waitKept(own, '/sample'), 'the list is kept before the switch');
    await own.goto(base + '/', { waitUntil: 'networkidle' });
    await openMenu(own, view);
    if (check(await own.locator('#company-switch').count() === 1, 'the administrator has a company to switch to')) {
      const other = await own.locator('#company-menu button[role="menuitemradio"][aria-checked="false"]').first();
      const back = await own.locator('#company-menu button[role="menuitemradio"][aria-checked="true"]').first().getAttribute('data-company');
      await own.click('#company-switch');
      await own.waitForSelector('#company-menu', { state: 'visible' });
      await Promise.all([own.waitForNavigation({ waitUntil: 'networkidle' }), other.click()]);
      check(await waitNoneKept(own, ['/sample', '/sample/Edit']), 'after the switch no page of the other company is kept');

      await openMenu(own, view);
      await own.click('#company-switch');
      await own.waitForSelector('#company-menu', { state: 'visible' });
      await Promise.all([own.waitForNavigation({ waitUntil: 'networkidle' }), own.click(`#company-menu button[data-company="${back}"]`)]);
    }

    // a link of the desktop client into a company (/Company/Open): the kept pages go only when the server switched
    await own.goto(base + '/sample', { waitUntil: 'networkidle' });
    check(await waitKept(own, '/sample'), 'the list is kept before the link');
    const here = await own.locator('#company-menu button[aria-checked="true"]').evaluate(b => b.form.elements.Id.value);
    const link = id => `${base}/Company/Open/${id}?returnUrl=${encodeURIComponent('/Search')}`;
    // in a tab of its own: the answer has no body, the browser draws its own page for it
    const wrong = await context.newPage();
    const answer = wrong.waitForResponse(r => r.url().includes('/Company/Open/'));
    await wrong.goto(link('11111111-2222-4333-8444-555555555555')).catch(() => {});
    const status = (await answer).status();
    await wrong.close();
    check(status === 404, `a company that is not there answers 404 (${status})`);
    check((await kept(own)).includes('/sample'), 'and the kept pages stay');
    await offline(context, own, true);
    await own.goto(link(here)).catch(() => {});
    await own.waitForLoadState('domcontentloaded').catch(() => {});
    check(await own.locator('[data-offline-page]').count() === 1, 'a link into a company shows /Offline without a connection');
    check((await kept(own)).includes('/sample'), 'and the kept pages stay then too');
    await offline(context, own, false); // the page asks again by itself: the link leads on now
    const broken = await own.waitForURL('**/Search', { timeout: 15000 }).then(() => '', e => ', ' + e.message.split('\n')[0]);
    check(new URL(own.url()).pathname === '/Search', `the link leads to its page (${own.url()}${broken})`);
    check(await waitNoneKept(own, ['/sample']), 'after the link no page from before is kept');

    // signing out clears the kept pages; without a connection the list is gone
    await own.goto(base + '/sample', { waitUntil: 'networkidle' });
    check(await waitKept(own, '/sample'), 'the list is kept before signing out');
    await own.goto(base + '/', { waitUntil: 'networkidle' });
    await openMenu(own, view);
    await own.click('#user-button');
    await own.waitForSelector('#user-menu', { state: 'visible' });
    await Promise.all([own.waitForNavigation({ waitUntil: 'networkidle' }), own.click('#shell-logout button[type="submit"]')]);
    check(new URL(own.url()).pathname === '/Account/Login', `signing out ends on the sign-in (${own.url()})`);
    check(await waitNoneKept(own, ['/sample', '/', '/sample/Edit']) && (await kept(own)).length === 0, 'after signing out no page is kept');
    await offline(context, own, true);
    await own.goto(base + '/sample').catch(() => {});
    await own.waitForLoadState('domcontentloaded');
    check(await own.locator('[data-offline-page]').count() === 1 && (await own.getAttribute('html', 'data-offline-copy')) === null,
      'after signing out the list is not readable without a connection');
    await offline(context, own, false);

    check(policy.length === 0, `no message of the content security policy${policy.length ? ' (' + policy.slice(0, 3).join(' | ') + ')' : ''}`);
  } finally {
    await context.close();
  }
}
