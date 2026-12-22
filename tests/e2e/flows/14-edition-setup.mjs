// The industry when a company is made (K-22). First the setup of a fresh installation: when the run has its PostgreSQL (MATBIZ_TEST_DB, as
// under serve.mjs) the flow starts a second MatBiz of its own on an empty database, without demo data; the desktop view looks at /Account/Setup
// (the cards under the company, "Eigene Auswahl" chosen, the sentence follows a card), the phone view sets it up with "Eigene Auswahl" and
// lands signed in, then that MatBiz ends and its database is dropped. Against a running app without MATBIZ_TEST_DB that part is left out.
// Then, as the test account, a further company with the development industry "Musterbranche" (/Settings/Companies/Edit): working in it, the
// menu shows exactly its module with the industry's words; at the end the flow switches back to Klangwerk, so the later flows see it as before.

import { spawn, spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import pg from 'pg';
import { here, newContext, views } from '../lib.mjs';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'company-new', path: '/Settings/Companies/Edit', width: 1360 },
  { name: 'company-new-phone', path: '/Settings/Companies/Edit', width: 390 },
];

/** Clicks and waits for the page it leads to. */
async function go(page, locator) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), locator.click()]);
}

/** Switches to the company whose entry in the switcher says `name` (the menu may be closed: its form is sent). */
async function switchTo(page, name) {
  const button = page.locator('#company-menu button[role="menuitemradio"]', { hasText: name }).first();
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), button.evaluate(b => b.form.requestSubmit())]);
}

/** Which sentence under the choice is shown: the id of its industry ("" for own choice), or null. */
async function shownSentence(scope) {
  const shown = scope.locator('#edition-preview [data-edition-preview]:not([hidden])');
  return (await shown.count()) === 1 ? shown.getAttribute('data-edition-preview') : null;
}

export default async function editionSetup({ page, base, view, check, shot, noOverflow, look }) {
  await setupOfAFreshInstallation({ page, view, check, noOverflow, look });

  // ---------------------------------------------------------------------------------------------------- a further company with its industry
  const response = await page.goto(base + '/Settings/Companies/Edit', { waitUntil: 'networkidle' });
  check(response?.status() === 200, `/Settings/Companies/Edit answers 200 (${response?.status()})`);
  check((await look(page)) === 'airy', '/Settings/Companies/Edit has data-look="airy"');
  const main = page.locator('main');
  check(await main.locator('label[data-edition="muster"]').count() === 1, 'the development industry is a card');
  check(await main.locator('#edition-own').isChecked(), '"Eigene Auswahl" is chosen at first');
  check(await shownSentence(main) === '', 'the sentence says what "Eigene Auswahl" switches on');
  await main.locator('label[data-edition="muster"]').click();
  check(await main.locator('#edition-muster').isChecked(), 'a click on the card chooses the industry');
  check(await shownSentence(main) === 'muster', 'the sentence follows the chosen card');
  check((await main.locator('#edition-preview').textContent())?.includes('Musterbranche schaltet ein Modul ein') === true, 'the sentence names the modules');
  check(await noOverflow(page), `/Settings/Companies/Edit fits ${view.width} px`);
  await shot('company-new');

  // the country is found by its name, never typed as a code
  const country = main.locator('.mat-field', { has: page.locator('input[name="Country"]') });
  check((await country.locator('.mat-picker__value').textContent())?.trim() === 'Deutschland', 'the country says "Deutschland"');
  await country.locator('.mat-picker__trigger').click();
  const panel = page.locator('.mat-picker__panel:not([hidden])');
  await panel.locator('input').first().fill('sterr');
  await shot('company-new-country');
  await panel.locator('.mat-picker__option:not([hidden])', { hasText: '\u00d6sterreich' }).click();
  check(await country.locator('input[name="Country"]').inputValue() === 'AT', 'choosing "\u00d6sterreich" stores its code');

  const name = `Muster ${view.name} ${crypto.randomBytes(3).toString('hex')}`;
  await main.locator('input[name="Name"]').fill(name);
  await go(page, main.locator('form.mat-form button[type="submit"]').first());
  check(new URL(page.url()).pathname === '/Settings/Companies', `creating leads to the companies (${page.url()})`);

  // working in it: exactly its module, in the industry's words
  await switchTo(page, name);
  check((await page.locator('.mat-switcher__name').first().textContent())?.trim() === name, `working in ${name}`);
  check((await page.locator('.mat-switcher small').first().textContent())?.includes('Branche: Musterbranche') === true, 'the company says its industry');
  const notes = page.locator('.mat-nav__item[href="/sample"]');
  check(await notes.count() === 1 && (await notes.first().textContent())?.trim() === 'Merkzettel', 'the menu shows the module of the industry, called "Merkzettel"');
  check((await page.textContent('.mat-nav__scroll'))?.includes('Werkstatt') === true, 'the area Operations is called "Werkstatt"');
  await page.goto(base + '/Settings/Modules', { waitUntil: 'networkidle' });
  check(await main.locator('a[data-edition="muster"][aria-current="true"]').count() === 1, 'the page "Module" shows the industry as active');
  check(await main.locator('form[data-module="sample"] input[type="checkbox"]').isChecked(), 'the module of the industry is on');

  // back to Klangwerk for the flows after this one
  await switchTo(page, 'Klangwerk');
  check((await page.locator('.mat-switcher__name').first().textContent())?.includes('Klangwerk') === true, 'back in Klangwerk');
}

