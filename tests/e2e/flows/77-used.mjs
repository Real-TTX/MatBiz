// Used goods (E-01): an item gets its condition, its serial number and the margin scheme, a purchase voucher with seller and price is issued, and the piece is sold: the line shows what the
// customer will read, the invoice states no VAT for it, its margin stands under "Margen". What cannot be done twice: the piece is sold once. In 1360 px and in 390 px; each run makes a piece
// of its own, so both views run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'used', path: '/used', width: 1360 },
  { name: 'used-phone', path: '/used', width: 390 },
  { name: 'used-margins', path: '/used/Margins', width: 1360 },
];

const list = '/used';
const invoices = '/invoicing/Invoices';

export default async function used({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.locator(selector).first().textContent({ timeout: 10000 }).catch(() => ''))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${path}: nothing is typed inside a table`);
  };
  const picture = async name => {
    await calm(page);
    await shot(name);
  };
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  };
  // what of the month is margin in the return: the entries below its fields, over every page
  const taxed = async month => {
    const rows = new Map();
    for (let number = 1, before = -1; rows.size > before; number++) {
      before = rows.size;
      await page.goto(`${base}/tax/Fields?period=${month}&field=81&current=true&page=${number}`, { waitUntil: 'networkidle' });
      for (const row of await page.$$eval('#tax-field tr[data-document]', all => all.map(r => ({ ...r.dataset, text: r.textContent.replace(/\s+/g, ' ') })))) {
        rows.set(row.document + row.case + row.text, row);
      }
    }

    return [...rows.values()].filter(r => r.case === 'margin');
  };
  const state = () => page.getAttribute('[data-doc-state]', 'data-doc-state');

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="used"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="used"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'used goods are on');

  // the list: four pieces of the demo, one of them sold
  await open(list);
  check((await look(page)) === 'airy', `${list} has data-look="airy"`);
  check(await page.locator('[data-used-items] tbody tr').count() >= 4, 'the demo has four pieces');
  check(await page.locator('[data-piece-status="Sold"]').count() >= 1, 'one of them is sold');
  await picture('used');

  // an item of its own, sold for 449,00 € with the tax
  const name = `Thorens TD 160 ${view.width}-${Date.now().toString(36)}`;
  await page.goto(`${base}/items/Edit`, { waitUntil: 'networkidle' });
  await page.fill('main input[name="Name"]', name);
  await page.fill('main input[name="SalesPrice"]', '377.31');
  await go('main form button[type="submit"]:not([formaction])');
  const item = new URL(page.url()).searchParams.get('id');
  await go(`a[href="/used/Item?id=${item}"]`);
  check(await noOverflow(page), `the tab fits ${view.width} px`);
  await picture('used-item-empty');
  await go('[data-used-edit]');
  await choose(page, 'Condition', 'gebraucht');
  await page.fill('[name="SerialNumber"]', '48217');
  await page.fill('[name="ConditionNote"]', 'Haube mit leichten Kratzern, Tonarm einwandfrei.');
  if (!(await page.locator('input[type="checkbox"][name="MarginScheme"]').isChecked())) {
    await page.locator('.mat-field', { has: page.locator('[name="MarginScheme"]') }).locator('.mat-switch').first().click();
  }

  check(await page.locator('input[type="checkbox"][name="IsUnique"]').isChecked(), 'a new piece starts as a single one');
  check(await noOverflow(page), `the form fits ${view.width} px`);
  await picture('used-item-edit');
  await go('#used-item-form button[type="submit"].mat-btn--primary');
  check(await page.getAttribute('[data-condition]', 'data-condition') === 'gebraucht', 'the item has its condition');

  // the voucher: seller and price, then the draft with the declaration
  await go('[data-used-buy]');
  const sellers = await (await page.request.get(`${base}${list}/Vouchers/New?handler=Sellers&q=Hafenblick`)).json();
  const seller = sellers.items.find(i => i.name.startsWith('Hotel Hafenblick'));
  check(!!seller, 'the picker offers a customer as the seller');
  await page.click('#used-voucher-new button[type="submit"].mat-btn--primary');
  check((await text('#Price-error')) !== '' && new URL(page.url()).pathname === `${list}/Vouchers/New`, 'without seller and price there is no voucher');
  await set(page, '#used-voucher-new [name="Seller"]', seller.value);
  await page.fill('#used-voucher-new [name="Price"]', '249,00');
  check(await noOverflow(page), `the first step of the voucher fits ${view.width} px`);
  await picture('used-voucher-new');
  await go('#used-voucher-new button[type="submit"].mat-btn--primary');
  check(new URL(page.url()).pathname === `${list}/Vouchers/Edit`, `the draft opens (${page.url()})`);
  const voucher = new URL(page.url()).searchParams.get('id');
  check(await noOverflow(page), `the editor of the voucher fits ${view.width} px`);
  check((await text('[data-doc-total="gross"]')).includes('249,00'), 'it is over 249,00 €');
  check(await page.locator('[name="Input.PaymentTerm"]').count() === 0, 'it is paid at once: no payment term');
  await picture('used-voucher-edit');
  await open(`${list}/Vouchers/Details?id=${voucher}`);
  await confirmed('form[data-action="issue"] button[data-confirm]');
  const number = (await text('h1')).replace('Ankaufbeleg ', '');
  check(/^AK-\d{4}-\d{4}$/.test(number), `the voucher has its number (${number})`);
  await picture('used-voucher');
  const paper = await page.request.get(`${base}/doc/File?handler=Preview&id=${voucher}&page=1`);
  check(paper.status() === 200, `its paper is there (${paper.status()})`);
  await open(`${list}/Vouchers`);
  await picture('used-vouchers');
  await open(`${list}/Item?id=${item}`);
  check((await text('[data-used-price]')).includes('249,00') && (await text('[data-used-voucher]')) === number, 'the piece has price and voucher');
  check(await page.locator('[data-used-buy]').count() === 0, 'it is not bought twice');
  await picture('used-item');

  // sold: the line takes the final price and shows what the customer reads
  const invoice = await draft();
  await page.goto(`${base}${invoices}/Edit?id=${invoice}`, { waitUntil: 'networkidle' });
  check((await text('[data-doc-total="gross"]')).includes('449,00'), `the invoice is over 449,00 € (${await text('[data-doc-total="gross"]')})`);
  await go('#doc-form tbody tr[data-doc-line-id]:first-child [data-doc-line-link]');
  check((await text('[data-doc-line-info]')).includes('Gebraucht') && (await text('#line-form')).includes('48217'), 'the line shows condition and serial number');
  await picture('used-line-again');
  const second = await draft();
  await page.goto(`${base}${invoices}/Details?id=${invoice}`, { waitUntil: 'networkidle' });
  await confirmed('form[data-action="issue"] button[data-confirm]');
  check(await state() === 'issued', 'the invoice is issued');
  const billed = (await text('h1')).replace('Rechnung ', '');
  check((await text('body')).includes('§ 25a UStG'), 'the invoice says § 25a UStG');
  check(!(await text('body')).includes('71,69'), 'no VAT is stated on 449,00 €');
  await page.evaluate(() => [...document.querySelectorAll('[data-doc-paper], [data-doc-sums]')].find(e => e.offsetParent)?.scrollIntoView({ block: 'start' }));
  await shot('used-invoice');

  // the second invoice for the same piece stays a draft
  await page.goto(`${base}${invoices}/Details?id=${second}`, { waitUntil: 'networkidle' });
  check((await text('body')).includes('schon verkauft'), 'the second invoice says that the piece is sold');
  await picture('used-second');

  // its margin: 200,00 €, 31,93 € of them tax
  await open(`${list}/Margins`);
  const entry = page.locator('#used-entries tbody tr', { hasText: billed });
  check(await entry.locator('[data-entry-margin="200.00"]').count() === 1 && (await entry.textContent()).includes('31,93'), 'the margin is 200,00 € with 31,93 € tax');
  await picture('used-margins');

  // the same tax stands in the return of the month: the other view sells beside this one, so both are read until nothing came in between
  const month = (await page.getAttribute('#used-period', 'data-from')).slice(0, 7);
  let [shown, returned] = ['', []];
  for (let round = 0; round < 5; round++) {
    const before = await page.getAttribute('[data-total="vat"]', 'data-value');
    returned = await taxed(month);
    await page.goto(`${base}${list}/Margins`, { waitUntil: 'networkidle' });
    shown = await page.getAttribute('[data-total="vat"]', 'data-value');
    if (shown === before) break;
  }

  const owed = returned.reduce((sum, r) => sum + Number(r.tax), 0).toFixed(2);
  check(owed === shown, `the return of ${month} has the tax of the margins (${owed}, ${shown})`);
  check(returned.some(r => r.text.includes(billed) && r.base === '168.07' && r.tax === '31.93'), `the invoice counts there with 168,07 € and 31,93 €`);
  await open(`/tax/Fields?period=${month}&field=81&current=true`);
  check(await page.locator('[data-case="margin"]').count() > 0, 'the field shows the margins');
  await picture('used-return');
  await open(`${list}/Margins`);
  const csv = await page.request.get(base + await page.getAttribute('[data-used-export]', 'href'));
  check(csv.status() === 200 && (await csv.text()).includes(billed), `the CSV names the invoice (${csv.status()})`);
  check(await page.locator('[data-by]').count() === 3 && await page.locator('[data-by].is-active').getAttribute('data-by') === 'TaxDay', 'by the day of the return, by supply or by document date');
  await open(`${list}/Margins?period=quarter`);
  await go('#used-previous');
  check(await noOverflow(page), `an earlier quarter fits ${view.width} px`);
  await picture('used-margins-before');

  /** A draft of an invoice over the piece; its id. */
  async function draft() {
    await page.goto(`${base}${invoices}/Edit?contact=${seller.value}`, { waitUntil: 'networkidle' });
    await go('#doc-form [data-doc-add]');
    const id = new URL(page.url()).searchParams.get('id');
    // chosen as a person does it: the field shows what was chosen
    const field = page.locator('#line-form .mat-field', { has: page.locator('input[name="Line.ItemId"]') });
    await field.locator('.mat-picker__trigger').click();
    const panel = page.locator('.mat-picker__panel:not([hidden])');
    await panel.locator('input').first().fill(name);
    await panel.locator('.mat-picker__option:not([hidden])', { hasText: name }).first().click();
    await page.waitForFunction(n => document.querySelector('#line-form [name="Line.Name"]')?.value === n, name);
    check(await page.inputValue('#line-form [name="Line.TaxCase"]') === 'margin', 'the line takes the margin scheme by itself');
    check(await page.inputValue('#line-form [name="Line.UnitPrice"]') === '449,00', `the price is the final price (${await page.inputValue('#line-form [name="Line.UnitPrice"]')})`);
    check((await field.locator('.mat-picker__trigger').textContent()).includes(name), 'the field shows the chosen item');
    check(await noOverflow(page), `the page of the line fits ${view.width} px`);
    await picture('used-line');
    await go('#line-form [data-line-save]');
    return id;
  }
}

/** Sets a field as its picker does. */
async function set(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

/** Chooses a value of a select by a click, as a person does. */
async function choose(page, name, value) {
  await page.locator('.mat-field', { has: page.locator(`[name="${name}"]`) }).locator('.mat-picker__trigger').click();
  await page.locator(`.mat-picker__option[data-value="${value}"]:visible`).first().click();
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
