// The pictures of MatBiz (README, docs/images): every flow file names its own in `export const shots = [{ name, path, width, dark?,
// fullPage? }]`; width 1360 makes a 1360×900 picture, width 390 a 390×844 one, both at 2×. A flow file may export
// `before({ page, base, account })`, which runs once per size before any picture (from K-03 on: signing in).
// A path may be a function of { page, base } that leads to a record and hands out its path. With MATBIZ_E2E_ONLY only the pictures of these flows are taken.
// data-look must be "airy" (the MatUi look); a page without it is not pictured and fails the run.
//
//   node tests/e2e/shots.mjs http://localhost:2501 docs/images [name ...]
import fs from 'node:fs';
import path from 'node:path';
import { account, check, launchOrExit, loadFlows, look, results, settle, views, watch } from './lib.mjs';

// the flows count days as the browser and the company do; a CI machine in UTC is a day behind after midnight
process.env.TZ = 'Europe/Berlin';

const base = (process.argv[2] || 'http://localhost:2501').replace(/\/$/, '');
const folder = path.resolve(process.argv[3] || path.join('docs', 'images'));
const only = process.argv.slice(4);
const flowsOnly = (process.env.MATBIZ_E2E_ONLY || '').split(',').map(n => n.trim().replace(/\.mjs$/, '')).filter(Boolean);
const sizes = { 1360: { width: 1360, height: 900 }, 390: { width: 390, height: 844 } };

const flows = await loadFlows();
const wanted = flows.filter(f => !flowsOnly.length || flowsOnly.includes(f.name.replace(/\.mjs$/, ''))).flatMap(f => (f.module.shots || []).map(s => ({ ...s, width: s.width ?? 1360, flow: f.name })))
  .filter(s => !only.length || only.includes(s.name));
for (const s of wanted) {
  if (!sizes[s.width]) {
    throw new Error(`${s.flow}: shot ${s.name} has width ${s.width}; only 1360 and 390 exist`);
  }
}

fs.mkdirSync(folder, { recursive: true });
const browser = await launchOrExit();
try {
  for (const width of [1360, 390]) {
    const list = wanted.filter(s => s.width === width);
    if (!list.length) {
      continue;
    }

    const view = views.find(v => v.width === width);
    const context = await browser.newContext({
      viewport: sizes[width],
      deviceScaleFactor: 2,
      isMobile: view.isMobile,
      hasTouch: view.isMobile,
      locale: 'de-DE',
      timezoneId: 'Europe/Berlin',
    });
    const page = await context.newPage();
    const watched = watch(page);
    for (const flow of flows.filter(f => typeof f.module.before === 'function')) {
      await flow.module.before({ page, base, account });
    }

    for (const s of list) {
      await page.emulateMedia({ colorScheme: s.dark ? 'dark' : 'light' });
      const address = typeof s.path === 'function' ? await s.path({ page, base }) : s.path;
      const response = await page.goto(base + address, { waitUntil: 'networkidle' });
      await settle(page);
      await page.waitForTimeout(300);
      await page.evaluate(() => document.activeElement?.blur()); // no caret in a picture
      const l = await look(page);
      const fine = check(response?.status() === 200 && l === 'airy', `${s.name}: ${address} answers 200, look ${l}`);
      if (fine) {
        const file = path.join(folder, `${s.name}.png`);
        await page.screenshot({ path: file, fullPage: !!s.fullPage, caret: 'initial', animations: 'disabled' });
        console.log(`        ${path.relative(process.cwd(), file)} (${sizes[width].width}×${sizes[width].height} at 2×)`);
      }
    }

    check(watched.errors.length === 0, `${width} px: no errors in the console ${watched.errors.slice(0, 3).join(' | ')}`);
    await context.close();
  }
} finally {
  await browser.close();
}

process.exit(results.failed === 0 ? 0 : 1);