// ------------------------------------------------------------------------------------------------------------------- the first setup

const repo = path.resolve(here, '..', '..');

/** The second MatBiz of the run (one for both views): { base, app, database, data, server }; null without MATBIZ_TEST_DB. */
let fresh;

async function setupOfAFreshInstallation({ page, view, check, noOverflow, look }) {
  if (!process.env.MATBIZ_TEST_DB) {
    if (view === views[0]) {
      console.log('      (the first setup needs MATBIZ_TEST_DB for a MatBiz of its own: left out)');
    }
    return;
  }

  const last = view === views[views.length - 1];
  try {
    fresh ??= await startFresh();
    const context = await newContext(page.context().browser(), view);
    try {
      const setup = await context.newPage();
      const response = await setup.goto(fresh.base + '/', { waitUntil: 'networkidle' });
      check(response?.status() === 200 && new URL(setup.url()).pathname === '/Account/Setup', `a fresh installation leads to the setup (${setup.url()})`);
      check((await look(setup)) === 'airy', '/Account/Setup has data-look="airy"');
      const form = setup.locator('#setup-form');
      check(await form.locator('label[data-edition="muster"]').count() === 1, 'the setup shows the industries as cards');
      check(await form.locator('#edition-own').isChecked(), 'the setup has "Eigene Auswahl" chosen');
      check(await shownSentence(form) === '', 'the setup says what "Eigene Auswahl" switches on');
      check(await noOverflow(setup), `/Account/Setup fits ${view.width} px`);
      await picture(setup, view, 'account-setup');

      if (!last) {
        await form.locator('label[data-edition="muster"]').click();
        check(await shownSentence(form) === 'muster', 'the sentence of the setup follows the chosen card');
        return;
      }

      // the phone sets it up with "Eigene Auswahl"
      await form.locator('input[name="Company"]').fill('Erste Firma GmbH');
      await form.locator('input[name="Name"]').fill('Erste Verwaltung');
      await form.locator('input[name="Email"]').fill('erste@example.com');
      await form.locator('input[name="Password"]').fill('Start12345');
      await form.locator('input[name="PasswordRepeat"]').fill('Start12345');
      await Promise.all([setup.waitForNavigation({ waitUntil: 'networkidle' }), form.locator('button[type="submit"]').click()]);
      check(new URL(setup.url()).pathname === '/', `the setup ends signed in on the start page (${setup.url()})`);
      await setup.goto(fresh.base + '/Settings/Modules', { waitUntil: 'networkidle' });
      check(await setup.locator('main a[data-edition=""][aria-current="true"]').count() === 1, 'the first company has "Eigene Auswahl"');
      check(await setup.locator('main form[data-module="sample"] input[type="checkbox"]').isChecked(), 'its core module is on');
      check(await noOverflow(setup), `/Settings/Modules of the fresh installation fits ${view.width} px`);
    } finally {
      await context.close();
    }
  } catch (e) {
    check(false, `the first setup ran (${e?.message || e})`);
  } finally {
    if (last && fresh) {
      await stopFresh(fresh);
      fresh = null;
    }
  }
}

/** A picture of the setup into the artifacts, beside those of run.mjs. */
async function picture(setupPage, view, name) {
  const folder = path.join(here, 'artifacts');
  fs.mkdirSync(folder, { recursive: true });
  await setupPage.screenshot({ path: path.join(folder, `${view.name}-${name}.png`), caret: 'initial', animations: 'disabled' });
}

