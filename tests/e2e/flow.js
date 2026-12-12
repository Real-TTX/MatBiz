// End-to-end checks of a running MatBiz (the dev stack): the reference module, the API with keys and rights, webhooks with their signature,
// share links, switching a module off, TOTP and the plugin life cycle. On Windows Playwright's own headless shell (never Edge/Chrome), elsewhere the installed Edge (playwright-core).
//
//   cd tests/e2e && npm install && node flow.js http://localhost:2501
//
// Environment: MB_USER / MB_PASS (an administrator; default: the one of docs/DEVELOPMENT.md), MB_PLUGIN (the package of the sample plugin,
// default: the newest artifacts/sample-hello-*.zip; scripts/package-plugin.ps1 makes it), MB_HOOK_HOST (how the container reaches this machine,
// default host.docker.internal). Every run creates its own data (names with the time), so it can run again on the same stack.
const { chromium } = require('playwright-core');
const crypto = require('crypto');
const http = require('http');
const path = require('path');
const fs = require('fs');

const base = process.argv[2] || 'http://localhost:2501';
const user = process.env.MB_USER || 'admin@example.com';
const pass = process.env.MB_PASS || 'Start12345';
const artifacts = path.join(__dirname, '..', '..', 'artifacts');
const pluginZip = process.env.MB_PLUGIN || (fs.existsSync(artifacts)
  ? fs.readdirSync(artifacts).filter(f => f.startsWith('sample-hello-')).sort((a, b) => a.localeCompare(b, 'en', { numeric: true })).map(f => path.join(artifacts, f)).pop() || ''
  : '');
const hookHost = process.env.MB_HOOK_HOST || 'host.docker.internal';
const run = Date.now().toString(36);

