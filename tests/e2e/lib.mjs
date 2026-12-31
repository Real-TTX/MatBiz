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

/** The two views every flow runs in: a desktop in light, a phone in dark. MATBIZ_E2E_VIEW=phone takes one of them (the CI runs them beside each other). */
export const views = [
  { name: 'desktop', width: 1360, height: 900, colorScheme: 'light', isMobile: false },
  { name: 'phone', width: 390, height: 844, colorScheme: 'dark', isMobile: true },
].filter(view => !process.env.MATBIZ_E2E_VIEW || view.name === process.env.MATBIZ_E2E_VIEW);
if (!views.length) {
  throw new Error(`MATBIZ_E2E_VIEW names no view: ${process.env.MATBIZ_E2E_VIEW}`);
}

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

/** The first word of what guardHeader() reports through the console of the page. */
const headerMark = 'matbiz-header:';

/**
 * Collects what goes wrong on a page: errors in the console and on the page, answers from 400 on, header bars and titles that do not fit (guardHeader).
 * Call clear() between flows.
 */
export function watch(page) {
  const watched = {
    errors: [],
    failed: [],
    header: [],
    clear() { this.errors.length = 0; this.failed.length = 0; this.header.length = 0; },
  };
  page.on('pageerror', e => watched.errors.push(`${page.url()}: ${e.message}`));
  page.on('console', m => {
    if (m.type() === 'error') {
      watched.errors.push(`${page.url()}: ${m.text()}`);
    } else if (m.text().startsWith(headerMark)) {
      watched.header.push(m.text().slice(headerMark.length));
    }
  });
  page.on('response', r => { if (r.status() >= 400) { watched.failed.push(`${r.status()} ${r.url()}`); } });
  return watched;
}

/**
 * Measures the header bar of every page the browser loads from now on, so every flow is guarded without asking for it: the bar is not wider than
 * the screen, the bell and "+" are on it, the parts of the breadcrumb overlap neither each other nor what follows them, and the buttons of the page
 * do not cover its title. A page without the bar (the sign-in) has nothing to measure. watch() collects what does not fit in `header`, run.mjs
 * fails the flow with it. The size is that of the moment of loading: a flow that asks for another width sets it and loads the page again.
 */
export async function guardHeader(page) {
  await page.addInitScript(mark => {
    if (window !== window.top) {
      return;
    }

    window.addEventListener('load', () => requestAnimationFrame(() => {
      const bar = document.querySelector('.mat-topbar');
      if (!bar) {
        return;
      }

      const wrong = [];
      const width = document.documentElement.clientWidth;
      if (bar.scrollWidth > bar.clientWidth + 1 || bar.getBoundingClientRect().right > width + 1) {
        wrong.push(`the header bar is wider than the screen (${Math.max(bar.scrollWidth, Math.round(bar.getBoundingClientRect().right))} of ${width} px)`);
      }

      for (const [id, name] of [['notification-bell', 'the bell'], ['new-button', '"+"']]) {
        const box = document.getElementById(id)?.getBoundingClientRect();
        if (box && (box.width === 0 || box.left < 0 || box.right > width + 1)) {
          wrong.push(`${name} is not on the screen`);
        }
      }

      // where the text of a part really ends: at its box when that cuts it, else at its last letter
      const extent = li => {
        const text = li.querySelector('a, span') ?? li;
        const range = document.createRange();
        range.selectNodeContents(text);
        const letters = range.getBoundingClientRect();
        const cuts = [text, li].filter(e => getComputedStyle(e).overflowX !== 'visible').map(e => e.getBoundingClientRect().right);
        return { left: letters.left, right: Math.min(letters.right, ...cuts), text: text.textContent.trim() };
      };
      const parts = [...bar.querySelectorAll('.mat-crumbs li')].filter(li => li.getClientRects().length > 0).map(extent);
      const next = [...bar.children].find(e => e.previousElementSibling?.matches('.mat-crumbs') && e.getClientRects().length > 0);
      if (parts.length > 0 && next) {
        parts.push({ left: next.getBoundingClientRect().left, right: Infinity, text: 'the icons' });
      }

      for (let i = 1; i < parts.length; i++) {
        if (parts[i].left < parts[i - 1].right - 1) {
          wrong.push(`"${parts[i - 1].text}" runs into "${parts[i].text}" in the breadcrumb`);
        }
      }

      // the title as far as its letters reach, which is further than its box when a long word does not fit
      const title = document.querySelector('.mat-page__title');
      const actions = document.getElementById('page-actions')?.getBoundingClientRect();
      if (title && actions) {
        const range = document.createRange();
        range.selectNodeContents(title);
        const letters = range.getBoundingClientRect();
        if (letters.right > actions.left + 1 && letters.left < actions.right - 1 && letters.bottom > actions.top + 1 && letters.top < actions.bottom - 1) {
          wrong.push(`the buttons of the page cover its title at ${width} px (${Math.round(letters.right - actions.left)} px)`);
        }
      }

      if (wrong.length > 0) {
        console.info(`${mark}${location.pathname}: ${wrong.join(', ')}`);
      }
    }));
  }, headerMark);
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
    await guardHeader(page);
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
