// The part of the demo data that only the admin pages make: a second tenant, custom fields of the customer, the list "Zertifikate".
const { base, launch, signIn, submit } = require('./lib');

(async () => {
  const browser = await launch();
  const page = await (await browser.newContext({ viewport: { width: 1360, height: 900 } })).newPage();
  await signIn(page);

  await page.goto(base + '/Admin/Tenants', { waitUntil: 'networkidle' });
  if (!(await page.content()).includes('Nordwind Service GmbH')) {
    await page.goto(base + '/Admin/Tenants/Edit', { waitUntil: 'networkidle' });
    await page.fill('#Input_Name', 'Nordwind Service GmbH');
    await page.fill('#Input_Slug', 'nordwind-service');
    await page.fill('#Input_Description', 'Montage und Wartung');
    await page.check('#Input_IsActive');
    await page.check('#Input_MemberIds-0');
    await submit(page, 'main form button[type=submit]');
    console.log('tenant ->', page.url());
  }

  async function field(type, label, key, kind, opts = {}) {
    await page.goto(`${base}/Admin/Fields?type=${type}`, { waitUntil: 'networkidle' });
    if ((await page.content()).includes(`>${key}<`) || (await page.locator(`text=${key}`).count()) > 0) { console.log('field exists', key); return; }
    await page.fill('#Input_Label', label);
    await page.fill('#Input_Key', key);
    await page.selectOption('#Input_Type', kind);
    if (opts.lookup) await page.selectOption('#Input_LookupKey', opts.lookup);
    if (opts.ref) await page.selectOption('#Input_ReferenceType', opts.ref);
    if (opts.section) await page.fill('#Input_Section', opts.section);
    if (opts.sort) await page.fill('#Input_SortOrder', String(opts.sort));
    if (opts.hint) await page.fill('#Input_Hint', opts.hint);
    await submit(page, '#save-field');
    const err = await page.locator('.field-validation-error, .mat-field__error:not(:empty), .validation-summary-errors').allTextContents();
    console.log('field', key, err.filter(t => t.trim()).join(' / ') || 'ok');
  }

  await field('crm.customer', 'Mitarbeiter', 'mitarbeiter', 'Number', { section: 'Profil', sort: 10, hint: 'Anzahl Beschäftigte' });
  await field('crm.customer', 'Vertriebspartner', 'vertriebspartner', 'Reference', { ref: 'crm.customer', section: 'Profil', sort: 20 });
  await field('crm.customer', 'Zertifikate', 'zertifikate', 'MultiSelect', { lookup: '(neu)', sort: 30 });
  await field('products.product', 'Baujahr', 'baujahr', 'Number', { section: 'Handel', sort: 10 });

  await page.goto(`${base}/Admin/Lookups?list=custom.zertifikate`, { waitUntil: 'networkidle' });
  if ((await page.locator('input[name="Rows[0].Id"]').count()) === 0) {
    const rows = [['ISO 9001', 'iso9001'], ['ISO 14001', 'iso14001'], ['TÜV-geprüft', 'tuev']];
    for (let i = 0; i < rows.length; i++) {
      await page.fill(`#row-${i}-label`, rows[i][0]);
      if (await page.locator(`#row-${i}-key`).count()) await page.fill(`#row-${i}-key`, rows[i][1]);
    }
    await submit(page, 'main form button[type=submit]');
    console.log('lookup zertifikate ->', page.url());
  }

  await page.goto(`${base}/Admin/Modules/Settings?id=channels`, { waitUntil: 'networkidle' });
  await page.fill('#s_adFooter', 'Abholung in Kiel oder versicherter Versand. Privatverkauf von Gebrauchtware nach § 25a – 12 Monate Gewährleistung.');
  for (const id of ['#s_kleinanzeigen_enabled', '#s_audiomarkt_enabled', '#s_hififorum_enabled']) await page.check(id, { force: true });
  await submit(page, 'main form button[type=submit]');
  console.log('channels settings ->', page.url());

  await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