let failures = 0;
function check(name, ok, detail) {
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${detail ? ' — ' + detail : ''}`);
  if (!ok) { failures++; }
}

// ---- TOTP (RFC 6238), to answer the second factor ----------------------------------------------------------------------------------------
function base32(text) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = 0, value = 0; const out = [];
  for (const c of text.replace(/[^A-Z2-7]/gi, '').toUpperCase()) {
    value = (value << 5) | alphabet.indexOf(c); bits += 5;
    if (bits >= 8) { out.push((value >>> (bits - 8)) & 255); bits -= 8; }
  }
  return Buffer.from(out);
}
function totp(secret, offset = 0) {
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 1000 / 30) + offset));
  const hash = crypto.createHmac('sha1', base32(secret)).update(counter).digest();
  const o = hash[hash.length - 1] & 15;
  return ((hash.readUInt32BE(o) & 0x7fffffff) % 1000000).toString().padStart(6, '0');
}

async function signIn(page, email, password) {
  await page.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
  await page.fill('#Input_Email', email);
  await page.fill('#Input_Password', password);
  await Promise.all([page.waitForLoadState('networkidle'), page.click('form button[type=submit]')]);
}

async function submit(page, selector = 'main form button[type=submit].mat-btn--primary') {
  await Promise.all([page.waitForLoadState('networkidle'), page.locator(selector).first().click()]);
}

async function waitFor(fn, seconds = 30) {
  for (let i = 0; i < seconds * 2; i++) {
    const v = await fn();
    if (v) { return v; }
    await new Promise(r => setTimeout(r, 500));
  }
  return null;
}

(async () => {
  // A receiver for the webhook on this machine.
  const received = [];
  const server = http.createServer((req, res) => {
    let body = '';
    req.on('data', c => { body += c; });
    req.on('end', () => { received.push({ headers: req.headers, body }); res.writeHead(204); res.end(); });
  });
  await new Promise(r => server.listen(2599, '0.0.0.0', r));

  const browser = await chromium.launch({ ...__launchTarget('msedge'), headless: true });
  const context = await browser.newContext({ viewport: { width: 1360, height: 900 } });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push(String(e)));

  await signIn(page, user, pass);
  check('sign-in as administrator', !page.url().includes('/Account/Login'), page.url());

  // A run that stopped half way may have left the CRM switched off.
  await page.goto(base + '/Admin/Modules', { waitUntil: 'networkidle' });
  if ((await page.locator('form[action*="id=crm"]').textContent()).includes('Einschalten')) {
    await Promise.all([page.waitForNavigation(), page.$eval('form[action*="id=crm"]', f => f.submit())]);
  }

  // ---- CRM: a customer, a contact, a note ------------------------------------------------------------------------------------------------
  const name = `Beispiel AG ${run}`;
  await page.goto(base + '/crm/Customers/Edit', { waitUntil: 'networkidle' });
  await page.fill('#Input_Name', name);
  await page.fill('#Input_Email', `info-${run}@beispiel.test`);
  await page.fill('#Input_City', 'Hamburg');
  await page.fill('#Input_Remarks', 'Interne Bemerkung, nie in einer Freigabe');
  await submit(page);
  const customerId = new URL(page.url()).searchParams.get('id');
  const head = await page.locator('h1').first().textContent();
  check('create a customer through the form', page.url().includes('/crm/Customers/Details') && head.includes(name), page.url());
  const number = (await page.locator('.mat-page__sub').first().textContent()).trim().split(' ')[0];
  check('the customer has a number of the tenant', /^K-\d{5}$/.test(number), number);

  await page.goto(`${base}/crm/Customers/Details?id=${customerId}&tab=history`, { waitUntil: 'networkidle' });
  await page.fill('#NoteText', 'Erstes Gespräch geführt.');
  await submit(page, 'form[action*="handler=Note"] button[type=submit]');
  check('write a note into the history', (await page.content()).includes('Erstes Gespräch geführt.'));

  await page.goto(`${base}/crm/Contacts/Edit?customerId=${customerId}`, { waitUntil: 'networkidle' });
  await page.fill('#Input_FirstName', 'Erika');
  await page.fill('#Input_LastName', 'Muster');
  await page.fill('#Input_Email', 'erika@beispiel.test');
  await submit(page);
  check('add a contact person', (await page.content()).includes('Erika Muster'));

  // ---- API keys and rights ---------------------------------------------------------------------------------------------------------------
  async function createKey(label, permissions) {
    await page.goto(base + '/Admin/ApiKeys/Create', { waitUntil: 'networkidle' });
    await page.fill('#Input_Name', label);
    for (const p of permissions) {
      await page.check(`input[name="Input.Permissions"][value="${p}"]`);
    }
    await submit(page);
    return (await page.locator('#api-key').textContent()).trim();
  }

  const fullKey = await createKey(`E2E ${run} voll`, ['crm.customers.read', 'crm.customers.write']);
  const readKey = await createKey(`E2E ${run} lesen`, ['crm.customers.read']);
  check('API keys are shown once', fullKey.startsWith('mbk_') && readKey.startsWith('mbk_'));

  const api = (key, method, url, body) => fetch(base + url, {
    method,
    headers: Object.assign({ 'Content-Type': 'application/json' }, key ? { Authorization: 'Bearer ' + key } : {}),
    body: body ? JSON.stringify(body) : undefined,
  });

  let res = await api(null, 'GET', '/api/v1/crm/customers');
  check('the API without a key answers 401', res.status === 401, String(res.status));
  res = await api(fullKey, 'GET', `/api/v1/crm/customers?q=${encodeURIComponent(name)}`);
  const list = await res.json();
  check('the API lists customers with a key', res.status === 200 && list.items.some(c => c.number === number), `${res.status} ${list.total}`);
  res = await api(readKey, 'POST', '/api/v1/crm/customers', { name: 'Nicht erlaubt' });
  check('a key without the right to write gets 403', res.status === 403, String(res.status));
  res = await api(fullKey, 'POST', '/api/v1/crm/customers', { name: '' });
  const problem = await res.json();
  check('invalid input is a validation problem with the field', res.status === 400 && problem.errors && problem.errors.name, JSON.stringify(problem.errors));
  res = await api(fullKey, 'GET', '/api/v1/platform/me');
  const me = await res.json();
  check('the key knows its tenant', res.status === 200 && me.isApiKey && me.tenantId > 0, JSON.stringify(me));
  res = await fetch(base + '/openapi/v1.json');
  const openapi = await res.json();
  check('the OpenAPI document describes the CRM', res.status === 200 && openapi.paths['/api/v1/crm/customers'], Object.keys(openapi.paths || {}).length + ' paths');

  // ---- a webhook: create it, make an event, check the signature --------------------------------------------------------------------------
  await page.goto(base + '/Admin/Webhooks/Edit', { waitUntil: 'networkidle' });
  await page.fill('#Input_Name', `E2E ${run}`);
  await page.fill('#Input_Url', `http://${hookHost}:2599/hook`);
  await submit(page);
  const secret = (await page.locator('#webhook-secret').textContent()).trim();
  check('a new webhook shows its secret once', secret.startsWith('whsec_'));

  res = await api(fullKey, 'POST', '/api/v1/crm/customers', { name: `Webhook Kunde ${run}`, kind: 'Person', status: 'Lead' });
  const created = await res.json();
  check('the API creates a customer (201)', res.status === 201 && created.number, `${res.status} ${created.number}`);
  const delivery = await waitFor(() => received.find(r => r.headers['x-matbiz-event'] === 'crm.customer.created' && r.body.includes(created.number)), 40);
  check('the webhook gets crm.customer.created', !!delivery);
  if (delivery) {
    // Earlier runs left webhooks to the same receiver (with other secrets): one of the deliveries of this event is ours.
    const sign = r => 'sha256=' + crypto.createHmac('sha256', secret).update(r.headers['x-matbiz-timestamp'] + '.' + r.body).digest('hex');
    const valid = await waitFor(() => received.some(r => r.body.includes(created.number) && sign(r) === r.headers['x-matbiz-signature']), 20);
    check('the signature of the webhook is valid', !!valid);
    const envelope = JSON.parse(delivery.body);
    check('the envelope has type, version, tenant and data', envelope.type === 'crm.customer.created' && envelope.version === 1 && envelope.tenantId > 0 && envelope.data.id === created.id);
  }

  // ---- a share link, opened without an account -------------------------------------------------------------------------------------------
  await page.goto(`${base}/Shares/Create?type=crm.customer&id=${customerId}`, { waitUntil: 'networkidle' });
  await submit(page);
  const link = (await page.locator('#share-link').textContent()).trim();
  const anonymous = await (await browser.newContext()).newPage();
  await anonymous.goto(link, { waitUntil: 'networkidle' });
  const shared = await anonymous.content();
  check('a share link shows the customer without an account', shared.includes(name) && shared.includes('Erika Muster'));
  check('a share link never shows the internal remarks', !shared.includes('Interne Bemerkung'));

  // ---- switching the module off for the tenant ------------------------------------------------------------------------------------------
  // form.submit() skips the confirmation dialog of the toolkit (it is checked by hand in the browser).
  async function toggle(id) {
    await page.goto(base + '/Admin/Modules', { waitUntil: 'networkidle' });
    if (await page.locator(`form[action*="id=${id}"]`).count() === 0) { return null; }
    await Promise.all([page.waitForNavigation(), page.$eval(`form[action*="id=${id}"]`, f => f.submit())]);
    return (await page.content()).includes('braucht');
  }

  // A plugin that needs the CRM (the sample) keeps it on: switching the CRM off is refused until the plugin is off.
  const pluginOn = await page.goto(base + '/Admin/Modules').then(() => page.locator('form[action*="id=sample-hello"]').textContent().catch(() => '')).then(t => t.includes('Ausschalten'));
  if (pluginOn) {
    check('a module others depend on cannot be switched off', await toggle('crm') === true);
    await toggle('sample-hello');
  }

  await toggle('crm');
  res = await api(fullKey, 'GET', '/api/v1/crm/customers');
  const offPage = await page.goto(base + '/crm/Customers');
  check('a module that is off answers 404 (page and API)', offPage.status() === 404 && res.status === 404, `${offPage.status()} ${res.status}`);
  await toggle('crm');
  if (pluginOn) { await toggle('sample-hello'); }
  res = await api(fullKey, 'GET', '/api/v1/crm/customers');
  check('switched on again, it answers', res.status === 200, String(res.status));

  // ---- a second person with TOTP ------------------------------------------------------------------------------------------------------------
  const erika = `erika-${run}@matbiz.test`;
  const erikaPass = 'Erika-Test-2026!';
  await page.goto(base + '/Admin/Users/Edit', { waitUntil: 'networkidle' });
  await page.fill('#Input_DisplayName', `Erika ${run}`);
  await page.fill('#Input_Email', erika);
  await page.fill('#Input_Password', erikaPass);
  await submit(page);
  const other = await (await browser.newContext()).newPage();
  await signIn(other, erika, erikaPass);
  check('a user signs in', !other.url().includes('/Account/Login'));
  const userPage = await other.goto(base + '/Admin/Users');
  check('a user cannot open the administration', other.url().includes('AccessDenied') || userPage.status() === 403, other.url());
  await other.goto(base + '/Account/Security', { waitUntil: 'networkidle' });
  await Promise.all([other.waitForLoadState('networkidle'), other.locator('form[action*="handler=Begin"] button').click()]);
  const totpSecret = (await other.locator('.mb-qr + p .mat-mono').textContent()).trim();
  await other.fill('#Code', totp(totpSecret));
  await Promise.all([other.waitForLoadState('networkidle'), other.locator('form[action*="handler=Confirm"] button[type=submit]').click()]);
  check('TOTP is set up with recovery codes', (await other.locator('#recovery-codes li').count()) === 10);
  await Promise.all([other.waitForNavigation(), other.$eval('#user-menu form', f => f.submit())]);
  await signIn(other, erika, erikaPass);
  check('the sign-in asks for the second factor', other.url().includes('/Account/TwoFactor'), other.url());
  await new Promise(r => setTimeout(r, 31000)); // a code works once: wait for the next time step
  await other.fill('#Code', totp(totpSecret));
  await Promise.all([other.waitForLoadState('networkidle'), other.locator('form button[type=submit]').click()]);
  check('the code of the app signs in', !other.url().includes('/Account/'), other.url());

  // ---- the plugin life cycle --------------------------------------------------------------------------------------------------------------
  if (fs.existsSync(pluginZip)) {
    await page.goto(base + '/Admin/Plugins', { waitUntil: 'networkidle' });
    await page.setInputFiles('#plugin-package', pluginZip);
    await submit(page, 'form[enctype] button[type=submit]');
    const installed = page.url().includes('/Admin/Plugins/Details') || (await page.content()).includes('höhere Version');
    check('the sample plugin is installed (or already there)', installed, page.url());
    await page.goto(base + '/Admin/Plugins/Details?id=sample-hello', { waitUntil: 'networkidle' });
    if (await page.locator('form[action*="handler=Enable"]').count() > 0) {
      for (const box of await page.locator('input[name="Confirmed"]').all()) { await box.check(); }
      await submit(page, 'form[action*="handler=Enable"] button[type=submit]');
    }

    if (await page.locator('text=Neustart nötig').count() > 0) {
      await page.goto(base + '/Admin/Plugins', { waitUntil: 'networkidle' });
      await Promise.all([page.waitForNavigation(), page.$eval('form[action*="handler=Restart"]', f => f.submit())]);
      await new Promise(r => setTimeout(r, 4000));
      const back = await waitFor(async () => { try { return (await fetch(base + '/api/health')).ok; } catch { return false; } }, 90);
      check('MatBiz comes back after the restart', !!back);
    }

    await page.goto(base + '/Admin/Plugins/Details?id=sample-hello', { waitUntil: 'networkidle' });
    check('the plugin is loaded', (await page.content()).includes('geladen') && !(await page.content()).includes('nicht geladen'));
    res = await api(fullKey, 'POST', '/api/v1/crm/customers', { name: `Plugin Kunde ${run}` });
    const greeted = await waitFor(async () => {
      await page.goto(base + '/sample-hello', { waitUntil: 'networkidle' });
      return (await page.content()).includes(`Plugin Kunde ${run}`);
    }, 40);
    check('the plugin greets a new customer (event handler, own schema, own page)', !!greeted);
  } else {
    console.log(`skip plugin life cycle: ${pluginZip} not found (scripts/package-plugin.ps1)`);
  }

  check('no script errors on the pages', errors.length === 0, errors.join(' | '));
  await browser.close();
  server.close();
  console.log(failures === 0 ? '\nALL OK' : `\n${failures} FAILED`);
  process.exit(failures === 0 ? 0 : 1);
})().catch(e => { console.error(e); process.exit(1); });

// On Windows, Playwright's own headless shell instead of Edge/Chrome: at start-up Edge checks whether the
// Windows account has a blank password by signing in without one, and that counts as a failed logon.
// Playwright gives every launch a fresh profile, so every run costs one, and ten lock the account.
// Elsewhere (CI on Linux) and without an installed headless shell the channel stays as it was.
function __launchTarget(channel) {
  if (process.platform !== 'win32') return { channel };
  const fs = process.getBuiltinModule('fs'), path = process.getBuiltinModule('path');
  const root = path.join(process.env.LOCALAPPDATA || '', 'ms-playwright');
  const shells = fs.existsSync(root) ? fs.readdirSync(root).filter(d => d.startsWith('chromium_headless_shell-')) : [];
  shells.sort((a, b) => Number(b.split('-')[1]) - Number(a.split('-')[1]));
  for (const d of shells) {
    const exe = path.join(root, d, 'chrome-headless-shell-win64', 'chrome-headless-shell.exe');
    if (fs.existsSync(exe)) return { executablePath: exe };
  }
  return { channel };
}
