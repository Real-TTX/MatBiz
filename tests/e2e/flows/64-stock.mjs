// The stock (W-01): the stocks of the demo with their figures, a new location, a receipt by hand, an order that holds goods as soon as it is
// confirmed, a transfer into the new location, a reorder level, and a stocktake of that location counted item by item on a page of its own
// ("Speichern und nächste") and posted. In 1360 px and in 390 px. Each run brings an item and a location of its own, so both views run side by
// side on one database, and it leaves no open stocktake and no order that holds anything behind.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'stock', path: '/stock', width: 1360 },
  { name: 'stock-journal', path: '/stock/Movements', width: 1360 },
  { name: 'stock-phone', path: '/stock', width: 390 },
];

export default async function stock({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const open = path => page.goto(base + path, { waitUntil: 'networkidle' });
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const figure = async name => (await text(`#stock-item-figures [data-figure="${name}"] .mat-stat__value`)).replace(/[^\d,.\u2212-].*$/u, '');
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('dialog[open] button[value="ok"]')]);
  };
  const mark = `${view.width}-${Date.now().toString(36).slice(-5)}`.toUpperCase();

  for (const path of ['/stock', '/stock/Movements', '/stock/Locations', '/stock/Locations/Edit', '/stock/Stocktakes', '/stock/Stocktakes/Edit', '/stock/Book', '/stock/Transfer', '/stock/Count']) {
    const response = await open(path);
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
    await tableFits(page, 'main', view, check, path);
  }

  // the overview: the goods of the demo, the figures, a location by one click
  await open('/stock');
  check(await page.locator('#stock-figures .mat-stat').count() === 4, 'four figures: value, items, reserved, below the reorder level');
  check((await text('#stock-figures [data-figure="value"]')).includes('\u20ac'), 'the value of the stock stands there');
  check((await text('main')).includes('A-00142'), 'the list has an item of the demo');
  check(await page.locator('#stock-latest [data-movement]').count() > 0, 'the last movements stand beside it');
  await calm(page);
  await shot('stock-overview');
  await go('#stock-locations [data-location="WS"]');
  check(await page.locator('#stock-locations .is-active[data-location="WS"]').count() === 1, 'one location is chosen');
  await calm(page);
  await shot('stock-location');

  // a location of this run
  await open('/stock/Locations');
  await go('[data-location-new]');
  await page.fill('#stock-location [name="Name"]', `Messelager ${mark}`);
  await page.fill('#stock-location [name="Code"]', `m-${mark}`);
  await calm(page);
  await shot('stock-location-new');
  await go('#stock-location button[type="submit"]:not([formaction])');
  check((await text('#stock-location-list')).includes(`M-${mark}`), 'the new location is in the list, its short name in capitals');
  await calm(page);
  await shot('stock-locations');

  // an item of this run, then a receipt by hand
  const name = `Lautsprecherkabel ${mark}`;
  await open('/items/Edit');
  await page.fill('main input[name="Name"]', name);
  await page.fill('main input[name="SalesPrice"]', '19.90');
  await go('main form button[type="submit"]:not([formaction])');
  const found = (await (await page.request.get(`${base}/stock?handler=Items&q=${encodeURIComponent(name)}`)).json()).items;
  check(found?.length === 1, `the picker finds the new item (${JSON.stringify(found)})`);
  const item = found[0].value;
  await open(`/stock/Book?item=${item}`);
  check(await page.locator('#stock-book [name="UnitCost"]').isVisible(), 'a receipt asks what the goods cost');
  await page.check('#stock-book [name="Kind"][value="Issue"]', { force: true });
  check(!await page.locator('#stock-book [name="UnitCost"]').isVisible(), 'an issue does not');
  await page.fill('#stock-book [name="Quantity"]', '3');
  await go('#stock-book [data-stock-save]');
  check((await text('#stock-book')).includes('nur 0'), 'more than there is does not go out by hand');
  await page.check('#stock-book [name="Kind"][value="Receipt"]', { force: true });
  await page.fill('#stock-book [name="Quantity"]', '12');
  await page.fill('#stock-book [name="UnitCost"]', '8,50');
  await calm(page);
  await shot('stock-book');
  await go('#stock-book [data-stock-save]');
  check(await figure('onHand') === '12' && await figure('available') === '12', `12 are there (${await figure('onHand')} / ${await figure('available')})`);
  check((await text('#stock-item-figures [data-figure="value"]')).includes('102,00'), 'their value is 102,00 \u20ac');

  // an order of five: confirmed, it holds them
  const contacts = await (await page.request.get(`${base}/sales/Orders/Edit?handler=Contacts&q=Elbblick`)).json();
  await open('/sales/Orders/Edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), pick(page, '#doc-form [name="Input.ContactId"]', contacts.items[0].value)]);
  await go('#doc-form [data-doc-add]');
  const order = new URL(page.url()).searchParams.get('id');
  await pick(page, '#line-form [name="Line.ItemId"]', item);
  await page.waitForFunction(n => document.querySelector('#line-form [name="Line.Name"]')?.value.includes(n), mark);
  await page.fill('#line-form [name="Line.Quantity"]', '5');
  await go('#line-form [data-line-save]');
  await open(`/sales/Orders/Details?id=${order}`);
  const number = (await text('h1')).replace('Auftrag ', '');
  await confirmed('form[data-action="confirm"] button[data-confirm]');
  const holds = async quantity => {
    for (let i = 0; i < 30; i++) {
      await open(`/stock/Item?id=${item}`);
      if (await figure('reserved') === quantity) {
        return true;
      }
      await page.waitForTimeout(1000);
    }
    return false;
  };
  check(await holds('5'), `the confirmed order holds five (${await figure('reserved')})`);
  check(await figure('onHand') === '12' && await figure('available') === '7', `12 are there, 7 are free (${await figure('onHand')} / ${await figure('available')})`);
  check((await text('#stock-item-reservations')).includes(number), 'the reservation names its order');

  // a transfer into the new location
  await go('#stock-item-actions [data-stock-transfer]');
  const target = await choice(page, '#stock-transfer [name="to"]', mark);
  check(!!target, 'the new location can be chosen');
  await pick(page, '#stock-transfer [name="to"]', target);
  await page.fill('#stock-transfer [name="Quantity"]', '4');
  await page.fill('#stock-transfer [name="Note"]', 'Für den Messestand');
  await calm(page);
  await shot('stock-transfer');
  await go('#stock-transfer [data-stock-save]');
  check((await text(`#stock-item-locations [data-location="M-${mark}"]`)).includes('4'), 'four lie in the new location');
  check(await figure('onHand') === '12', 'altogether it is as much as before');
  check((await text('#stock-item-movements')).split('Für den Messestand').length === 3, 'both lines of the transfer show its note');

  // the count of one item starts where most of it lies
  await go('#stock-item-actions [data-stock-count]');
  check(await page.inputValue('#stock-count [name="location"]') === await choice(page, '#stock-count [name="location"]', 'Hauptlager'), 'eight of twelve lie in the main location: it is chosen');
  await page.fill('#stock-count [name="Counted"]', '8');
  await calm(page);
  await shot('stock-count');
  await go('#stock-count button[type="submit"]:not([formaction])');
  check((await text('#stock-count')).includes('8'), 'what the books say already books nothing');
  await open(`/stock/Item?id=${item}`);

  // a reorder level on its own page
  await go('#stock-item-actions [data-stock-reorder]');
  await page.fill('#stock-reorder [name="ReorderLevel"]', '15');
  await page.fill('#stock-reorder [name="TargetLevel"]', '20');
  await calm(page);
  await shot('stock-reorder');
  await go('#stock-reorder button[type="submit"]:not([formaction])');
  check(await figure('reorder') === '15', 'the reorder level is stored');
  check(await page.locator('#stock-item-figures [data-figure="reorder"].mat-stat--warning').count() === 1, '12 of 15: below the reorder level');
  check(await noOverflow(page), `the stock of an item fits ${view.width} px`);
  await tableFits(page, 'main', view, check, 'the stock of an item');
  await calm(page);
  await shot('stock-item');

  // the stocktake of the new location: its list is only read, the count has a page of its own
  await open('/stock/Stocktakes');
  await go('[data-stocktake-new]');
  await pick(page, '#stocktake-start [name="LocationId"]', target);
  await go('#stocktake-start button[type="submit"]');
  check((await text('#stocktake-figures [data-figure="counted"]')).includes('0 / 1'), 'one item waits to be counted');
  check(await page.locator('#stocktake-lines input').count() === 0, 'the list of the stocktake has no field');
  await go('#stocktake-actions [data-stocktake-count]');
  check((await text('[data-expected]')).startsWith('4'), 'the page of the line says what the books expect');
  await page.fill('#stocktake-line [name="Counted"]', '3');
  await tableFits(page, 'main', view, check, 'the page of a line');
  await calm(page);
  await shot('stock-count-line');
  await go('#stocktake-line [data-count-next]');
  check(new URL(page.url()).pathname === '/stock/Stocktakes/Edit', 'after the last one the list is back');
  check((await text('#stocktake-figures [data-figure="differences"]')).includes('1'), 'one item differs');
  check(await noOverflow(page), `a stocktake fits ${view.width} px`);
  await tableFits(page, 'main', view, check, 'a stocktake');
  await calm(page);
  await shot('stock-stocktake');
  await confirmed('#stocktake-actions [data-stocktake-post]');
  check(await page.locator('#stocktake-actions').count() === 0, 'a posted stocktake has nothing left to do');
  await open('/stock/Stocktakes');
  await calm(page);
  await shot('stock-stocktakes');

  // the new location is given up again: its goods go back, then nobody books there any more
  await open(`/stock/Transfer?item=${item}`);
  await pick(page, '#stock-transfer [name="from"]', target);
  await pick(page, '#stock-transfer [name="to"]', await choice(page, '#stock-transfer [name="to"]', 'Hauptlager'));
  await page.fill('#stock-transfer [name="Quantity"]', '3');
  await go('#stock-transfer [data-stock-save]');
  await open(`/stock/Locations/Edit?id=${target}`);
  await page.uncheck('#stock-location [name="IsActive"][type="checkbox"]', { force: true });
  await go('#stock-location button[type="submit"]:not([formaction])');
  await open('/stock');
  check(await page.locator(`#stock-locations [data-location="M-${mark}"]`).count() === 0, 'a location out of use is offered no more');

  // the journal knows all of it; the order goes, and lets go of its goods
  await open(`/stock/Movements?q=${encodeURIComponent(mark)}&view=all`);
  const journal = await text('main');
  check(['Zugang', 'Umbuchung', 'Korrektur'].every(kind => journal.includes(kind)), 'the journal has the receipt, the transfer and the count');
  await tableFits(page, 'main', view, check, 'the journal');
  await calm(page);
  await shot('stock-journal');

  // the movements of one item, whatever its number was, and every address of the list stays with it
  await open(`/stock/Movements?item=${item}&view=all`);
  check(await page.locator('main tbody tr').count() === 6, `six movements of the item (${await page.locator('main tbody tr').count()})`);
  const lost = await page.evaluate(id => [...document.querySelectorAll('main .mat-list a[href^="/stock/Movements"]')].map(a => a.getAttribute('href')).filter(href => !href.includes(`item=${id}`)), item);
  check(lost.length === 0, `no address of the list forgets the item${lost.length ? ` (${lost.join(', ')})` : ''}`);
  check(await noOverflow(page), `the movements of an item fit ${view.width} px`);
  await tableFits(page, 'main', view, check, 'the movements of an item');
  await calm(page);
  await shot('stock-journal-item');
  await open(`/sales/Orders/Details?id=${order}`);
  await cancel(page);
  check(await holds('0'), 'the cancelled order holds nothing any more');
  check(await figure('onHand') === '11' && await figure('available') === '11', `11 are there and free (${await figure('onHand')} / ${await figure('available')})`);
}

/** Cancels the order on screen, with a reason. */
async function cancel(page) {
  const form = page.locator('form[data-action="cancel"]').first();
  if (await form.locator('[name="reason"]').count() > 0) {
    await form.locator('[name="reason"]').fill('Test');
  }
  const gone = page.waitForNavigation({ waitUntil: 'networkidle' });
  await form.locator('button[type="submit"]').click();
  if (await form.locator('button[data-confirm]').count() > 0) {
    await page.click('dialog[open] button[value="ok"]');
  }
  await gone;
}

/** Chooses `value` in a field as its picker does. */
async function pick(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

/** The value behind the words `label` in a select or in a picker of MatUi. */
async function choice(page, selector, label) {
  return page.evaluate(([sel, words]) => {
    const field = document.querySelector(sel);
    const options = [...((field.closest('.mat-field') ?? field.parentElement).querySelectorAll('option, [data-value]'))];
    const found = options.find(option => option.textContent.includes(words));
    return found ? (found.getAttribute('data-value') ?? found.value ?? null) : null;
  }, [selector, label]);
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
