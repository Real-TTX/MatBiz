// Delivery notes (W-02): an order of ten is confirmed, four are delivered (the quantity on the page of its line, the way of shipping in the head), the
// journal of the stock names the delivery note, the tab of the order says what is open; the rest is delivered, both go into one invoice, and the chain of
// the order shows two delivery notes and one invoice. No page of a delivery note shows a price. In 1360 px and in 390 px; each run brings an item and
// documents of its own, so both views run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'sales-deliveries', path: '/sales/Deliveries', width: 1360 },
  { name: 'sales-deliveries-phone', path: '/sales/Deliveries', width: 390 },
];

const list = '/sales/Deliveries';

export default async function deliveries({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const open = path => page.goto(base + path, { waitUntil: 'networkidle' });
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const state = () => page.getAttribute('[data-doc-state]', 'data-doc-state');
  const id = () => new URL(page.url()).searchParams.get('id');
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('dialog[open] button[value="ok"]')]);
  };
  const noPrice = async (scope, name) => check(!/\u20ac|EUR/.test(await text(scope)), `${name} shows no price`);
  const mark = `${view.width}-${Date.now().toString(36).slice(-5)}`.toUpperCase();

  // the list: the delivery note of the demo; a new one starts at an order
  const response = await open(list);
  check(response?.status() === 200, `${list} answers 200 (${response?.status()})`);
  check(await noOverflow(page), `${list} fits ${view.width} px`);
  check((await look(page)) === 'airy', `${list} has data-look="airy"`);
  check((await text('[data-doc-list]')).includes('-0204'), 'the list has the delivery note of the demo');
  await noPrice('[data-doc-list]', 'the list');
  await tableFits(page, '[data-doc-list]', view, check, 'the list');
  await calm(page);
  await shot('deliveries-list');
  await open(`${list}/Edit`);
  check(new URL(page.url()).pathname === list, 'a delivery note without an order leads back to the list');
  check((await text('body')).includes('entsteht aus einem Auftrag'), 'and it says where one starts');

  // goods of this run, twelve of them
  const name = `Regallautsprecher ${mark}`;
  await open('/items/Edit');
  await page.fill('main input[name="Name"]', name);
  await page.fill('main input[name="SalesPrice"]', '149.00');
  await go('main form button[type="submit"]:not([formaction])');
  const found = (await (await page.request.get(`${base}/stock?handler=Items&q=${encodeURIComponent(name)}`)).json()).items;
  check(found?.length === 1, `the picker finds the new item (${JSON.stringify(found)})`);
  const item = found[0].value;
  await open(`/stock/Book?item=${item}`);
  await page.fill('#stock-book [name="Quantity"]', '12');
  await page.fill('#stock-book [name="UnitCost"]', '80,00');
  await go('#stock-book [data-stock-save]');

  // an order of ten, confirmed
  const contacts = await (await page.request.get(`${base}/sales/Orders/Edit?handler=Contacts&q=Elbblick`)).json();
  await open('/sales/Orders/Edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), pick(page, '#doc-form [name="Input.ContactId"]', contacts.items[0].value)]);
  await go('#doc-form [data-doc-add]');
  const order = id();
  await pick(page, '#line-form [name="Line.ItemId"]', item);
  await page.waitForFunction(n => document.querySelector('#line-form [name="Line.Name"]')?.value.includes(n), mark);
  await page.fill('#line-form [name="Line.Quantity"]', '10');
  await go('#line-form [data-line-save]');
  await open(`/sales/Orders/Details?id=${order}`);
  await confirmed('form[data-action="confirm"] button[data-confirm]');
  const orderNumber = (await text('h1')).replace('Auftrag ', '');

  // the tab "Lieferungen": ten are open, the button makes the draft
  const tab = `/sales/OrderDeliveries?id=${order}`;
  check(await page.locator(`a[href*="${tab}"]`).count() > 0, 'the order has the tab "Lieferungen"');
  await open(tab);
  check((await text('[data-order-open] [data-open]')).startsWith('10'), 'ten are open');
  check(await noOverflow(page), `the tab fits ${view.width} px`);
  await calm(page);
  await shot('deliveries-order-open');
  await go('[data-delivery-new]');
  const first = id();
  check(new URL(page.url()).pathname === `${list}/Edit`, `the draft opens (${page.url()})`);
  check((await page.inputValue('#doc-form [name="Input.Shipping.Name"]')).includes('Anlieferung Hof'), 'the goods go to the shipping address of the customer');

  // four of them: the quantity on the page of its line
  await go('#doc-form tbody tr[data-doc-line-id] [data-doc-line-link]');
  check(await page.locator('#line-form [name="Line.UnitPrice"], #line-form [name="Line.ItemId"]:not([type="hidden"])').count() === 0, 'the page of a line has no price and no picker of items');
  await page.fill('#line-form [name="Line.Quantity"]', '4');
  await tableFits(page, 'main', view, check, 'the page of the line');
  await calm(page);
  await shot('deliveries-line');
  await go('#line-form [data-line-save]');
  await page.fill('#doc-form [name="Input.Fields[shippingMethod]"]', 'Spedition');
  await page.fill('#doc-form [name="Input.Fields[packages]"]', '2');
  await page.fill('#doc-form [name="Input.Fields[weight]"]', '18,5');
  await go('#doc-form .mat-btn-row--form button[type="submit"]:not([formaction])');
  await open(`${list}/Edit?id=${first}`);
  check(await page.inputValue('#doc-form [name="Input.Fields[weight]"]') === '18,5', 'the weight is stored and written as it is read here');
  check((await text('[data-doc-lines]')).includes('4'), 'four are on the draft');
  check(await page.locator('[data-doc-lines] input:not([type="hidden"])').count() === 0, 'the positions are only read');
  await noPrice('#doc-form', 'the editor (its history too)');
  check(await noOverflow(page), `the editor fits ${view.width} px`);
  await tableFits(page, '[data-doc-lines-card]', view, check, 'the positions');
  await calm(page);
  await shot('deliveries-editor');
  await page.evaluate(() => document.querySelector('[data-doc-lines-card]').scrollIntoView({ block: 'start' }));
  await shot('deliveries-editor-lines');

  // issued: number, paper, no price
  const firstView = `${list}/Details?id=${first}`;
  await open(firstView);
  await confirmed('form[data-action="issue"] button[data-confirm]');
  check(await state() === 'issued', 'the delivery note is issued');
  const number = (await text('h1')).replace('Lieferschein ', '');
  check(/^LS-\d{4}-\d{4}$/.test(number), `it has its number (${number})`);
  check((await text('[data-doc-chain]')).includes(orderNumber), 'it names its order');
  const pdf = await page.request.get(base + (await page.getAttribute('[data-doc-pdf]', 'href')));
  check(pdf.status() === 200 && (await pdf.body()).subarray(0, 4).toString() === '%PDF', 'the PDF is one');
  await noPrice('[data-doc-view] .mat-table', 'the table of the view');
  check(await noOverflow(page), `the view fits ${view.width} px`);
  await tableFits(page, '[data-doc-view]', view, check, 'the view');
  await calm(page);
  await shot('deliveries-view');

  // the stock: four went out, six are held, the journal names the delivery note
  let journal = '';
  for (let i = 0; i < 30 && !journal.includes(`Lieferschein ${number}`); i++) {
    await page.waitForTimeout(i === 0 ? 0 : 1000);
    await open(`/stock/Movements?item=${item}&view=all`);
    journal = await text('main');
  }
  check(journal.includes(`Lieferschein ${number}`), 'the journal of the stock names the delivery note');
  await calm(page);
  await shot('deliveries-journal');
  await open(`/stock/Item?id=${item}`);
  const figure = async key => (await text(`#stock-item-figures [data-figure="${key}"] .mat-stat__value`)).replace(/[^\d,.\u2212-].*$/u, '');
  check(await figure('onHand') === '8' && await figure('reserved') === '6', `eight are there, six are held (${await figure('onHand')} / ${await figure('reserved')})`);

  // the order: a part is delivered, six are open; the rest goes with a second delivery note
  await open(`/sales/Orders/Details?id=${order}`);
  check(await state() === 'partlyDelivered', `the order is partly delivered (${await state()})`);
  await open(tab);
  check((await text('[data-order-open] [data-delivered]')).startsWith('4') && (await text('[data-order-open] [data-open]')).startsWith('6'), 'four are delivered, six are open');
  check((await text('[data-order-deliveries]')).includes(number), 'the tab lists the delivery note');
  await tableFits(page, 'main', view, check, 'the tab');
  await calm(page);
  await shot('deliveries-order');
  await go('[data-delivery-new]');
  const second = id();
  await open(`${list}/Details?id=${second}`);
  await confirmed('form[data-action="issue"] button[data-confirm]');
  await open(`/sales/Orders/Details?id=${order}`);
  check(await state() === 'delivered', `the order is delivered (${await state()})`);
  await open(tab);
  check(await page.locator('[data-delivery-new]').count() === 0, 'nothing is left to deliver');

  // both go into one invoice
  await open(firstView);
  await go('[data-action="invoicing.delivery"]');
  check(new URL(page.url()).pathname === '/invoicing/Delivery', `the choice opens (${page.url()})`);
  check(await page.locator('[data-invoice-deliveries] input[name="Picked"]').count() === 2 && await page.locator('[data-invoice-deliveries] input[name="Picked"]:checked').count() === 1, 'two are offered, this one is ticked');
  await page.check('[data-invoice-deliveries] input[name="Picked"]:not(:checked)', { force: true });
  check(await noOverflow(page), `the choice fits ${view.width} px`);
  await calm(page);
  await shot('deliveries-invoice-choice');
  await go('[data-invoice-create]');
  check(new URL(page.url()).pathname === '/invoicing/Invoices/Edit', `the draft of the invoice opens (${page.url()})`);
  const invoice = id();
  check((await text('[data-doc-total="gross"]')).includes('1.773,10'), `ten at 149 are 1.773,10 € (${await text('[data-doc-total="gross"]')})`);
  await calm(page);
  await shot('deliveries-invoice');
  await open(`/invoicing/Invoices/Details?id=${invoice}`);
  await confirmed('form[data-action="issue"] button[data-confirm]');
  const invoiceNumber = (await text('h1')).replace('Rechnung ', '');

  // nothing of them is left to bill, and the chain of the order has all three
  await open(firstView);
  check(await page.locator('[data-action="invoicing.delivery"]').count() === 0, 'it is billed: the button is gone');
  await open(`${list}?open=invoicing.invoice&view=all`);
  check(!(await text('main')).includes(number), 'the filter "Nicht berechnet" has it no more');
  await open(`/sales/Orders/Details?id=${order}`);
  check(await page.locator('[data-doc-chain] [data-chain-item]').count() === 3, `two delivery notes and one invoice were made from the order (${await page.locator('[data-doc-chain] [data-chain-item]').count()})`);
  check((await text('[data-doc-chain]')).includes(number) && (await text('[data-doc-chain]')).includes(invoiceNumber), 'the chain names them');
  await page.evaluate(() => document.querySelector('[data-doc-chain]').scrollIntoView({ block: 'center' }));
  await shot('deliveries-chain');
}

