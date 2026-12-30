// Price lists and wholesale (E-15): a list is made, its prices come from a CSV file, it is given to a customer, and a quote for this customer shows the price with the name of the list.
// The customer gets a credit limit, an order over it says so before it is confirmed. The item gets its bin in the stock. In 1360 px and in 390 px; each run makes a customer, two items
// and a list of its own, so both views run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'pricelists', path: '/pricelists', width: 1360 },
  { name: 'pricelists-credit', path: '/pricelists/Credit', width: 1360 },
  { name: 'pricelists-credit-phone', path: '/pricelists/Credit', width: 390 },
];

const root = '/pricelists';

export default async function pricelists({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.locator(selector).first().textContent({ timeout: 10000 }).catch(() => ''))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${path}: nothing is typed inside a table`);
  };
  const picture = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    await calm(page);
    await shot(name);
  };
  const idOf = () => new URL(page.url()).searchParams.get('id');

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="pricelists"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="pricelists"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'price lists are on');
  await open(root);
  check((await look(page)) === 'airy', `${root} has data-look="airy"`);
  check((await text('[data-pricelists]')).includes('Händler'), 'the demo has its list');
  await picture('pricelists');

  // two items and a customer of its own
  const mark = `${view.width}${Date.now().toString(36)}`.toUpperCase();
  const names = [`Tonabnehmer ${mark}`, `Plattenbürste ${mark}`];
  const [first] = [await item(names[0], `T-${mark}`, '100'), await item(names[1], `P-${mark}`, '20')];
  await page.goto(`${base}/contacts/Edit?role=customer`, { waitUntil: 'networkidle' });
  const company = `Phonohandel ${mark}`;
  await page.fill('main input[name="Name"], main input[name="Input.Name"]', company);
  for (const [field, value] of [['Street', 'Hafenweg 3'], ['PostalCode', '24103'], ['City', 'Kiel']]) {
    await page.fill(`main input[name="${field}"]`, value);
  }

  await go('main form button[type="submit"].mat-btn--primary');
  const contact = idOf();
  check(!!contact, `the customer is there (${page.url()})`);

  // a new list, its first price on a page of its own
  await page.goto(base + root, { waitUntil: 'networkidle' });
  await go('[data-pricelist-new]');
  await page.click('#pricelist button[type="submit"].mat-btn--primary');
  check((await text('#Name-error')) !== '', 'a list needs a name');
  await page.fill('#pricelist [name="Name"]', `Fachhandel ${mark}`);
  await page.fill('#pricelist [name="Code"]', mark);
  await picture('pricelists-edit');
  await go('#pricelist button[type="submit"].mat-btn--primary');
  const list = idOf();
  check(!!list, 'the list opens for its prices');
  await picture('pricelists-empty');
  await go(`a[href="${root}/Lines/Edit?list=${list}"]`);
  await pick('#pricelist-line .mat-field:has(input[name="item"])', names[0]);
  await page.fill('#pricelist-line [name="Price"]', '85');
  await picture('pricelists-line');
  await go('[data-line-next]');
  check(await page.inputValue('#pricelist-line [name="Price"]') === '', '"Speichern und nächste" opens the next price');

  // the others from a file: the test run names what is wrong
  await page.goto(`${base}/transfer/import?type=pricelists.lines`, { waitUntil: 'networkidle' });
  check(await noOverflow(page), `the import fits ${view.width} px`);
  await upload(`Preisliste;Artikelnummer;ab Menge;Preis\n${mark};T-${mark};1;80\n${mark};T-${mark};10;75,50\n${mark};P-${mark};1;14\n${mark};X-${mark};1;1\n`);
  check((await text('main #job-valid')) === '3' && (await text('main #job-invalid')) === '1', 'the test run finds the unknown item');
  await picture('pricelists-import');
  await upload(`Preisliste;Artikelnummer;ab Menge;Preis\n${mark};T-${mark};1;80\n${mark};T-${mark};10;75,50\n${mark};P-${mark};1;14\n`);
  await go('main #job-run');
  check((await text('main #job-imported')) === '3', 'three prices are imported');
  await open(`${root}/Details?id=${list}`);
  check(await page.locator('[data-pricelist-lines] tbody tr').count() === 3, 'the list has its three prices');
  check((await text('[data-pricelist-lines]')).includes('80,00'), 'the import changed the first one');
  const file = await page.request.get(base + await page.getAttribute('[data-pricelist-export]', 'href'));
  check(file.status() === 200 && (await file.text()).includes(`T-${mark}`), `the list is exported (${file.status()})`);
  await picture('pricelists-details');

  // for the customer
  await open(`${root}/Details?id=${list}&tab=for`);
  await go('[data-pricelist-assign]');
  await pick('#pricelist-assign .mat-field:has(input[name="ContactId"])', company);
  await picture('pricelists-assign');
  await go('#pricelist-assign button[type="submit"].mat-btn--primary');
  check((await text('[data-pricelist-assignments]')).includes(company), 'the list is for the customer');
  await picture('pricelists-for');
  await open(`${root}/Contact?id=${contact}`);
  await picture('pricelists-contact');

  // a quote for the customer: price and source stand at the line
  await page.goto(`${base}/sales/Quotes/Edit?contact=${contact}`, { waitUntil: 'networkidle' });
  await line(names[0]);
  check(await page.inputValue('#line-form [name="Line.UnitPrice"]') === '80,00', `the line has the price of the list (${await page.inputValue('#line-form [name="Line.UnitPrice"]')})`);
  check((await text('#line-form')).includes(`Preisliste Fachhandel ${mark}`), 'and says which list');
  await picture('pricelists-quote-line');
  await go('#line-form [data-line-save]');

  // the credit limit, and an order over it
  await open(`${root}/ContactCredit?id=${contact}`);
  await go('[data-credit-edit]');
  await page.fill('#credit-edit [name="Limit"]', '50');
  await picture('pricelists-credit-edit');
  await go('#credit-edit button[type="submit"].mat-btn--primary');
  check((await text('[data-figure="limit"]')).includes('50,00'), 'the limit is saved');
  await page.goto(`${base}/sales/Orders/Edit?contact=${contact}`, { waitUntil: 'networkidle' });
  await line(names[0]);
  await go('#line-form [data-line-save]');
  const order = idOf();
  await open(`/sales/Orders/Details?id=${order}`);
  check((await text('[data-doc-problems]')).includes('Kreditlimit'), 'the order says that it goes over the limit');
  await picture('pricelists-order');
  await page.click('form[data-action="confirm"] button');
  const ask = page.locator('dialog[open] button[value="ok"]');
  await ask.waitFor({ timeout: 2000 }).catch(() => {});
  if (await ask.count()) {
    await go('dialog[open] button[value="ok"]');
  }

  await page.waitForSelector('[data-doc-state="confirmed"]', { timeout: 15000 });
  await open(`${root}/ContactCredit?id=${contact}`);
  check((await text('[data-figure="orders"]')).includes('95,20'), `the order counts (${await text('[data-figure="orders"]')})`);
  await picture('pricelists-contact-credit');
  await open(`${root}/Credit`);
  await picture('pricelists-credit');

  // blocked after the order was confirmed: its delivery note says so, and the history of the customer names the change in words
  await open(`${root}/ContactCredit?id=${contact}`);
  await go('[data-credit-edit]');
  await page.check('#credit-edit [name="IsBlocked"][type="checkbox"]', { force: true });
  await page.fill('#credit-edit [name="BlockReason"]', 'Zahlt seit März nicht');
  await go('#credit-edit button[type="submit"].mat-btn--primary');
  await open(`/sales/OrderDeliveries?id=${order}`);
  await go('[data-delivery-new]');
  await open(`/sales/Deliveries/Details?id=${idOf()}`);
  check((await text('[data-doc-problems]')).includes('Zahlt seit März nicht'), `the delivery note says that the customer is blocked (${await text('[data-doc-problems]')})`);
  await picture('pricelists-delivery-blocked');
  await open(`/sales/Orders/Details?id=${order}`);
  await page.evaluate(() => window.scrollTo(0, document.body.scrollHeight));
  await picture('pricelists-order-history');
  await open(`/contacts/Details?id=${contact}&tab=history`);
  const history = await text('main');
  check(history.includes('· Kreditlimit') && !history.includes('contacts.Timeline'), 'the history of the customer names the credit limit in words');
  await picture('pricelists-contact-history');

  // where the item lies
  await open(`${root}/Bins`);
  await picture('pricelists-bins');
  await page.goto(`${base}${root}/Bins/Edit`, { waitUntil: 'networkidle' });
  await page.fill('main form [name="Code"]', `Z-${mark}`);
  await picture('pricelists-bin-edit');
  await go('main form button[type="submit"].mat-btn--primary');
  await open(`${root}/ItemBins?id=${first}`);
  await go('[data-item-bins] a[href*="/ItemBin?"]');
  await page.locator('#item-bin .mat-picker__trigger').first().click();
  await page.locator('.mat-picker__option:visible', { hasText: `Z-${mark}` }).first().click();
  await picture('pricelists-item-bin');
  await go('[data-bin-save]');
  check((await text('[data-item-bins]')).includes(`Z-${mark}`), 'the item has its bin');
  await picture('pricelists-item-bins');
  await open(`${root}/Item?id=${first}`);
  check((await text('[data-item-lists]')).includes('75,50'), 'the item names the lists it is on');
  await picture('pricelists-item');

  async function item(name, number, price) {
    await page.goto(`${base}/items/Edit`, { waitUntil: 'networkidle' });
    await page.fill('main input[name="Name"]', name);
    await page.fill('main input[name="Number"]', number);
    await page.fill('main input[name="SalesPrice"]', price);
    await go('main form button[type="submit"]:not([formaction])');
    return idOf();
  }

  /** Chooses in a picker as a person does. */
  async function pick(field, name) {
    await page.locator(`${field} .mat-picker__trigger`).first().click();
    const panel = page.locator('.mat-picker__panel:not([hidden])');
    await panel.locator('input').first().fill(name);
    await panel.locator('.mat-picker__option:not([hidden])', { hasText: name }).first().click();
  }

  /** The page of a new line of the open document with an item. */
  async function line(name) {
    await go('#doc-form [data-doc-add]');
    await pick('#line-form .mat-field:has(input[name="Line.ItemId"])', name);
    await page.waitForFunction(n => document.querySelector('#line-form [name="Line.Name"]')?.value === n, name);
  }

  /** Sends a file to the import and runs its check. */
  async function upload(content) {
    await page.goto(`${base}/transfer/import?type=pricelists.lines`, { waitUntil: 'networkidle' });
    await page.setInputFiles('main #import-form input[type="file"]', { name: `preise-${view.name}.csv`, mimeType: 'text/csv', buffer: Buffer.from(content, 'utf8') });
    await go('main #import-form button[type="submit"]:not([formaction])');
    await go('main #job-check');
  }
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
