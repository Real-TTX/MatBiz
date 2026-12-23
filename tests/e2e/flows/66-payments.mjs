// Payments and dunning (V-10): an invoice paid in two parts, the rest with its cash discount; an overdue invoice confirmed in the dunning run, its letter opened as a PDF; the invoice list
// says "Zahlungserinnerung"; it is paid with a fee on top; then the open items, a payment, the contact and the dunning levels. In 1360 px and in 390 px; each run writes invoices of its own, so both views run side by
// side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'payments-open-items', path: '/payments/OpenItems', width: 1360 },
  { name: 'payments-dunning', path: '/payments/Dunning', width: 1360 },
  { name: 'payments-open-items-phone', path: '/payments/OpenItems', width: 390 },
];

const items = '/payments/OpenItems';
const invoices = '/invoicing/Invoices';

export default async function payments({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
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

  // the open items: the demo has overdue ones, and the views have their counts
  await open(items);
  check((await look(page)) === 'airy', `${items} has data-look="airy"`);
  check(await page.locator('[data-open-items] tbody tr').count() > 0, 'the demo has open items');
  await tableFits(page, '[data-open-items]', view, check, 'the open items');
  await picture('payments-open-items');

  // an invoice over 238,00 € of five days ago with 2 % cash discount within ten days: 100,00 € first
  const paid = await invoice(page, base, go, { days: 5, discount: true, name: 'Lautsprecher', price: '200' });
  await page.goto(paid.href, { waitUntil: 'networkidle' });
  await go('a[href*="/payments/Payments/New?item="]');
  check(await page.inputValue('[name="Amount"]') === '233,24', `the amount is the one within the discount (${await page.inputValue('[name="Amount"]')})`);
  await page.fill('[name="Amount"]', '100');
  check(await noOverflow(page), `the form of the payment fits ${view.width} px`);
  await picture('payments-new');
  await go('#payment-form button[type="submit"]');
  check((await text('[data-proposal-item]')).includes('138,00'), 'the check says what stays open');
  await tableFits(page, '#payment-book', view, check, 'the check of the payment');
  await go('#payment-do');
  check((await text('[data-payment="amount"]')).includes('100,00'), 'the payment is booked');
  await owes(page, paid.href, '138,00');
  check((await text('[data-invoice="open"]')).includes('138,00'), `the invoice owes 138,00 € (${await text('[data-invoice="open"]')})`);

  // the rest, less the discount of the rest: settled
  await go('a[href*="/payments/Payments/New?item="]');
  check(await page.inputValue('[name="Amount"]') === '135,24', `the rest within the discount (${await page.inputValue('[name="Amount"]')})`);
  await go('#payment-form button[type="submit"]');
  check((await text('[data-proposal-item]')).includes('2,76'), 'the check names the discount');
  await picture('payments-check');
  await go('#payment-do');
  await tableFits(page, 'main', view, check, 'the payment');
  await picture('payments-payment');
  await owes(page, paid.href, '0,00');
  check(/^0,00/.test(await text('[data-invoice="open"]')), `nothing of the invoice is open (${await text('[data-invoice="open"]')})`);
  check(await page.getAttribute('[data-doc-state]', 'data-doc-state') === 'paid', 'the invoice is paid');
  await open(`/payments/Document?id=${paid.id}`);
  check((await text('[data-item="discount"]')).includes('2,76'), 'the item says the discount');
  await tableFits(page, '[data-bookings]', view, check, 'the bookings of the item');
  await picture('payments-item');

  // an invoice that is overdue for four weeks: ticked alone and confirmed
  const late = await invoice(page, base, go, { days: 42, name: 'Montage', price: '150' });
  await open('/payments/Dunning');
  check(await page.locator('[data-dunning-contact]').count() > 0, 'the run proposes letters');
  await picture('payments-dunning');
  const own = page.locator('label.mat-check', { hasText: late.number }).locator('input[name="Items"]');
  check(await own.count() === 1 && await own.isChecked(), `the run proposes ${late.number}`);
  for (const box of await page.locator('input[name="Items"]').all()) {
    await box.setChecked(false);
  }

  await own.check();
  await go('#dunning-do');
  check(new URL(page.url()).pathname === '/payments/Dunning/Notice', `the letter opens (${page.url()})`);
  const heading = await text('h1');
  check(/^Zahlungserinnerung MA-\d{4}-\d{4}$/.test(heading), `it has its number (${heading})`);
  check((await text('[data-notice="total"]')).includes('178,50'), `it asks for 178,50 € (${await text('[data-notice="total"]')})`);
  check(await noOverflow(page), `the letter fits ${view.width} px`);
  await tableFits(page, '[data-notice]', view, check, 'the invoices of the letter');
  await picture('payments-notice');
  const pdf = await page.request.get(base + (await page.getAttribute('[data-notice-pdf]', 'href')));
  check(pdf.status() === 200 && (await pdf.body()).subarray(0, 4).toString() === '%PDF', `the letter is a PDF (${pdf.status()})`);

  // the invoice list and the invoice say so
  const row = () => page.locator('[data-doc-list] tbody tr', { hasText: late.number }).first().textContent();
  await page.goto(`${base}${invoices}?q=${late.number}`, { waitUntil: 'networkidle' });
  for (let round = 0; round < 20 && !(await row())?.includes('Zahlungserinnerung'); round++) {
    await page.waitForTimeout(500);
    await page.reload({ waitUntil: 'networkidle' });
  }

  check((await row())?.includes('Zahlungserinnerung'), 'the invoice list says "Zahlungserinnerung"');
  await picture('payments-invoice-dunned');

  // its item: the letter, a block with its reason
  await open(`/payments/Document?id=${late.id}`);
  check((await text('[data-notices]')).includes(heading.split(' ')[1]), 'the item names its letter');
  await go('[data-item-block]');
  await page.fill('[name="Reason"]', 'Ratenzahlung vereinbart');
  check(await noOverflow(page), `the block fits ${view.width} px`);
  await go('#payment-block button[type="submit"]');
  check((await text('[data-item="block"]')).includes('Ratenzahlung'), 'the item is blocked');
  await picture('payments-blocked');

  // paid with 1,50 € on top: what is left is booked as a dunning fee and is no credit of the customer
  await go('a[href*="/payments/Payments/New?item="]');
  await page.fill('[name="Amount"]', '180');
  await go('#payment-form button[type="submit"]');
  await go('#payment-do');
  await picture('payments-rest');
  await go('[data-payment-fee]');
  await page.fill('[name="Amount"]', '1,50');
  check(await noOverflow(page), `the fee fits ${view.width} px`);
  await picture('payments-fee');
  await go('#payment-fee button[type="submit"]');
  check((await text('body')).includes('Mahngebühr gebucht'), 'the fee is booked');
  check(await page.locator('[data-payment-fee]').count() === 0, 'nothing is left of the payment');

  // what is left: the lists, the levels and one of them, the tab of the contact
  for (const [path, scope, name] of [
    ['/payments/Payments', 'main', 'payments-payments'],
    ['/payments/Dunning/Notices', '[data-notices]', 'payments-notices'],
    ['/payments/Dunning/Levels', 'main', 'payments-levels'],
    [`/payments/Contact?id=${late.contact}`, 'main', 'payments-contact'],
  ]) {
    await open(path);
    await tableFits(page, scope, view, check, path);
    await picture(name);
  }

  await open('/payments/Dunning/Level?place=2');
  check(await page.inputValue('[name="Name"]') === '1. Mahnung', 'the second level is "1. Mahnung"');
  await picture('payments-level');
}

/** An issued invoice for Hotel Hafenblick over one line, `days` old; with 2 % cash discount for ten days when asked. */
async function invoice(page, base, go, { days, discount, name, price }) {
  await page.goto(`${base}${invoices}/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}${invoices}/Edit?handler=Contacts&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contact)]);
  const day = new Date(Date.now() - days * 86400000);
  const local = [day.getFullYear(), day.getMonth() + 1, day.getDate()].map(n => String(n).padStart(2, '0')).join('-');
  await set(page, '#doc-form [name="Input.DocumentDate"]', local);
  if (discount) {
    await set(page, '#doc-form [name="Input.PaymentTerm"]', 'custom');
    await set(page, '#doc-form [name="Input.PaymentTermDays"]', '14');
    await set(page, '#doc-form [name="Input.CashDiscountPercent"]', '2');
    await set(page, '#doc-form [name="Input.CashDiscountDays"]', '10');
  }

  await go('#doc-form [data-doc-add]');
  const id = new URL(page.url()).searchParams.get('id');
  await page.fill('#line-form [name="Line.Name"]', name);
  await page.fill('#line-form [name="Line.Quantity"]', '1');
  await page.fill('#line-form [name="Line.UnitPrice"]', price);
  await go('#line-form [data-line-save]');
  const href = `${base}${invoices}/Details?id=${id}`;
  await page.goto(href, { waitUntil: 'networkidle' });
  await page.click('form[data-action="issue"] button[data-confirm]');
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await go('dialog[open] button[value="ok"]');
  const number = ((await page.textContent('h1')) ?? '').replace('Rechnung', '').trim();
  return { id, href, contact, number };
}

/** Opens an invoice until it says `open`: the payments tell it by an event, a moment later. */
async function owes(page, href, open) {
  await page.goto(href, { waitUntil: 'networkidle' });
  for (let round = 0; round < 20 && !(await page.textContent('[data-invoice="open"]'))?.trim().startsWith(open); round++) {
    await page.waitForTimeout(500);
    await page.reload({ waitUntil: 'networkidle' });
  }

  // a page that was read while the payment was being booked may show the new amount beside the old state
  await page.reload({ waitUntil: 'networkidle' });
}

/** Sets `value` in a field as a person or its picker does. */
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
