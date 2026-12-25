// Serial numbers and batches (E-02): an item gets serial numbers, another one batches. "Alles angekommen" leads to a draft that asks for the numbers; they are typed at the line,
// one in each row, then the goods are booked. A delivery note proposes the batch that expires first and names the pieces; its paper prints them. The page of a number says where it
// came from and who has it. A booking by hand without numbers waits under "Offen" and gets them on its own page; a batch is blocked with a reason and released. In 1360 px and in
// 390 px; each run brings items and documents of its own.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'tracking-batches', path: '/tracking/Batches', width: 1360 },
  { name: 'tracking-serials', path: '/tracking/Serials', width: 1360 },
  { name: 'tracking-serials-phone', path: '/tracking/Serials', width: 390 },
];

export default async function tracking({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => ((await page.textContent(selector)) ?? '').replace(/\s+/g, ' ').trim();
  const id = () => new URL(page.url()).searchParams.get('id');
  const at = () => new URL(page.url()).pathname;
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
  };
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  };
  const picture = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"]):not([type="checkbox"])').count() === 0, `${name}: nothing is typed inside a table`);
    await tableFits(page, 'main', view, check, name);
    await calm(page);
    await shot('tracking-' + name);
  };
  const mark = `${view.width}-${Date.now().toString(36).slice(-5)}`.toUpperCase();
  const day = days => new Date(Date.now() + days * 86400000).toISOString().slice(0, 10);

  // the module is an extension, and the server that runs does not know that the demo switched it on (the other view may have done it already)
  await open('/Settings/Modules');
  if (!await page.locator('main form[data-module="tracking"] input[type="checkbox"]').isChecked()) {
    await go('main form[data-module="tracking"] .mat-switch');
  }

  check(await page.locator('main form[data-module="tracking"] input[type="checkbox"]').isChecked(), 'serial numbers and batches are on');

  // every page with the data of the demo
  await open('/tracking/Batches');
  check((await look(page)) === 'airy', '/tracking/Batches has data-look="airy"');
  check((await text('[data-batches]')).includes('KL-2609'), 'the list has the batches of the demo');
  await picture('batches');
  await open('/tracking/Serials');
  check((await text('[data-serials]')).includes('ST-26-0117'), 'the list has the serial numbers of the demo');
  await picture('serials');
  await open('/tracking/Batches/Edit');
  await picture('batch-new');

  // an item with serial numbers, one with batches and a date
  const make = async (name, mode, number) => {
    await open('/items/Edit');
    await page.fill('main input[name="Name"]', name);
    await page.fill('main input[name="SalesPrice"]', '100');
    await go('main form button[type="submit"]:not([formaction])');
    const found = (await (await page.request.get(`${base}/stock?handler=Items&q=${encodeURIComponent(name)}`)).json()).items;
    check(found.length === 1, `the picker finds ${name} (${JSON.stringify(found)})`);
    await open(`/tracking/Item?id=${found[0].value}`);
    await page.check(`#tracking-setup [name="Mode"][value="${mode}"]`, { force: true });
    if (mode === 'Batch') {
      await page.check('#tracking-setup input[type="checkbox"][name="BestBeforeRequired"]', { force: true });
    }

    await picture(`item-${number}`);
    await go('#tracking-setup button[type="submit"]');
    check(await page.locator(`#tracking-setup [name="Mode"][value="${mode}"]`).isChecked(), `${name} is tracked by ${mode}`);
    return found[0].value;
  };
  const amplifier = { name: `Endstufe ${mark}`, id: '' };
  const cleaner = { name: `Kontaktspray ${mark}`, id: '' };
  amplifier.id = await make(amplifier.name, 'Serial', 'serial');
  cleaner.id = await make(cleaner.name, 'Batch', 'batch');

  // an order at the supplier over both
  const supplier = (await (await page.request.get(`${base}/purchasing/Edit?handler=Contacts&q=`)).json()).items[0].value;
  await open('/purchasing/Edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', supplier)]);
  const addLine = async (form, item, quantity, price) => {
    await go('#doc-form [data-doc-add]');
    await set(page, '#line-form [name="Line.ItemId"]', item.id);
    await page.waitForFunction(n => document.querySelector('#line-form [name="Line.Name"]')?.value.includes(n), item.name);
    await page.fill('#line-form [name="Line.Quantity"]', quantity);
    if (price) {
      await page.fill('#line-form [name="Line.UnitPrice"]', price);
    }

    const document = id();
    await go('#line-form [data-line-save]');
    await open(`${form}/Edit?id=${document}`);
    return document;
  };
  await addLine('/purchasing', amplifier, '3', '40');
  const order = await addLine('/purchasing', cleaner, '12', '4');
  await open(`/purchasing/Details?id=${order}`);
  await confirmed('form[data-action="place"] button[data-confirm]');

  // "Alles angekommen" asks for the numbers: a draft, a line, one number in each row
  await open(`/purchasing/Receive?id=${order}`);
  await go('[data-receive-all]');
  check(at() === '/purchasing/Receipts/Edit', `a receipt that needs numbers opens as a draft (${page.url()})`);
  const receipt = id();
  await picture('receipt-draft');
  await go('#doc-form tbody tr[data-doc-line-id]:nth-of-type(1) [data-doc-line-link]');
  const numbers = [1, 2, 3].map(n => `ES-${mark}-${n}`);
  await page.fill('#line-form textarea[name="Line.Ext[tracking.numbers.serials]"]', numbers.join('\n'));
  await picture('receipt-serials');
  await go('#line-form [data-line-save]');
  await open(`/purchasing/Receipts/Edit?id=${receipt}`);
  await go('#doc-form tbody tr[data-doc-line-id]:nth-of-type(2) [data-doc-line-link]');
  const [soon, late] = [`KS-${mark}-A`, `KS-${mark}-B`];
  await page.fill('#line-form [name="Line.Ext[tracking.numbers.batch1]"]', late);
  await page.fill('#line-form [name="Line.Ext[tracking.numbers.quantity1]"]', '8');
  await set(page, '#line-form [name="Line.Ext[tracking.numbers.bestBefore1]"]', day(300));
  await page.fill('#line-form [name="Line.Ext[tracking.numbers.batch2]"]', soon);
  await set(page, '#line-form [name="Line.Ext[tracking.numbers.bestBefore2]"]', day(12));
  await picture('receipt-batches');
  await go('#line-form [data-line-save]');
  await open(`/purchasing/Receipts/Details?id=${receipt}`);
  await confirmed('form[data-action="book"] button[data-confirm]');
  check(await page.getAttribute('[data-doc-state]', 'data-doc-state') === 'booked', 'the goods are booked in');
  const receiptNumber = (await text('h1')).match(/[A-Z]+-\d{4}-\d{4}/)?.[0];

  // the numbers are there as soon as the event of the stock came
  const until = async (path, selector, wanted) => {
    let found = '';
    for (let i = 0; i < 30 && !found.includes(wanted); i++) {
      await page.waitForTimeout(i === 0 ? 0 : 1000);
      await open(path);
      found = await text(selector);
    }

    check(found.includes(wanted), `${path} shows ${wanted}`);
  };
  await until(`/tracking/Item?id=${amplifier.id}`, 'main', numbers[2]);
  await picture('item-numbers');
  await until('/tracking/Expiring', '[data-expiring-batches]', soon);
  check(!(await text('[data-expiring-batches]')).includes(late), 'what lasts is not in the list of what expires');
  await picture('expiring');

  // a delivery note: what expires first is proposed, the pieces are named
  const contacts = await (await page.request.get(`${base}/sales/Orders/Edit?handler=Contacts&q=Elbblick`)).json();
  await open('/sales/Orders/Edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contacts.items[0].value)]);
  await addLine('/sales/Orders', amplifier, '2');
  const sold = await addLine('/sales/Orders', cleaner, '6');
  await open(`/sales/Orders/Details?id=${sold}`);
  await confirmed('form[data-action="confirm"] button[data-confirm]');
  await open(`/sales/OrderDeliveries?id=${sold}`);
  await go('[data-delivery-new]');
  const delivery = id();
  await go('#doc-form tbody tr[data-doc-line-id]:nth-of-type(1) [data-doc-line-link]');
  check((await text('#line-form')).includes(numbers[0]), 'the line says which pieces are there');
  await page.fill('#line-form textarea[name="Line.Ext[tracking.numbers.serials]"]', `${numbers[0]}\n${numbers[2]}`);
  await picture('delivery-serials');
  await go('#line-form [data-line-save]');
  await open(`/sales/Deliveries/Edit?id=${delivery}`);
  await go('#doc-form tbody tr[data-doc-line-id]:nth-of-type(2) [data-doc-line-link]');
  check(await page.inputValue('#line-form [name="Line.Ext[tracking.numbers.batch1]"]') === soon, 'the batch that expires first is proposed');
  check(await page.inputValue('#line-form [name="Line.Ext[tracking.numbers.batch2]"]') === late, 'the rest comes from the next one');
  await picture('delivery-batches');
  await go('#line-form [data-line-save]');
  await open(`/sales/Deliveries/Details?id=${delivery}`);
  await confirmed('form[data-action="issue"] button[data-confirm]');
  check(await page.getAttribute('[data-doc-state]', 'data-doc-state') === 'issued', 'the delivery note is issued');
  const deliveryNumber = (await text('h1')).replace('Lieferschein ', '');

  // who has it, and where it came from
  await until(`/tracking/Serials?q=${numbers[0]}&view=all`, '[data-serials] tbody', 'Ausgeliefert');
  await go(`[data-serials] a:has-text("${numbers[0]}")`);
  check((await text('[data-steps="issued"]')).includes(deliveryNumber) && (await text('[data-steps="issued"]')).includes('Elbblick'), 'the number names its delivery note and its customer');
  check((await text('[data-steps="received"]')).includes(receiptNumber), 'and the goods receipt it came with');
  await picture('serial');
  await open(`/tracking/Batches?q=${soon}&view=all`);
  await go(`[data-batches] a:has-text("${soon}")`);
  const batch = id();
  check((await text('[data-steps="issued"]')).includes('Elbblick'), 'the batch names everybody it went to');
  const file = await page.request.get(base + (await page.getAttribute('[data-recipients]', 'href')));
  check(file.status() === 200 && (await file.text()).includes(deliveryNumber), 'the file of the recipients names the delivery note');
  await picture('batch');

  // blocked with a reason, released
  await go('[data-batch-block]');
  await page.fill('#batch-block [name="Reason"]', 'Rückruf des Lieferanten');
  await picture('batch-block');
  await go('#batch-block button[type="submit"]');
  check((await text('[data-batch-blocked]')).includes('Rückruf'), 'the batch is blocked and says why');
  await picture('batch-blocked');
  await go('#batch-unblock button[type="submit"]');
  check(await page.locator('[data-batch-blocked]').count() === 0, 'it is released');

  // a booking by hand without numbers: it waits, and its page names them
  await open(`/stock/Book?item=${cleaner.id}`);
  await page.check('#stock-book [name="Kind"][value="Issue"]', { force: true });
  await page.fill('#stock-book [name="Quantity"]', '2');
  await go('#stock-book [data-stock-save]');
  await until('/tracking/Open', '[data-open-assignments]', cleaner.name);
  await picture('open');
  await go(`[data-open-assignments] a:has-text("${cleaner.name}")`);
  check(await page.inputValue('#tracking-assign [name="Batches[0].Number"]') === late, `what is left is proposed (${await page.inputValue('#tracking-assign [name="Batches[0].Number"]')})`);
  await picture('assign-batch');
  await go('#tracking-assign button[type="submit"]');
  check(at() === '/tracking/Open' && !(await text('main')).includes(cleaner.name), 'nothing of it waits any more');

  // an item chosen in the form: its fields come first, with everything that was typed, and only then it is booked
  await open('/stock/Book');
  await set(page, '#stock-book [name="item"]', amplifier.id);
  await page.fill('#stock-book [name="Quantity"]', '1');
  await page.fill('#stock-book [name="Note"]', 'aus dem Regal');
  await go('#stock-book [data-stock-save]');
  check(await page.locator('[data-stock-new-fields]').count() === 1 && await page.locator('#stock-book [name="Ext[tracking.numbers.serials]"]').count() === 1, 'the form asks for the numbers of the chosen item');
  check(await page.inputValue('#stock-book [name="Quantity"]') === '1' && await page.inputValue('#stock-book [name="Note"]') === 'aus dem Regal', 'and keeps what was typed');
  await picture('book-fields');
  await go('#stock-book [data-stock-save]');
  await until('/tracking/Open', '[data-open-assignments]', amplifier.name);
  await go(`[data-open-assignments] a:has-text("${amplifier.name}")`);
  await page.fill('#tracking-assign [name="Serials"]', numbers[1]);
  await go('#tracking-assign button[type="submit"]');
  check(at() === '/tracking/Assign' && (await text('main')).includes(`${numbers[1]} ist schon auf Lager.`), 'a number that is there already is refused with its reason');
  await page.fill('#tracking-assign [name="Serials"]', `ES-${mark}-4`);
  await picture('assign-serial');
  await go('#tracking-assign button[type="submit"]');
  check(at() === '/tracking/Open' && !(await text('main')).includes(amplifier.name), 'the piece has its number');
  await open(`/tracking/Batches/Details?id=${batch}`);
}

async function set(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('input', { bubbles: true }));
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

/** At 1360 px no table of `scope` is wider than its card, and no amount breaks into two lines; at 390 px nothing of a table is cut off. */
async function tableFits(page, scope, view, check, name) {
  if (view.width < 720) {
    const cut = await page.evaluate(sel => [...document.querySelectorAll(`${sel} table`)].flatMap(table => {
      const right = (table.closest('.mat-table-wrap') ?? table.parentElement).getBoundingClientRect().right;
      return [...table.querySelectorAll('td *')].filter(e => e.getBoundingClientRect().width > 1 && e.getBoundingClientRect().right > right + 1).map(e => e.textContent.trim());
    }), scope);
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
  check(wrong.length === 0, `${name}: no table is wider than its card, no amount breaks${wrong.length ? ` (${wrong.join(', ')})` : ''}`);
}