/** Starts MatBiz on an empty database of its own (the build of serve.mjs, never a new one) and waits for /api/health. */
async function startFresh() {
  const server = parseConnection(process.env.MATBIZ_TEST_DB);
  const database = 'mbz_e2e_setup_' + crypto.randomBytes(5).toString('hex');
  const data = fs.mkdtempSync(path.join(os.tmpdir(), 'mbz-e2e-setup-'));
  const port = await freePort();
  const base = `http://localhost:${port}`;
  const configuration = process.env.MATBIZ_E2E_CONFIGURATION ? ['-c', process.env.MATBIZ_E2E_CONFIGURATION] : [];
  const env = {};
  for (const [key, value] of Object.entries(process.env)) {
    if (!/^(MAT_|MATIDENTITY_|MATSMTP_|MATBIZ__|MATBIZ_ADMIN_)/i.test(key)) {
      env[key] = value;
    }
  }
  Object.assign(env, {
    ASPNETCORE_ENVIRONMENT: 'Development',
    ASPNETCORE_URLS: base,
    MATBIZ_DATA: data,
    MATBIZ__Database__Host: server.host,
    MATBIZ__Database__Port: String(server.port),
    MATBIZ__Database__Database: database,
    MATBIZ__Database__Username: server.user,
    MATBIZ__Database__Password: server.password,
    MATBIZ__Modules__Sample: 'true',
    MSBUILDDISABLENODEREUSE: '1',
    DOTNET_CLI_USE_MSBUILD_SERVER: '0',
    UseSharedCompilation: 'false',
  });

  const log = fs.createWriteStream(path.join(here, 'artifacts', 'setup.log'));
  const app = spawn('dotnet', ['run', '--project', path.join(repo, 'src', 'MatBiz'), '--no-launch-profile', '--no-build', ...configuration], {
    cwd: repo, env, stdio: ['ignore', 'pipe', 'pipe'], detached: process.platform !== 'win32',
  });
  app.stdout.pipe(log);
  app.stderr.pipe(log);
  const fresh = { base, app, database, data, server };
  process.once('exit', () => endTreeNow(app));

  for (let i = 0; i < 180 && app.exitCode === null; i++) {
    try {
      if ((await fetch(base + '/api/health')).status === 200) {
        return fresh;
      }
    } catch { /* not yet */ }
    await new Promise(r => setTimeout(r, 1000));
  }

  await stopFresh(fresh);
  throw new Error(`the second MatBiz did not answer ${base}/api/health (log: tests/e2e/artifacts/setup.log)`);
}

/** Ends the second MatBiz with everything it started, drops its database and removes its data folder. */
async function stopFresh({ app, database, data, server }) {
  const exited = app.exitCode === null ? new Promise(resolve => app.once('exit', resolve)) : Promise.resolve();
  endTreeNow(app);
  await Promise.race([exited, new Promise(r => setTimeout(r, 10000))]);
  try {
    const client = new pg.Client({ host: server.host, port: server.port, user: server.user, password: server.password, database: 'postgres' });
    await client.connect();
    await client.query(`DROP DATABASE IF EXISTS "${database}" WITH (FORCE)`);
    await client.end();
  } catch (e) {
    console.error(`      WARNING: database ${database} not dropped: ${e.message}`);
  }
  for (let attempt = 0; attempt < 10 && fs.existsSync(data); attempt++) {
    try {
      fs.rmSync(data, { recursive: true, force: true });
    } catch {
      await new Promise(r => setTimeout(r, 500));
    }
  }
}

function endTreeNow(child) {
  if (!child?.pid || child.exitCode !== null) {
    return;
  }
  if (process.platform === 'win32') {
    spawnSync('taskkill', ['/PID', String(child.pid), '/T', '/F'], { stdio: 'ignore' });
  } else {
    try { process.kill(-child.pid, 'SIGKILL'); } catch { /* gone already */ }
  }
}

/** Host, port, user and password of a connection string such as Host=…;Port=…;Username=…;Password=… */
function parseConnection(text) {
  const parts = Object.fromEntries(text.split(';').filter(p => p.includes('=')).map(p => {
    const i = p.indexOf('=');
    return [p.slice(0, i).trim().toLowerCase().replace(/\s+/g, ''), p.slice(i + 1).trim()];
  }));
  return {
    host: parts.host || parts.server || 'localhost',
    port: Number(parts.port || 5432),
    user: parts.username || parts.userid || parts.user || 'postgres',
    password: parts.password || '',
  };
}

function freePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer();
    probe.once('error', reject);
    probe.listen(0, '127.0.0.1', () => {
      const { port } = probe.address();
      probe.close(() => resolve(port));
    });
  });
}
