// The industry "Dienstleistung" (B-02): a new company chooses it (K-22), its menu speaks of services and leaves the stock out, a service, a customer and a project are made, hours are
// booked and billed, the invoice is issued and "Heute" shows it, in 1360 px and in 390 px without scrolling sideways. Then a look at its sample company „Nordkurs Beratung GmbH"
// (--demo): home page, projects, subscription, the invoice to Austria without tax. At the end back to Klangwerk, for the flows after this one. The pattern for B-01, B-03 and B-04.

import crypto from 'node:crypto';

/** The README pictures of this flow (shots.mjs). */
export const shots = [];

const goods = /\b(Artikel\w*|Lager\w*|Lieferscheine?|Wareneing\w+)\b/;

export default async function dienstleistung({ page, base, view, check, shot, noOverflow }) {
  const main = page.locator('main');
  const go = locator => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), locator.click()]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
  };
  const switchTo = async name => {
    const button = page.locator('#company-menu button[role="menuitemradio"]', { hasText: name }).first();
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), button.evaluate(b => b.form.requestSubmit())]);
    check((await text('.mat-switcher__name')).includes(name), `working in ${name}`);
  };
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go(page.locator('dialog[open] button[value="ok"]'));
  };
  const picture = async name => {
    await calm(page);
    await shot(name);
  };
  const id = () => new URL(page.url()).searchParams.get('id');

  // ---------------------------------------------------------------------------------------------------- a company with the industry
  await open('/Settings/Companies/Edit');
  const card = main.locator('label[data-edition="dienstleistung"]');
  check((await card.textContent())?.includes('Projekte, Zeiten, Abos') === true, 'the industry is a card with its short text');
  await card.click();
  check((await main.locator('#edition-preview').textContent())?.includes('Dienstleistung schaltet 10 Module ein') === true, 'the sentence names its ten modules');
  const company = `Kursbuch ${view.name} ${crypto.randomBytes(3).toString('hex')}`;
  await main.locator('input[name="Name"]').fill(company);
  await calm(page);
  await shot('dienstleistung-new');
  await go(main.locator('form.mat-form button[type="submit"]').first());
  await switchTo(company);
  check((await page.locator('.mat-switcher small').first().textContent())?.includes('Branche: Dienstleistung') === true, 'the company says its industry');

  // the menu: services instead of items, and nothing of the stock
  const menu = await text('.mat-nav__scroll');
  check(['Leistungen & Einkauf', 'Projekte', 'Meine Stunden', 'Abos'].every(word => menu.includes(word)), `the menu is the one of a service company (${menu})`);
  check(!goods.test(menu), `the menu speaks of no goods (${menu.match(goods)?.[0] ?? ''})`);

  // what an invoice has to say about the company
  const save = () => go(page.locator('main form button[type="submit"]:not([formaction])').first());
  const fill = async values => {
    for (const [name, value] of Object.entries(values)) {
      await page.fill(`main form [name="${name}"]`, value);
    }
  };
  await open('/Company');
  await fill({ Street: 'Kai 1', PostalCode: '22767', City: 'Hamburg', Email: 'rechnung@kursbuch.example', Phone: '+49 40 1234' });
  await save();
  await open('/Company/Tax');
  await fill({ TaxNumber: '27/123/45678', VatId: 'DE305511829' });
  await save();
  await open('/Company/Bank/Edit');
  await fill({ Label: 'Hausbank', Iban: 'DE89 3704 0044 0532 0130 00' });
  await save();

  // ---------------------------------------------------------------------------------------------------- its work
  await open('/items');
  await picture('dienstleistung-items-empty');
  await open('/items/Edit');
  check((await text('h1')).includes('Neue Leistung'), `the form says "Neue Leistung" (${await text('h1')})`);
  check(await page.locator('main [name="Kind"]').inputValue() === 'Service', 'a new one starts as a service');
  check(await page.locator('main [name="Unit"]').inputValue() === 'stunde', 'its unit is the hour');
  await page.fill('main input[name="Name"]', 'Beratung');
  await page.fill('main input[name="SalesPrice"]', '120');
  await picture('dienstleistung-item-new');
  await go(page.locator('main form button[type="submit"]:not([formaction])').first());
  check((await text('main')).includes('L-00001'), 'the service has the first number of the services');

  await open('/contacts/Edit?role=customer');
  await page.fill('main input[name="Name"]', 'Hotel Beispiel GmbH');
  await page.fill('main input[name="Street"]', 'Elbchaussee 211');
  await page.fill('main input[name="PostalCode"]', '22605');
  await page.fill('main input[name="City"]', 'Hamburg');
  check((await text('main')).includes('Rechnung nur mit Bestellnummer'), 'the contact has the fields of the industry');
  await go(page.locator('main form button[type="submit"]:not([formaction])').first());
  const customer = id();

  await open(`/projects/Edit?contact=${customer}`);
  await page.fill('[name="Name"]', 'Einf\u00fchrung Kasse');
  await page.fill('[name="BudgetHours"]', '10');
  await page.fill('[name="HourlyRate"]', '120');
  check((await text('main')).includes('Kostenstelle'), 'the project has the fields of the industry');
  await picture('dienstleistung-project-new');
  await go(page.locator('#project-form button[type="submit"].mat-btn--primary'));
  const project = id();
  await go(page.locator('[data-time-new]'));
  await page.fill('#time-form [name="Hours"]', '4');
  await page.fill('#time-form [name="Description"]', 'Auftakt mit dem Team');
  await go(page.locator('#time-form button[type="submit"].mat-btn--primary'));

  await open(`/projects/Bill?id=${project}`);
  await go(page.locator('#bill-form button.mat-btn--primary'));
  check(new URL(page.url()).pathname === '/invoicing/Invoices/Details', `the draft opens (${page.url()})`);
  await confirmed('form[data-action="issue"] button[data-confirm]');
  const invoice = await text('main');
  check(/RE-\d{4}-0001/.test(await text('h1')), `the invoice has the first number (${await text('h1')})`);
  check(invoice.includes('Std.') && invoice.includes('571,20'), 'four hours and the tax');
  check(await noOverflow(page), `the invoice fits ${view.width} px`);
  await picture('dienstleistung-invoice');

  // home: the four figures first; the revenue is collected in the background
  await open('/');
  for (let round = 0; round < 30 && !(await text('[data-tile="reports.revenue"]')).includes('480'); round++) {
    await page.waitForTimeout(500);
    await page.reload({ waitUntil: 'networkidle' });
  }

  const tiles = await page.locator('[data-tile]').evaluateAll(all => all.map(t => t.getAttribute('data-tile')));
  check(tiles.slice(0, 4).join() === 'reports.revenue,invoicing.receivables,projects.hours,subscriptions.revenue', `"Heute" starts with the four figures (${tiles.join()})`);
  check((await text('[data-tile="reports.revenue"]')).includes('480'), `the revenue counts the invoice (${await text('[data-tile="reports.revenue"]')})`);
  check(!goods.test(await text('main')), '"Heute" speaks of no goods');
  await picture('dienstleistung-home');

  // ---------------------------------------------------------------------------------------------------- the sample company
  await switchTo('Nordkurs Beratung GmbH');
  await open('/');
  const said = (await text('.mat-nav__scroll')) + (await text('main'));
  check(!goods.test(said), `the sample company speaks of no goods (${said.match(goods)?.[0] ?? ''})`);
  await picture('nordkurs-home');
  await open('/items');
  check((await text('main')).includes('Workshop'), 'its services');
  await picture('nordkurs-items');
  await open('/projects');
  check(await page.locator('[data-projects] tbody tr').count() === 2, 'its two projects');
  await picture('nordkurs-projects');
  await open('/subscriptions');
  check((await text('main')).includes('Betreuung monatlich'), 'its subscription');
  await picture('nordkurs-subscriptions');
  await open('/invoicing/Invoices');
  await picture('nordkurs-invoices');
  await go(page.locator('main tbody tr', { hasText: 'Donaublick' }).locator('a').first());
  check((await text('main')).includes('Steuerschuldnerschaft'), 'the invoice to Austria says who owes the tax');
  check(await noOverflow(page), `it fits ${view.width} px`);
  await picture('nordkurs-invoice-austria');

  await switchTo('Klangwerk');
}

/** Top of the page and of every box around it, no caret, no toast over it (for a picture). */
async function calm(page) {
  await page.evaluate(() => {
    for (let box = document.querySelector('h1'); box; box = box.parentElement) {
      box.scrollTop = 0;
    }

    window.scrollTo(0, 0);
    document.activeElement?.blur();
    document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
  });
}
