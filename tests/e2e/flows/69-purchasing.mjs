// Purchasing (W-03): an item gets a condition at a supplier and falls below its reorder level; the proposal on the page of the stock makes the draft of
// an order at the supplier's price, a quantity is changed on the page of its line, the order is placed; the stock says how much is ordered and with which
// order. The goods come in two parts: four through a draft whose line is changed, the rest with one click on "Alles angekommen". The journal of the stock
// names the order, and no page of a goods receipt shows a price. In 1360 px and in 390 px; each run brings an item, a supplier and documents of its own.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'purchasing', path: '/purchasing', width: 1360 },
  { name: 'purchasing-reorder', path: '/purchasing/Reorder', width: 1360 },
  { name: 'purchasing-phone', path: '/purchasing', width: 390 },
];

export default async function purchasing({ page, base, view, check, shot, noOverflow, look }) {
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
  /** The sum of a proposal follows its ticks and comes back as the server wrote it. */
  const sumFollows = async form => {
    const all = await text(`${form} p:has(strong)`);
    const first = page.locator(`${form} input[name="Items"]`).first();
    await first.setChecked(false, { force: true });
    const less = await text(`${form} p:has(strong)`);
    await first.setChecked(true, { force: true });
    check(less !== all && await text(`${form} p:has(strong)`) === all, `${form}: the sum follows the ticks (${all} / ${less})`);
  };
  const noPrice = async (scope, name) => check(!/\u20ac|EUR/.test(await text(scope)), `${name} shows no price`);
  const mark = `${view.width}-${Date.now().toString(36).slice(-5)}`.toUpperCase();

  // every page of the module with the data of the demo
  for (const [path, name] of [['/purchasing', 'orders'], ['/purchasing/Reorder', 'reorder'], ['/purchasing/Receive', 'receive'], ['/purchasing/Receipts', 'receipts'], ['/purchasing/Conditions', 'conditions']]) {
    const response = await open(path);
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
    await tableFits(page, 'main', view, check, path);
    await calm(page);
    await shot('purchasing-' + name);
  }

  await open('/purchasing');
  check(/B-\d{4}-0073/.test(await text('main')), 'the list has the expected order of the demo');
  await open('/purchasing/Receive');
  check(/B-\d{4}-0073/.test(await text('#purchasing-expected')), 'its goods are expected');
  await noPrice('main', 'the page of the expected goods');

  // a supplier and an item of this run
  await open('/contacts/Edit');
  await page.fill('main input[name="Name"]', `Analogteile Weber ${mark}`);
  await page.fill('main input[name="Street"]', 'Gerberweg 4');
  await page.fill('main input[name="PostalCode"]', '70173');
  await page.fill('main input[name="City"]', 'Stuttgart');
  await page.evaluate(() => {
    for (const box of document.querySelectorAll('main input[type="checkbox"][name$="IsSupplier"]')) {
      box.checked = true;
      box.dispatchEvent(new Event('change', { bubbles: true }));
    }
  });
  const name = `Riemen Typ B ${mark}`;
  await go('main form button[type="submit"]:not([formaction])');
  await open('/items/Edit');
  await page.fill('main input[name="Name"]', name);
  await page.fill('main input[name="SalesPrice"]', '12.00');
  await go('main form button[type="submit"]:not([formaction])');
  const found = (await (await page.request.get(`${base}/stock?handler=Items&q=${encodeURIComponent(name)}`)).json()).items;
  check(found?.length === 1, `the picker finds the new item (${JSON.stringify(found)})`);
  const item = found[0].value;

  // its condition: the tab "Einkauf" of the item leads to the page of the condition
  await open(`/purchasing/Item?id=${item}`);
  await calm(page);
  await shot('purchasing-item-empty');
  await go('[data-condition-new]');
  const suppliers = await (await page.request.get(`${base}/purchasing/Conditions/Edit?handler=Suppliers&q=${encodeURIComponent(mark)}`)).json();
  check(suppliers.items?.length === 1, `the picker finds the supplier (${JSON.stringify(suppliers.items)})`);
  const supplier = suppliers.items[0].value;
  await pick(page, '#purchasing-condition [name="supplier"]', supplier);
  await page.fill('#purchasing-condition [name="Price"]', '4,20');
  await page.fill('#purchasing-condition [name="SupplierSku"]', 'AW-301');
  await page.fill('#purchasing-condition [name="MinQuantity"]', '5');
  await page.fill('#purchasing-condition [name="LeadTimeDays"]', '4');
  check(await noOverflow(page), `the page of the condition fits ${view.width} px`);
  await calm(page);
  await shot('purchasing-condition');
  await go('#purchasing-condition button[type="submit"]:not([formaction])');
  check((await text('#purchasing-sources')).includes('4,20'), 'the tab of the item has the price');
  await tableFits(page, 'main', view, check, 'the tab of the item');
  await calm(page);
  await shot('purchasing-item');

  // below the reorder level: the card on the page of the stock proposes it
  await open(`/stock/Reorder?id=${item}`);
  await page.fill('#stock-reorder [name="ReorderLevel"]', '10');
  await page.fill('#stock-reorder [name="TargetLevel"]', '20');
  await go('#stock-reorder button[type="submit"]:not([formaction])');
  await open('/stock');
  check(await page.locator('#stock-reorder [data-reorder-count]').count() === 1, 'the stock has the card "Bestellvorschlag"');
  check(await noOverflow(page), `the stock fits ${view.width} px`);
  await tableFits(page, 'main', view, check, 'the stock');
  await calm(page);
  await page.locator('#stock-reorder').scrollIntoViewIfNeeded();
  await shot('purchasing-stock-card');
  await sumFollows('#stock-reorder-form');
  await go('#stock-reorder [data-reorder-adjust]');
  const mine = `[data-reorder-item]:has(input[value="${item}"])`;
  check((await text(mine)).includes('20 St') && (await text(mine)).includes('4,20'), `twenty at 4,20 are proposed (${await text(mine)})`);
  check(await page.locator('#purchasing-reorder input:not([type="checkbox"]):not([type="hidden"])').count() === 0, 'the list has checks and nothing to type');

  // only this one: the sum says what is ticked
  await sumFollows('#purchasing-reorder');
  await page.evaluate(value => {
    for (const box of document.querySelectorAll('#purchasing-reorder input[name="Items"]')) {
      box.checked = box.value === value;
      box.dispatchEvent(new Event('change', { bubbles: true }));
    }
  }, item);
  const sum = await text('#purchasing-reorder p:has(strong)');
  check(sum === 'Zusammen 84,00 \u20ac netto \u00b7 1 Lieferant', `the sum is the one of the ticks (${sum})`);
  await calm(page);
  await shot('purchasing-reorder-chosen');
  await go('[data-reorder-do]');
  check(new URL(page.url()).pathname === '/purchasing/Edit', `the draft opens (${page.url()})`);
  const order = id();
  check((await text('[data-doc-lines]')).includes(name), 'the draft has the item');
  check((await text('[data-doc-total="net"], [data-doc-total="gross"]')).includes('84,00'), `twenty at 4,20 are 84,00 € net (${await text('[data-doc-total="net"], [data-doc-total="gross"]')})`);
  check(await noOverflow(page), `the editor fits ${view.width} px`);
  await tableFits(page, '[data-doc-lines-card]', view, check, 'the lines of the order');
  await calm(page);
  await shot('purchasing-editor');

  // another currency: the prices follow it, and the line says that the supplier has it in euro; then back
  const currency = async code => {
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle', timeout: 10000 }).catch(() => null), pick(page, '#doc-form [name="Input.Currency"]', code)]);
    return text('[data-doc-lines]');
  };
  const dollars = await currency('USD');
  check(dollars.includes('Euro'), `the line says that the condition is in euro (${dollars})`);
  check(await noOverflow(page), `the editor in dollars fits ${view.width} px`);
  await calm(page);
  await page.locator('[data-doc-lines-card]').scrollIntoViewIfNeeded();
  await shot('purchasing-editor-currency');
  const euros = await currency('EUR');
  check(!euros.includes('Euro') && euros.includes('4,20'), `in euro it is the price of the condition again (${euros})`);

  // nothing is proposed twice: the draft counts
  await open('/purchasing/Reorder');
  check(await page.locator(mine).count() === 0, 'the item is not proposed again');
  check(await page.locator('[data-reorder-covered]').count() === 1, 'and the page says that it is on its way');

  // ten are enough: the quantity on the page of its line
  await open(`/purchasing/Edit?id=${order}`);
  await go('#doc-form tbody tr[data-doc-line-id] [data-doc-line-link]');

  // a number typed while the answer for the item is under way stays
  const slow = '**/purchasing/Line*handler=Item*';
  const sku = '#line-form [name="Line.Fields[supplierSku]"]';
  await page.route(slow, async route => {
    await new Promise(done => setTimeout(done, 700));
    await route.continue();
  });
  const answered = page.waitForResponse(r => r.url().includes('handler=Item'));
  await pick(page, '#line-form [name="Line.ItemId"]', item);
  await page.fill(sku, 'AW-302');
  await answered;
  await page.waitForTimeout(300);
  check(await page.inputValue(sku) === 'AW-302', `the number typed meanwhile stays (${await page.inputValue(sku)})`);
  await page.unroute(slow);
  await page.fill('#line-form [name="Line.Quantity"]', '10');
  check(await noOverflow(page), `the page of a line fits ${view.width} px`);
  await calm(page);
  await shot('purchasing-line');
  await go('#line-form [data-line-save]');
  await open(`/purchasing/Details?id=${order}`);
  await confirmed('form[data-action="place"] button[data-confirm]');
  check(await state() === 'ordered', `the order is placed (${await state()})`);
  const number = (await text('h1')).replace('Bestellung ', '');
  check(/^B-\d{4}-\d{4}$/.test(number), `it has its number (${number})`);
  const pdf = await page.request.get(base + (await page.getAttribute('[data-doc-pdf]', 'href')));
  check(pdf.status() === 200 && (await pdf.body()).subarray(0, 4).toString() === '%PDF', 'the PDF is one');
  check(await noOverflow(page), `the view fits ${view.width} px`);
  await tableFits(page, '[data-doc-view]', view, check, 'the view');
  await calm(page);
  await shot('purchasing-view');

  // the stock says what is ordered
  await open('/stock?show=ordered&view=all');
  check((await text('.mat-list')).includes(name) && (await text('.mat-list')).includes(number), 'the filter "Unterwegs" has the item with its order');
  await tableFits(page, 'main', view, check, 'the stock with what is ordered');
  await calm(page);
  await shot('purchasing-stock-ordered');

  // four came: a draft, its line on a page of its own
  await open(`/purchasing/Receive?id=${order}`);
  await noPrice('main', 'the page of the goods receipt');
  check(await noOverflow(page), `the goods receipt fits ${view.width} px`);
  await page.fill('#purchasing-receive [name="DeliveryNote"]', 'LS-88121');
  await tableFits(page, 'main', view, check, 'what is open');
  await calm(page);
  await shot('purchasing-receive-order');
  await go('[data-receive-part]');
  check(new URL(page.url()).pathname === '/purchasing/Receipts/Edit', `the draft of the goods receipt opens (${page.url()})`);
  const first = id();
  check(await page.inputValue('#doc-form [name="Input.Fields[deliveryNote]"]') === 'LS-88121', 'it has the number of the delivery note');
  await calm(page);
  await shot('purchasing-receipt-editor');
  await go('#doc-form tbody tr[data-doc-line-id] [data-doc-line-link]');
  check(await page.locator('#line-form [name="Line.UnitPrice"]').count() === 0, 'the page of a line has no price');
  await page.fill('#line-form [name="Line.Quantity"]', '4');
  await calm(page);
  await shot('purchasing-receipt-line');
  await go('#line-form [data-line-save]');
  await noPrice('#doc-form', 'the editor of the goods receipt (its history too)');
  await open(`/purchasing/Receipts/Details?id=${first}`);
  await confirmed('form[data-action="book"] button[data-confirm]');
  check(await state() === 'booked', `the goods receipt is booked (${await state()})`);
  await noPrice('[data-doc-view] .mat-table', 'the table of the goods receipt');
  check(await noOverflow(page), `the goods receipt fits ${view.width} px`);
  await calm(page);
  await shot('purchasing-receipt');

  // the order: a part came, six are open
  await open(`/purchasing/Details?id=${order}`);
  check(await state() === 'partiallyReceived', `the order is partly received (${await state()})`);
  await open(`/purchasing/OrderReceipts?id=${order}`);
  check(/10 .*4 .*6/.test(await text('[data-order-line]')), `ten ordered, four here, six open (${await text('[data-order-line]')})`);
  await tableFits(page, 'main', view, check, 'the tab of the goods receipts');
  await calm(page);
  await shot('purchasing-order-receipts');

  // the rest with one click
  await go('[data-receive]');
  await go('[data-receive-all]');
  check(new URL(page.url()).pathname === '/purchasing/Receipts/Details' && await state() === 'booked', 'one click booked the rest');
  await open(`/purchasing/Details?id=${order}`);
  check(await state() === 'received', `the order is received (${await state()})`);

  // the stock has ten, the journal names the order
  let journal = '';
  for (let i = 0; i < 30 && journal.split(`Bestellung ${number}`).length < 3; i++) {
    await page.waitForTimeout(i === 0 ? 0 : 1000);
    await open(`/stock/Movements?item=${item}&view=all`);
    journal = await text('main');
  }
  check(journal.split(`Bestellung ${number}`).length >= 3, 'the journal of the stock names the order at both goods receipts');
  await calm(page);
  await shot('purchasing-journal');
  await open(`/stock/Item?id=${item}`);
  const onHand = (await text('#stock-item-figures [data-figure="onHand"] .mat-stat__value')).replace(/[^\d,.\u2212-].*$/u, '');
  check(onHand === '10', `ten are there (${onHand})`);

  // the supplier has a tab with its orders and prices
  await open(`/purchasing/Supplier?id=${supplier}`);
  check((await text('main')).includes(number) && (await text('main')).includes('4,20'), 'the tab of the supplier has the order and the price');
  check(await noOverflow(page), `the tab of the supplier fits ${view.width} px`);
  await tableFits(page, 'main', view, check, 'the tab of the supplier');
  await calm(page);
  await shot('purchasing-supplier');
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
    // the letters only: the box of a pill around them has another top
    const broken = [...table.querySelectorAll('tbody td.mat-num')].filter(td => {
      const tops = new Set();
      const texts = document.createTreeWalker(td, NodeFilter.SHOW_TEXT);
      while (texts.nextNode()) {
        if (texts.currentNode.parentElement.closest('.mat-d-block')) {
          continue; // a line of its own below the quantity: the number of an order (W-03)
        }

        const range = document.createRange();
        range.selectNodeContents(texts.currentNode);
        [...range.getClientRects()].filter(r => r.width > 0).forEach(r => tops.add(Math.round(r.top / 8)));
      }
      return tops.size > 1;
    });
    return [...(box.scrollWidth > box.clientWidth + 1 ? [`${box.scrollWidth} of ${box.clientWidth} px`] : []), ...broken.map(td => td.textContent.trim())];
  }), scope);
  check(wrong.length === 0, `${name}: no table is wider than its card, no quantity breaks${wrong.length ? ` (${wrong.join(', ')})` : ''}`);
}
