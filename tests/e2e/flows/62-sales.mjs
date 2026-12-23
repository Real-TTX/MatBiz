// Quotes and orders (V-06): the quote of the mockup (docs/rebuild/mockups/png/04-beleg.png) written for Café Elbblick, position by position on
// their own page (6.480,00 € in the end), sent, taken over as an order, confirmed; the chain, the list and the tab of the contact show both. In
// 1360 px and in 390 px; each run writes documents of its own, so both views run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'sales-quotes', path: '/sales/Quotes', width: 1360 },
  { name: 'sales-orders', path: '/sales/Orders', width: 1360 },
  { name: 'sales-quotes-phone', path: '/sales/Quotes', width: 390 },
];

/** The positions of the mockup: item, quantity, discount; the free text comes after the fifth. */
const lines = [['A-00142', '8'], ['A-00063', '1'], ['A-00214', '2'], ['A-00118', '2'], ['L-00004', '24'], null, ['A-00045', '1', '10']];

export default async function sales({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const gross = () => text('[data-doc-total="gross"]');
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('dialog[open] button[value="ok"]')]);
  };

  for (const path of ['/sales/Quotes', '/sales/Orders', '/sales/Quotes/Edit', '/sales/Orders/Edit']) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // the list has the quotes of the demo, the one of the mockup among them
  await page.goto(`${base}/sales/Quotes`, { waitUntil: 'networkidle' });
  const row = page.locator('[data-doc-list="sales.quote"] tr', { hasText: '-0193' });
  check((await row.first().textContent())?.includes('6.480,00'), 'the list shows the quote of the mockup with 6.480,00 €');
  await tableFits(page, '[data-doc-list]', view, check, 'the list');
  await calm(page);
  await shot('sales-list');

  // a new quote: the contact brings its address, "Gültig bis" comes from the setting
  await page.goto(`${base}/sales/Quotes/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}/sales/Quotes/Edit?handler=Contacts&q=Elbblick`)).json();
  const cafe = contacts.items?.find(i => i.name.startsWith('Caf\u00e9 Elbblick'));
  check(!!cafe, 'the picker finds Café Elbblick');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), pick(page, '#doc-form [name="Input.ContactId"]', cafe.value)]);
  check(await page.inputValue('#doc-form [name="Input.ValidUntil"]') !== '', 'a new quote has its last day');
  check(await page.locator('#doc-form [name="Input.SupplyDate"], #doc-form [name="Input.DueDate"]').count() === 0, 'a quote asks for no day of supply and none to pay');
  await page.fill('#doc-form [name="Input.Subject"]', 'Beschallung Gastraum und H\u00f6recke');
  await go('#doc-form [data-doc-add]');
  const id = new URL(page.url()).searchParams.get('id');

  // each position on its own page, one after the other with "Speichern und nächste"
  for (const line of lines) {
    if (!line) {
      await page.goto(`${base}/sales/Quotes/Line?id=${id}&new=text`, { waitUntil: 'networkidle' });
      await page.fill('#line-form [name="Line.Name"]', 'Montage au\u00dferhalb der \u00d6ffnungszeiten; abgerechnet werden die Stunden laut Stundenzettel.');
      await go('#line-form [data-line-save]');
      await page.goto(`${base}/sales/Quotes/Line?id=${id}&new=item`, { waitUntil: 'networkidle' });
      continue;
    }

    const [number, quantity, discount] = line;
    const found = await (await page.request.get(`${base}/sales/Quotes/Line?handler=Items&q=${number}`)).json();
    const item = found.items?.find(i => JSON.stringify(i).includes(number));
    check(!!item, `the picker finds ${number}`);
    await pick(page, '#line-form [name="Line.ItemId"]', item.value);
    await page.waitForFunction(n => document.querySelector('#line-form [name="Line.ItemNumber"]')?.value === n, number);
    await page.fill('#line-form [name="Line.Quantity"]', quantity);
    if (discount) {
      await page.fill('#line-form [name="Line.DiscountPercent"]', discount);
      await page.waitForFunction(() => document.querySelector('[data-doc-line-amount]')?.textContent.includes('1.123,20'));
      await calm(page);
      await shot('sales-line');
      await go('#line-form [data-line-save]');
    } else {
      await go('#line-form [data-line-next]');
    }
  }

  // the discount on a round sum: 6.480,00 € as in the mockup
  if (!page.url().includes('/sales/Quotes/Edit')) {
    await page.goto(`${base}/sales/Quotes/Edit?id=${id}`, { waitUntil: 'networkidle' });
  }

  check(await page.locator('#doc-form tbody tr[data-doc-line-id]').count() === 7, 'the quote has six positions and a line of text');
  await pick(page, '#doc-form [name="Input.DiscountKind"]', 'amount');
  await page.fill('#doc-form [name="Input.Discount"]', '54,82');
  await page.fill('#doc-form [name="Input.DiscountLabel"]', 'Nachlass auf runden Endbetrag');
  await page.waitForFunction(() => document.querySelector('[data-doc-total="gross"]')?.textContent.includes('6.480,00'));
  await go('#doc-form .mat-btn-row--form button[type="submit"]:not([formaction])');
  check((await gross()).includes('6.480,00'), `the saved quote has the sum of the mockup (${await gross()})`);
  check(await noOverflow(page), `the editor with its positions fits ${view.width} px`);
  await tableFits(page, '[data-doc-lines-card]', view, check, 'the positions');
  await calm(page);
  await shot('sales-editor-top');
  await page.evaluate(() => document.querySelector('[data-doc-lines-card]').scrollIntoView({ block: 'start' }));
  await shot('sales-editor-lines');
  check(await page.locator('[data-doc-lines] tbody tr td:first-child').first().isVisible() === view.width >= 720, 'the number of a position stands in the table, not in the card of the phone');

  // sent: fixed, and now it can become an order
  const quoteView = `${base}/sales/Quotes/Details?id=${id}`;
  await page.goto(quoteView, { waitUntil: 'networkidle' });
  const quoteNumber = (await text('h1')).replace('Angebot ', '');
  check(/^AN-\d{4}-\d{4}$/.test(quoteNumber), `the draft has its number (${quoteNumber})`);
  check(await page.locator('[data-successor]').count() === 0, 'a draft is not taken over');
  await confirmed('form[data-action="send"] button[data-confirm]');
  check(await page.getAttribute('[data-doc-state]', 'data-doc-state') === 'sent', 'the quote is sent');
  check(await page.locator('form[data-action="accept"]').count() === 1 && await page.locator('form[data-action="reject"]').count() === 1, 'the answer of the customer can be taken down');
  check(await page.locator('form[data-successor="sales.order"] button').isVisible(), '"Als Auftrag übernehmen" is offered');
  check(await noOverflow(page), `the view of the quote fits ${view.width} px`);
  await tableFits(page, '[data-doc-view]', view, check, 'the view of the quote');
  await calm(page);
  await shot('sales-quote');
  await page.evaluate(() => document.querySelector('form[data-successor="sales.order"]').scrollIntoView({ block: 'center' }));
  await shot('sales-to-order');

  // taken over: the order opens with the same sum, the quote is accepted
  await go('form[data-successor="sales.order"] button');
  const orderUrl = new URL(page.url());
  check(orderUrl.pathname === '/sales/Orders/Edit', `the order opens (${page.url()})`);
  const order = orderUrl.searchParams.get('id');
  check((await gross()).includes('6.480,00'), `the order has the sum of the quote (${await gross()})`);
  check(await page.locator('#doc-form tbody tr[data-doc-line-id]').count() === 7, 'the order has the positions of the quote');
  check(await page.locator('#doc-form [name="Input.ValidUntil"]').count() === 0, 'an order has no last day');
  check(await noOverflow(page), `the editor of the order fits ${view.width} px`);
  await calm(page);
  await shot('sales-order-editor');

  // confirmed
  await page.goto(`${base}/sales/Orders/Details?id=${order}`, { waitUntil: 'networkidle' });
  const orderNumber = (await text('h1')).replace('Auftrag ', '');
  check(/^AU-\d{4}-\d{4}$/.test(orderNumber), `the order has its number (${orderNumber})`);
  await confirmed('form[data-action="confirm"] button[data-confirm]');
  check(await page.getAttribute('[data-doc-state]', 'data-doc-state') === 'confirmed', 'the order is confirmed');
  check((await gross()).includes('6.480,00'), 'its sum is still the one of the quote');
  check((await page.textContent('[data-doc-view]'))?.includes(quoteNumber), 'the order names its quote');
  check(await noOverflow(page), `the view of the order fits ${view.width} px`);
  await calm(page);
  await shot('sales-order');

  // the quote knows its order and offers no second one
  await page.goto(quoteView, { waitUntil: 'networkidle' });
  check(await page.getAttribute('[data-doc-state]', 'data-doc-state') === 'accepted', 'the quote is accepted');
  check((await page.textContent('[data-doc-view]'))?.includes(orderNumber), 'the quote names its order');
  check(await page.locator('[data-successor]').count() === 0, 'nothing is left to take over');

  // the tab of the contact has both
  await page.goto(`${base}/sales/Contact?id=${cafe.value}`, { waitUntil: 'networkidle' });
  const tab = await page.textContent('body');
  check(tab.includes(quoteNumber) && tab.includes(orderNumber), 'the tab of the contact lists the quote and the order');
  check(await noOverflow(page), `the tab of the contact fits ${view.width} px`);
  await calm(page);
  await shot('sales-contact');

  // the list of the orders
  await page.goto(`${base}/sales/Orders`, { waitUntil: 'networkidle' });
  check((await page.textContent('[data-doc-list="sales.order"]'))?.includes(orderNumber), 'the list of the orders has it');
  await calm(page);
  await shot('sales-orders');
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
