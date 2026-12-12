// Shared helpers: browser launch (Playwright's headless shell, never Edge: Edge costs a failed Windows logon per start), sign-in, API.
const { chromium } = require('playwright-core');
const fs = require('fs');
const path = require('path');

const base = process.env.MB_BASE || 'http://localhost:9251';
const user = 'admin@example.com';
const pass = 'Start12345';
const kitDir = __dirname;
// What a run leaves behind (the API key, the ids of the seed, the screenshots): demo/.state, not committed.
const stateDir = process.env.MB_STATE || path.join(__dirname, '.state');
fs.mkdirSync(stateDir, { recursive: true });

function shellPath() {
  if (process.env.MB_BROWSER) return process.env.MB_BROWSER;
  const root = path.join(process.env.LOCALAPPDATA, 'ms-playwright');
  const d = fs.readdirSync(root).filter(x => x.startsWith('chromium_headless_shell-')).sort((a, b) => Number(b.split('-')[1]) - Number(a.split('-')[1]))[0];
  return path.join(root, d, 'chrome-headless-shell-win64', 'chrome-headless-shell.exe');
}

async function launch() {
  return chromium.launch({ executablePath: shellPath(), headless: true, args: ['--lang=de-DE'] });
}

async function signIn(page) {
  await page.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
  if (!page.url().includes('/Account/Login')) return;
  await page.fill('#Input_Email', user);
  await page.fill('#Input_Password', pass);
  await Promise.all([page.waitForLoadState('networkidle'), page.click('form button[type=submit]')]);
}

async function submit(page, selector = 'main form button[type=submit].mat-btn--primary') {
  await Promise.all([page.waitForLoadState('networkidle'), page.locator(selector).first().click()]);
}

function key() { return fs.readFileSync(path.join(stateDir, 'apikey.txt'), 'utf8').trim(); }

async function api(method, url, body, attempt = 0) {
  const r = await fetch(base + '/api/v1' + url, {
    method,
    headers: { 'Content-Type': 'application/json', Authorization: 'Bearer ' + key() },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const text = await r.text();
  // read models of other modules fill through events, a moment later: try again on a validation error
  if (r.status === 400 && attempt < 12) { await new Promise(res => setTimeout(res, 1000)); return api(method, url, body, attempt + 1); }
  if (!r.ok) throw new Error(`${method} ${url} -> ${r.status} ${text.slice(0, 400)}`);
  return text ? JSON.parse(text) : null;
}

module.exports = { base, user, pass, launch, signIn, submit, api, kitDir, stateDir };
