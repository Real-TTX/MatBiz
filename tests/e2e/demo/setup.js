// First run: tenant + administrator, then an API key with every right.
const fs = require('fs');
const path = require('path');
const { base, user, pass, launch, signIn, submit, stateDir } = require('./lib');

(async () => {
  const browser = await launch();
  const page = await (await browser.newContext({ viewport: { width: 1360, height: 900 } })).newPage();
  await page.goto(base + '/Account/Setup', { waitUntil: 'networkidle' });
  if (page.url().includes('/Account/Setup')) {
    await page.fill('#Input_Company', 'Nordwind Handel GmbH');
    await page.fill('#Input_DisplayName', 'Anna Berger');
    await page.fill('#Input_Email', user);
    await page.fill('#Input_Password', pass);
    await page.fill('#Input_PasswordRepeat', pass);
    await submit(page, 'form button[type=submit]');
    console.log('setup ->', page.url());
  }
  await signIn(page);
  console.log('signed in ->', page.url());
  await page.goto(base + '/Admin/ApiKeys/Create', { waitUntil: 'networkidle' });
  await page.fill('#Input_Name', 'Demo-Daten');
  for (const cb of await page.locator('input[name="Input.Permissions"]').all()) await cb.check();
  await submit(page);
  const k = (await page.locator('#api-key').textContent()).trim();
  fs.writeFileSync(path.join(stateDir, 'apikey.txt'), k);
  console.log('key ok', k.slice(0, 8));
  await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
