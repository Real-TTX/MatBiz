// Renders every mockup (*.html in this folder) to png/<name>.png with Playwright's own headless shell.
// Never Edge/Chrome on Windows (see the global rule): the executable is the chromium_headless_shell of ms-playwright.
//
//   node render.mjs                       all mockups
//   node render.mjs 01-heute 05-desktop   only these
//
// playwright-core is taken from PLAYWRIGHT_CORE (a folder that contains node_modules/playwright-core) or from this folder.
import { createRequire } from 'node:module';
import { readdirSync, mkdirSync, existsSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const require = createRequire(join(process.env.PLAYWRIGHT_CORE || here, 'package.json'));
const { chromium } = require('playwright-core');

function headlessShell() {
  const root = join(process.env.LOCALAPPDATA || '', 'ms-playwright');
  const dirs = readdirSync(root).filter(d => d.startsWith('chromium_headless_shell-')).sort().reverse();
  for (const d of dirs) {
    const exe = join(root, d, 'chrome-headless-shell-win64', 'chrome-headless-shell.exe');
    if (existsSync(exe)) return exe;
  }
  throw new Error('No chromium_headless_shell under ' + root);
}

// Viewport per mockup: default 1440x900; a name containing "phone" gets a phone-sized page.
const sizeOf = name => name.includes('phone') ? { width: 860, height: 900 } : { width: 1440, height: 900 };

const only = process.argv.slice(2);
const files = readdirSync(here).filter(f => f.endsWith('.html')).map(f => f.replace(/\.html$/, ''))
  .filter(n => !only.length || only.includes(n)).sort();
mkdirSync(join(here, 'png'), { recursive: true });

const browser = await chromium.launch({ executablePath: headlessShell() });
for (const name of files) {
  const page = await browser.newPage({ viewport: sizeOf(name), deviceScaleFactor: 2 });
  await page.goto(pathToFileURL(join(here, name + '.html')).href);
  await page.waitForTimeout(150);
  const overflow = await page.evaluate(() => ({
    x: document.documentElement.scrollWidth - innerWidth, y: document.documentElement.scrollHeight - innerHeight }));
  await page.screenshot({ path: join(here, 'png', name + '.png') });
  console.log(name + '.png' + (overflow.x > 0 || overflow.y > 0 ? '  (page overflows by ' + overflow.x + 'x' + overflow.y + ' px)' : ''));
  await page.close();
}
await browser.close();
