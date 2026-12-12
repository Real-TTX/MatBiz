// Installs and enables the sample plugin (MB_PLUGIN, default the newest artifacts/sample-hello-*.zip; scripts/package-plugin.ps1 makes it);
// the caller restarts the app afterwards.
const fs = require('fs');
const path = require('path');
const { base, launch, signIn, submit } = require('./lib');
const artifacts = path.join(__dirname, '..', '..', '..', 'artifacts');
const zip = process.env.MB_PLUGIN || fs.readdirSync(artifacts).filter(f => f.startsWith('sample-hello-'))
  .sort((a, b) => a.localeCompare(b, 'en', { numeric: true })).map(f => path.join(artifacts, f)).pop();
(async () => {
  const browser = await launch();
  const page = await (await browser.newContext({ viewport: { width: 1360, height: 900 } })).newPage();
  await signIn(page);
  await page.goto(base + '/Admin/Plugins', { waitUntil: 'networkidle' });
  await page.setInputFiles('#plugin-package', zip);
  await submit(page, 'form[enctype] button[type=submit]');
  console.log('installed ->', page.url());
  await page.goto(base + '/Admin/Plugins/Details?id=sample-hello', { waitUntil: 'networkidle' });
  if (await page.locator('form[action*="handler=Enable"]').count() > 0) {
    for (const box of await page.locator('input[name="Confirmed"]').all()) await box.check({ force: true });
    await submit(page, 'form[action*="handler=Enable"] button[type=submit]');
  }
  console.log('enabled; restart needed:', await page.locator('text=Neustart nötig').count() > 0);
  await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
