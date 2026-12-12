// The README screenshots of MatBiz (docs/images), against the demo stack of seed-*.js. 1360×900 at 2×, phone 390×844 at 2×.
//   node screens.js [outDir] [name ...]
const fs = require('fs');
const path = require('path');
const { base, launch, signIn, submit, stateDir } = require('./lib');

const out = process.argv[2] || path.join(stateDir, 'shots');
const only = process.argv.slice(3);
fs.mkdirSync(out, { recursive: true });
const ids = JSON.parse(fs.readFileSync(path.join(stateDir, 'ids.json'), 'utf8'));

(async () => {
  const browser = await launch();
  const desk = await browser.newContext({ viewport: { width: 1360, height: 900 }, deviceScaleFactor: 2, locale: 'de-DE', timezoneId: 'Europe/Berlin' });
  const page = await desk.newPage();
  await signIn(page);
  const state = await desk.storageState();
  const phone = await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, isMobile: true, hasTouch: true, locale: 'de-DE', timezoneId: 'Europe/Berlin', storageState: state });
  const ppage = await phone.newPage();
  const errors = [];
  for (const p of [page, ppage]) p.on('pageerror', e => errors.push(String(e)));

  async function settle(p) {
    await p.waitForLoadState('networkidle');
    await p.evaluate(() => document.fonts.ready);
    await p.mouse.move(0, 0).catch(() => {});
    await p.waitForTimeout(400);
  }

  async function shot(name, url, opts = {}) {
    if (only.length && !only.includes(name)) return;
    const p = opts.page || (opts.phone ? ppage : page);
    await p.emulateMedia({ colorScheme: opts.dark ? 'dark' : 'light' });
    if (url) await p.goto(base + url, { waitUntil: 'networkidle' });
    await settle(p);
    if (opts.before) await opts.before(p);
    await settle(p);
    const look = await p.evaluate(() => document.documentElement.dataset.look);
    if (!opts.anyLook && look !== 'airy') throw new Error(`${name}: data-look is ${look}`);
    await p.screenshot({ path: path.join(out, name + '.png'), fullPage: !!opts.fullPage, caret: 'initial', animations: 'disabled' });
    console.log('shot', name, p.url().replace(base, ''), 'look=' + look);
  }

  const scrollTo = text => async p => {
    await p.evaluate(t => {
      const h = [...document.querySelectorAll('main h2, main h3, main .mat-card__title, main legend')].find(e => e.textContent.trim().startsWith(t));
      if (!h) throw new Error('no heading ' + t);
      const box = h.closest('section, .mat-card, fieldset') || h;
      const scroller = document.querySelector('.mat-app__main, main') ;
      box.scrollIntoView({ block: 'start' });
      window.scrollBy(0, -16);
      if (scroller && scroller.scrollTop) scroller.scrollTop -= 16;
    }, text);
  };

  const td = ids.td;
  const nl = ids.ids['Nordlicht Logistik GmbH'];
  const sabine = ids.ids['Sabine Krüger'];
  await shot('dashboard', '/');
  await shot('channels', '/channels');
  await shot('product-edit', `/products/Edit?id=${td}`);
  await shot('channel-product', `/channels/Product?id=${td}`);
  await shot('phone-product', `/products/Edit?id=${td}`, { phone: true });
  await shot('sales-order', `/sales/Details?id=${ids.orders.bb}`);
  await shot('invoices', '/invoicing');
  await shot('invoice', `/invoicing/Details?id=${ids.i2}`);
  await shot('invoice-print', `/invoicing/Print?id=${ids.i2}`, { anyLook: true });
  await shot('customers', '/crm/Customers');
  await shot('customer', `/crm/Customers/Details?id=${nl}`);
  await shot('customer-history', `/crm/Customers/Details?id=${nl}&tab=history`);
  await shot('customer-contacts', `/crm/Customers/Details?id=${nl}&tab=contacts`);
  await shot('person', `/crm/Persons/Details?id=${sabine}`);
  await shot('admin-fields', '/Admin/Fields?type=crm.customer');
  await shot('admin-lookups', '/Admin/Lookups?list=crm.industry');
  await shot('product-gallery', `/products/Details?id=${td}`);
  await shot('product-variants', `/products/Edit?id=${ids.foil}`, { before: scrollTo('Varianten') });
  await shot('purchasing', '/purchasing');
  await shot('products', '/products');
  await shot('stock', '/stock');
  await shot('reporting', '/reporting');
  await shot('admin-modules', '/Admin/Modules');
  await shot('admin-permissions', '/Admin/Permissions');
  await shot('admin-events', '/Admin/Events');
  await shot('admin-plugin', '/Admin/Plugins/Details?id=sample-hello');
  await shot('admin-settings', '/Admin/Modules/Settings?id=channels');
  await shot('admin-backup', '/Admin/Backup/Plans');
  await shot('dashboard-dark', '/', { dark: true });
  await shot('sales-order-dark', `/sales/Details?id=${ids.orders.bb}`, { dark: true });
  await shot('switcher', '/', {
    before: async p => {
      await p.locator('[data-menu-toggle="nav-switch-menu"], [aria-controls="nav-switch-menu"]').first().click();
      await p.waitForTimeout(300);
      const tenant = p.locator('#nav-switch-menu button[data-nav-group]').first();
      if (await tenant.count()) { await tenant.click(); await p.waitForTimeout(300); }
    },
  });
  await shot('phone-dashboard', '/', { phone: true });
  await shot('phone-menu', '/', { phone: true, before: async p => { await p.locator('button[data-nav-toggle]').first().click(); await p.waitForTimeout(500); } });

  // a share link of the customer card, opened without an account
  if (!only.length || only.includes('share')) {
    await page.goto(`${base}/Shares/Create?type=crm.customer&id=${nl}`, { waitUntil: 'networkidle' });
    await submit(page, 'main form button[type=submit]');
    const link = (await page.locator('#share-link').textContent()).trim();
    if (!link) throw new Error('no share link on ' + page.url());
    const anon = await browser.newContext({ viewport: { width: 1360, height: 900 }, deviceScaleFactor: 2, locale: 'de-DE' });
    const ap = await anon.newPage();
    await shot('share', link.startsWith('http') ? link.replace(base, '') : link, { page: ap });
    await anon.close();
  }
  if (!only.length || only.includes('login')) {
    const anon = await browser.newContext({ viewport: { width: 1360, height: 900 }, deviceScaleFactor: 2, locale: 'de-DE' });
    await shot('login', '/Account/Login', { page: await anon.newPage() });
    await anon.close();
  }

  console.log(errors.length ? 'PAGE ERRORS:\n' + errors.join('\n') : 'no page errors');
  await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
