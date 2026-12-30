// Invoices (V-09): the invoice of the mockup (docs/rebuild/mockups/png/03-rechnungen.png) in the list and in its view; a new one with two positions
// for Hotel Hafenblick, issued, its number and "gültig" on the page, PDF and XML loaded, a credit note over a part started and issued, the rest
// cancelled; the order that is billed in parts; the tab of the contact. In 1360 px and in 390 px; each run writes documents of its own, so both views
// run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'invoicing-invoices', path: '/invoicing/Invoices', width: 1360 },
  { name: 'invoicing-open', path: '/invoicing/Invoices?status=open&sort=due&dir=asc&view=all', width: 1360 },
  { name: 'invoicing-invoices-phone', path: '/invoicing/Invoices', width: 390 },
];

const list = '/invoicing/Invoices';

export default async function invoicing({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const state = () => page.getAttribute('[data-doc-state]', 'data-doc-state');
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('dialog[open] button[value="ok"]')]);
  };
  const file = async (selector, type) => {
    const response = await page.request.get(base + (await page.getAttribute(selector, 'href')));
    const body = await response.body();
    check(response.status() === 200 && (response.headers()['content-type'] ?? '').includes(type), `${selector} loads (${response.status()}, ${response.headers()['content-type']})`);
    return body;
  };

  for (const path of [list, `${list}?status=open&sort=due&dir=asc&view=all`, `${list}/Edit`]) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // the invoice of the mockup, searched for: the flows before this one write invoices too, and it may stand on the second page by now
  await page.goto(`${base}${list}?q=-0431`, { waitUntil: 'networkidle' });
  check((await page.locator('[data-doc-list] tr', { hasText: '-0431' }).first().textContent())?.includes('3.867,50'), 'the list shows the invoice of the mockup with 3.867,50 €');

  // the list: the invoices of the demo, the counts of the views
  await page.goto(base + list, { waitUntil: 'networkidle' });
  check(await page.locator('[data-view-count]').count() === 5, 'five views have their count');
  await tableFits(page, '[data-doc-list]', view, check, 'the list');
  await calm(page);
  await shot('invoicing-list');
  await page.goto(`${base}${list}?status=overdue&sort=due&dir=asc&view=all`, { waitUntil: 'networkidle' });
  check(await page.locator('[data-doc-list] tbody tr').count() > 0, 'the demo has an overdue invoice');
  await calm(page);
  await shot('invoicing-overdue');

  // the invoice of the mockup as its paper says it
  await page.goto(base + (await mockup(page, base)), { waitUntil: 'networkidle' });
  check((await text('h1')).includes('0431') && (await text('[data-invoice="open"]')).includes('3.867,50'), 'its view shows number and open amount');
  check((await text('[data-invoice-einvoice]')).includes('gültig'), 'the e-invoice is valid');
  check(await noOverflow(page), `the view fits ${view.width} px`);
  await tableFits(page, '[data-doc-view]', view, check, 'the view of the invoice');
  await calm(page);
  await shot('invoicing-invoice');
  await page.evaluate(() => [...document.querySelectorAll('[data-doc-paper], [data-doc-sums]')].find(e => e.offsetParent).scrollIntoView({ block: 'start' }));
  await shot('invoicing-paper');

  // a new invoice with two positions
  await page.goto(`${base}${list}/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}${list}/Edit?handler=Contacts&q=Hafenblick`)).json();
  const hotel = contacts.items?.find(i => i.name.startsWith('Hotel Hafenblick'));
  check(!!hotel, 'the picker finds Hotel Hafenblick');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), pick(page, '#doc-form [name="Input.ContactId"]', hotel.value)]);
  await page.fill('#doc-form [name="Input.Subject"]', 'Lautsprecher und Montage');
  await go('#doc-form [data-doc-add]');
  const id = new URL(page.url()).searchParams.get('id');
  for (const [number, quantity] of [['A-00142', '4'], ['L-00004', '2']]) {
    const found = await (await page.request.get(`${base}${list}/Line?handler=Items&q=${number}`)).json();
    const item = found.items?.find(i => JSON.stringify(i).includes(number));
    check(!!item, `the picker finds ${number}`);
    await pick(page, '#line-form [name="Line.ItemId"]', item.value);
    await page.waitForFunction(n => document.querySelector('#line-form [name="Line.ItemNumber"]')?.value === n, number);
    await page.fill('#line-form [name="Line.Quantity"]', quantity);
    await go(number === 'L-00004' ? '#line-form [data-line-save]' : '#line-form [data-line-next]');
  }

  await page.goto(`${base}${list}/Edit?id=${id}`, { waitUntil: 'networkidle' });
  check((await text('[data-doc-total="gross"]')).includes('625,94'), `4 × 89 and 2 × 85 are 625,94 € (${await text('[data-doc-total="gross"]')})`);
  check(await noOverflow(page), `the editor fits ${view.width} px`);
  await calm(page);
  await shot('invoicing-editor');

  // issued: number, e-invoice, PDF and XML
  const invoiceView = `${base}${list}/Details?id=${id}`;
  await page.goto(invoiceView, { waitUntil: 'networkidle' });
  await confirmed('form[data-action="issue"] button[data-confirm]');
  check(await state() === 'issued', 'the invoice is issued');
  const number = (await text('h1')).replace('Rechnung ', '');
  check(/^RE-\d{4}-\d{4}$/.test(number), `it has its number (${number})`);
  check((await text('[data-invoice-einvoice]')).includes('gültig'), 'its e-invoice is valid');
  check((await file('[data-doc-pdf]', 'application/pdf')).subarray(0, 4).toString() === '%PDF', 'the PDF is one');
  check((await file('[data-doc-xml]', 'xml')).toString('utf8').includes(number), 'the XML names the number');
  const paper = await page.request.get(`${base}/doc/File?handler=Preview&id=${id}&page=1`);
  check(paper.status() === 200, `the preview is there (${paper.status()})`);

  // a credit note over one of the four loudspeakers: it starts with everything, what stays is taken out
  await go('[data-invoice-credit] button');
  const credit = new URL(page.url()).searchParams.get('id');
  check(new URL(page.url()).pathname === '/invoicing/CreditNotes/Edit', `the credit note opens (${page.url()})`);
  check(await page.locator('#doc-form tbody tr[data-doc-line-id]').count() === 2, 'it starts with both positions');
  check(await noOverflow(page), `the editor of the credit note fits ${view.width} px`);
  await tableFits(page, '[data-doc-lines-card]', view, check, 'the positions of the credit note');
  await calm(page);
  await shot('invoicing-credit-editor');
  await go('#doc-form tbody tr[data-doc-line-id]:first-child [data-doc-line-link]');
  await page.fill('#line-form [name="Line.Quantity"]', '1');
  // the amount beside the title follows what was typed, with the sign of a credit note
  await page.waitForFunction(() => /^[-\u2212]\s*89,00/.test(document.querySelector('[data-doc-line-amount]')?.textContent.trim() ?? ''), null, { timeout: 10000 }).catch(() => {});
  const lineAmount = (await page.locator('[data-doc-line-amount]').first().textContent()).trim();
  check(/^[-\u2212]\s*89,00/.test(lineAmount), `one piece typed gives back its price (${lineAmount})`);
  await calm(page);
  await shot('invoicing-credit-line');
  await go('#line-form [data-line-save]');
  await page.goto(`${base}/invoicing/CreditNotes/Edit?id=${credit}`, { waitUntil: 'networkidle' });
  await go('#doc-form tbody tr[data-doc-line-id]:last-child [data-doc-line-link]');
  await confirmed('#line-form [data-confirm]');
  await page.goto(`${base}/invoicing/CreditNotes/Details?id=${credit}`, { waitUntil: 'networkidle' });
  check((await text('[data-doc-total="gross"]')).includes('105,91'), `one loudspeaker is 105,91 € (${await text('[data-doc-total="gross"]')})`);
  await confirmed('form[data-action="issue"] button[data-confirm]');
  check(/GS-\d{4}-\d{4}/.test(await text('h1')) && await state() === 'issued', `the credit note is issued (${await text('h1')})`);
  check(await page.locator('form[data-action]').count() === 0, 'nothing leads on from it');
  await calm(page);
  await shot('invoicing-credit-note');

  // the invoice owes that much less; then the rest is cancelled
  await page.goto(invoiceView, { waitUntil: 'networkidle' });
  check((await text('[data-invoice="credited"]')).includes('105,91') && (await text('[data-invoice="open"]')).includes('520,03'), 'the invoice owes 520,03 € now');
  await page.fill('#reason-cancel', 'Auftrag storniert');
  await confirmed('form[data-action="cancel"] button[data-confirm]');
  check(await state() === 'cancelled', 'the invoice is cancelled');
  check((await text('[data-invoice="open"]')).includes('0,00'), 'nothing of it is open');
  check(((await page.textContent('[data-doc-view]'))?.match(/GS-\d{4}-\d{4}/g) ?? []).length >= 2, 'the chain names both credit notes');
  await calm(page);
  await shot('invoicing-cancelled');

  // the tab of the contact
  await page.goto(`${base}/invoicing/Contact?id=${hotel.value}`, { waitUntil: 'networkidle' });
  check((await page.textContent('[data-invoicing-contact]'))?.includes(number), 'the tab of the contact lists the invoice');
  check(await noOverflow(page), `the tab of the contact fits ${view.width} px`);
  await tableFits(page, '[data-invoicing-contact]', view, check, 'the tab of the contact');
  await calm(page);
  await shot('invoicing-contact');
}

/** The address of the view of the mockup's invoice. */
async function mockup(page, base) {
  const found = await (await page.request.get(`${base}/api/apps/v1/invoicing/invoices?q=-0431`)).json().catch(() => null);
  const id = found?.items?.[0]?.id;
  if (id) {
    return `/invoicing/Invoices/Details?id=${id}`;
  }

  await page.goto(`${base}/invoicing/Invoices?q=-0431`, { waitUntil: 'networkidle' });
  return page.getAttribute('[data-doc-list] tbody a[href*="Details"]', 'href');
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
