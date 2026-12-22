// Renders the pictures of the installable app (K-23) from the icon of the icon system (Matthix.Apps docs/ICONS.md, section 5):
//
//   branding/icon.svg        (tile)       -> src/MatBiz/wwwroot/img/icon-192.png, icon-512.png, favicon-32.png
//   branding/icon-bleed.svg  (full bleed) -> src/MatBiz/wwwroot/img/icon-maskable-512.png, apple-touch-icon.png (180)
//
//   node tools/render-icons.mjs        (once: cd tests/e2e && npm install && npx playwright-core install chromium-headless-shell)
//
// The PNGs are checked in; run it again after a change of branding/. It draws with Playwright's own headless shell (launch() of
// tests/e2e/lib.mjs), never with Edge or Chrome: on Windows each start of those costs a failed logon of the account.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { launchOrExit } from '../tests/e2e/lib.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const out = path.join(root, 'src', 'MatBiz', 'wwwroot', 'img');
const tile = fs.readFileSync(path.join(root, 'branding', 'icon.svg'), 'utf8');
const bleed = fs.readFileSync(path.join(root, 'branding', 'icon-bleed.svg'), 'utf8');

/** Every picture: file, source, size; the full-bleed ones are opaque (their background is the drawing). */
const pictures = [
  { file: 'icon-192.png', svg: tile, size: 192 },
  { file: 'icon-512.png', svg: tile, size: 512 },
  { file: 'favicon-32.png', svg: tile, size: 32 },
  { file: 'icon-maskable-512.png', svg: bleed, size: 512, opaque: true },
  { file: 'apple-touch-icon.png', svg: bleed, size: 180, opaque: true },
];

fs.mkdirSync(out, { recursive: true });
const browser = await launchOrExit();
try {
  for (const picture of pictures) {
    const context = await browser.newContext({ viewport: { width: picture.size, height: picture.size }, deviceScaleFactor: 1 });
    const page = await context.newPage();
    const source = 'data:image/svg+xml;base64,' + Buffer.from(picture.svg).toString('base64');
    await page.setContent(
      '<!DOCTYPE html><html><head><style>html,body{margin:0;padding:0;background:transparent}img{display:block}</style></head>'
      + `<body><img src="${source}" width="${picture.size}" height="${picture.size}" alt=""></body></html>`);
    await page.waitForFunction(() => document.images[0]?.complete);
    const file = path.join(out, picture.file);
    await page.screenshot({ path: file, omitBackground: !picture.opaque, clip: { x: 0, y: 0, width: picture.size, height: picture.size } });
    console.log(path.relative(root, file));
    await context.close();
  }
} finally {
  await browser.close();
}
