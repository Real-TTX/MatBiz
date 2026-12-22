// What every end-to-end script of MatBiz shares: the browser, the two views, checks, the watch on console and network, screenshots.
//
// The browser is Playwright's own headless shell, nothing else. On Windows a start of an installed Edge (or any branded browser) with a
// fresh profile checks a sign-in without a password, and ten such failed logons lock the Windows account. So launch() takes the shell under
// %LOCALAPPDATA%\ms-playwright\chromium_headless_shell-* and stops with a hint when it is missing; it never falls back to a channel.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';

export const here = path.dirname(fileURLToPath(import.meta.url));

/** Where screenshots of a run and the log of serve.mjs go (ignored by git). */
export const artifacts = path.join(here, 'artifacts');

/** The account of the flows once K-03 brings sign-in (the test account of every Mat app; MATBIZ_E2E_EMAIL / MATBIZ_E2E_PASSWORD). */
export const account = {
  email: process.env.MATBIZ_E2E_EMAIL || 'admin@example.com',
  password: process.env.MATBIZ_E2E_PASSWORD || 'Start12345',
};

/** The two views every flow runs in: a desktop in light, a phone in dark. */
export const views = [
  { name: 'desktop', width: 1360, height: 900, colorScheme: 'light', isMobile: false },
  { name: 'phone', width: 390, height: 844, colorScheme: 'dark', isMobile: true },
];

/** The headless shell is not installed. */
export class MissingShell extends Error {}

/** How to install the shell, for the hint. */
export const installHint = 'cd tests/e2e && npm install && npx playwright-core install chromium-headless-shell';

/**
 * The launch options of the browser. Windows: only the headless shell under %LOCALAPPDATA%\ms-playwright (the newest), else MissingShell.
 * Elsewhere (Linux CI, macOS): Playwright's default for headless, which is the same shell (`npx playwright-core install chromium-headless-shell`).
 */
export function launchTarget() {
  if (process.platform !== 'win32') {
    return {};
  }

  const root = path.join(process.env.LOCALAPPDATA || '', 'ms-playwright');
  const shells = fs.existsSync(root) ? fs.readdirSync(root).filter(d => d.startsWith('chromium_headless_shell-')) : [];
  shells.sort((a, b) => Number(b.split('-')[1]) - Number(a.split('-')[1]));
  for (const dir of shells) {
    const exe = path.join(root, dir, 'chrome-headless-shell-win64', 'chrome-headless-shell.exe');
    if (fs.existsSync(exe)) {
      return { executablePath: exe };
    }
  }

  throw new MissingShell(`Playwright's headless shell is missing (looked for ${path.join(root, 'chromium_headless_shell-*')}).\n`
    + `Install it: ${installHint}\nNo other browser is started instead.`);
}

/** Starts the headless shell (German). */
export async function launch() {
  return chromium.launch({ ...launchTarget(), headless: true, args: ['--lang=de-DE'] });
}

/** Like launch(), but a missing shell ends the process with code 1 and the hint. */
export async function launchOrExit() {
  try {
    return await launch();
  } catch (e) {
    if (e instanceof MissingShell) {
      console.error(e.message);
      process.exit(1);
    }
    throw e;
  }
}

// ------------------------------------------------------------------------------------------------------------------------------- checks

export const results = { passed: 0, failed: 0 };

/** Prints one check; a false one counts as a failure of the run. */
export function check(ok, text) {
  console.log(`${ok ? '  ok  ' : '  FAIL'} ${text}`);
  if (ok) {
    results.passed++;
  } else {
    results.failed++;
  }
  return !!ok;
}

/** Collects what goes wrong on a page: errors in the console and on the page, answers from 400 on. Call clear() between flows. */
export function watch(page) {
  const watched = {
    errors: [],
    failed: [],
    clear() { this.errors.length = 0; this.failed.length = 0; },
  };
  page.on('pageerror', e => watched.errors.push(`${page.url()}: ${e.message}`));
  page.on('console', m => { if (m.type() === 'error') { watched.errors.push(`${page.url()}: ${m.text()}`); } });
  page.on('response', r => { if (r.status() >= 400) { watched.failed.push(`${r.status()} ${r.url()}`); } });
  return watched;
}

/** A new context for a view: its size, colour scheme, German, Berlin; scale 1 for checks, 2 for pictures. */
export async function newContext(browser, view, scale = 1) {
  return browser.newContext({
    viewport: { width: view.width, height: view.height },
    deviceScaleFactor: scale,
    colorScheme: view.colorScheme,
    isMobile: view.isMobile,
    hasTouch: view.isMobile,
    locale: 'de-DE',
    timezoneId: 'Europe/Berlin',
  });
}

/** Runs fn once per view ({ view, context, page, watched }), each in a fresh context that is closed afterwards. */
export async function eachView(browser, fn) {
  for (const view of views) {
    const context = await newContext(browser, view);
    const page = await context.newPage();
    const watched = watch(page);
    try {
      await fn({ view, context, page, watched });
    } finally {
      await context.close();
    }
  }
}

// ------------------------------------------------------------------------------------------------------------------------------- page helpers

/** Whether the page fits its width: nothing sticks out to the right (scrollWidth <= innerWidth). */
export async function noOverflow(page) {
  return page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
}

/** The look of the page (data-look on <html>, "airy" with MatUi); null on a page without the layout. */
export async function look(page) {
  return page.evaluate(() => document.documentElement?.dataset?.look ?? null);
}

/** Waits until the page is still: network, fonts, no hover. */
export async function settle(page) {
  await page.waitForLoadState('networkidle').catch(() => {});
  await page.evaluate(() => document.fonts?.ready).catch(() => {});
  await page.mouse.move(0, 0).catch(() => {});
}

/** A screenshot of the page into tests/e2e/artifacts (or a folder of its own), for looking at what a flow saw. */
export async function shot(page, name, folder = artifacts) {
  fs.mkdirSync(folder, { recursive: true });
  const file = path.join(folder, `${name}.png`);
  await settle(page);
  await page.screenshot({ path: file, caret: 'initial', animations: 'disabled' });
  return file;
}

/** The flow files (flows/*.mjs) in the order of their names, imported: [{ name, module }]. */
export async function loadFlows() {
  const dir = path.join(here, 'flows');
  const names = fs.readdirSync(dir).filter(f => f.endsWith('.mjs')).sort();
  const flows = [];
  for (const name of names) {
    flows.push({ name, module: await import(new URL(`./flows/${name}`, import.meta.url)) });
  }
  return flows;
}