/** Chooses `value` in a field as its picker does. */
async function pick(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

/** Top of the page, no caret, no toast over it (for a picture). */
async function calm(page) {
  await page.evaluate(() => {
    window.scrollTo(0, 0);
    document.activeElement?.blur();
    document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
  });
}

/** At 1360 px no table of `scope` is wider than its card, and no quantity breaks into two lines; at 390 px nothing of a table or of the buttons under a form is cut off. */
async function tableFits(page, scope, view, check, name) {
  if (view.width < 720) {
    const cut = await page.evaluate(sel => [...document.querySelectorAll(`${sel} table`)].flatMap(table => {
      const right = (table.closest('.mat-table-wrap') ?? table.parentElement).getBoundingClientRect().right;
      return [...table.querySelectorAll('td *')].filter(e => e.getBoundingClientRect().width > 1 && e.getBoundingClientRect().right > right + 1).map(e => e.textContent.trim());
    }), scope);
    cut.push(...await page.evaluate(() => [...document.querySelectorAll('main .mat-btn-row--form')].flatMap(row =>
      [...row.children].filter(e => e.getBoundingClientRect().right > row.getBoundingClientRect().right + 1).map(e => e.textContent.trim()))));
    check(cut.length === 0, `${name}: nothing is cut off${cut.length ? ` (${cut.join(', ')})` : ''}`);
    return;
  }

  const wrong = await page.evaluate(sel => [...document.querySelectorAll(`${sel} table`)].flatMap(table => {
    const box = (table.closest('.mat-table-wrap') ?? table.parentElement);
    const broken = [...table.querySelectorAll('tbody td.mat-num')].filter(td => {
      const range = document.createRange();
      range.selectNodeContents(td);
      return new Set([...range.getClientRects()].filter(r => r.width > 0).map(r => Math.round(r.top / 8))).size > 1;
    });
    return [...(box.scrollWidth > box.clientWidth + 1 ? [`${box.scrollWidth} of ${box.clientWidth} px`] : []), ...broken.map(td => td.textContent.trim())];
  }), scope);
  check(wrong.length === 0, `${name}: no table is wider than its card, no quantity breaks${wrong.length ? ` (${wrong.join(', ')})` : ''}`);
}
