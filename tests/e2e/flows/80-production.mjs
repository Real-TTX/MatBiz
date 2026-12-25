// Production (E-08): an article gets a bill of materials, component by component ("Speichern und nächste"). An order holds its components, is started, takes a little more of one
// than planned, and is reported as done in two parts; the pieces have serial numbers, so the form asks for them. The stock has the pieces and less components. One report is taken
// back with a reason, another order is cancelled. In 1360 px and in 390 px; each run brings items of its own.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'production', path: '/production', width: 1360 },
  { name: 'production-boms', path: '/production/Boms', width: 1360 },
  { name: 'production-phone', path: '/production', width: 390 },
];

export default async function production({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => ((await page.textContent(selector)) ?? '').replace(/\s+/g, ' ').trim();
  const id = () => new URL(page.url()).searchParams.get('id');
  const at = () => new URL(page.url()).pathname;
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
  };
  const picture = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await rowsFit(page), `${name}: the buttons stay inside the page`);
    check(await page.locator('table input:not([type="hidden"]):not([type="checkbox"])').count() === 0, `${name}: nothing is typed inside a table`);
    await tableFits(page, 'main', view, check, name);
    await calm(page);
    await shot('production-' + name);
  };
  const mark = `${view.width}-${Date.now().toString(36).slice(-5)}`.toUpperCase();

  // the module is an extension, and the server that runs does not know that the demo switched it on
  for (const module of ['production', 'tracking']) {
    await open('/Settings/Modules');
    if (!await page.locator(`main form[data-module="${module}"] input[type="checkbox"]`).isChecked()) {
      await go(`main form[data-module="${module}"] .mat-switch`);
    }

    check(await page.locator(`main form[data-module="${module}"] input[type="checkbox"]`).isChecked(), `${module} is on`);
  }

  await open('/production');
  check((await look(page)) === 'airy', '/production has data-look="airy"');
  check((await text('[data-production]')).includes('FA-00001'), 'the list has the orders of the demo');
  await picture('list');
  await open('/production/Boms');
  await picture('boms');

  // three items: the article has serial numbers, the components lie there
  const make = async (name, stock, cost) => {
    await open('/items/Edit');
    await page.fill('main input[name="Name"]', name);
    await page.fill('main input[name="SalesPrice"]', '100');
    await go('main form button[type="submit"]:not([formaction])');
    const found = (await (await page.request.get(`${base}/production/Boms?handler=Items&q=${encodeURIComponent(name)}`)).json()).items;
    check(found.length === 1, `the picker finds ${name} (${JSON.stringify(found)})`);
    if (stock) {
      await open(`/stock/Book?item=${found[0].value}`);
      await page.fill('#stock-book [name="Quantity"]', stock);
      await page.fill('#stock-book [name="UnitCost"]', cost);
      await go('#stock-book [data-stock-save]');
    }

    return { name, id: found[0].value };
  };
  const speaker = await make(`Standbox ${mark}`);
  const chassis = await make(`Chassis ${mark}`, '20', '12,50');
  const board = await make(`Weiche ${mark}`, '10', '8');
  await open(`/tracking/Item?id=${speaker.id}`);
  await page.check('#tracking-setup [name="Mode"][value="Serial"]', { force: true });
  await go('#tracking-setup button[type="submit"]');

  // the bill: the article, then a component on each page
  await open('/production/Boms/Edit');
  await picture('bom-new');
  await set(page, '#bom-item [name="id"]', speaker.id);
  await go('#bom-item button[type="submit"]');
  check(id() === speaker.id, `the bill of the article opens (${page.url()})`);
  await picture('bom-empty');
  await go('[data-bom-add]');
  await set(page, '#bom-line [name="ComponentId"]', chassis.id);
  await page.fill('#bom-line [name="Quantity"]', '2');
  await picture('bom-line');
  await go('#bom-line [data-line-next]');
  check(at() === '/production/Boms/Line', `"Speichern und nächste" opens the next one (${page.url()})`);
  await set(page, '#bom-line [name="ComponentId"]', board.id);
  await page.fill('#bom-line [name="Quantity"]', '1');
  await go('#bom-line [data-line-save]');
  check(await page.locator('[data-bom-line]').count() === 2, 'the bill has two components');
  check(/33,00/.test(await text('[data-bom-cost]')), `a piece costs its components (${await text('[data-bom-cost]')})`);
  await picture('bom');
  await go('[data-bom-line] a');
  check(await page.locator('#bom-line [data-line-remove]').count() === 1, 'a component can be taken out');
  await picture('bom-line-edit');

  // the article is no component of its component
  await open(`/production/Boms/Line?id=${chassis.id}`);
  await set(page, '#bom-line [name="ComponentId"]', speaker.id);
  await page.fill('#bom-line [name="Quantity"]', '1');
  await go('#bom-line [data-line-save]');
  check((await text('#bom-line')).includes('enthält selbst'), 'a circle is refused at the component');
  await picture('bom-circle');

  // the order, from the article
  await open(`/production/ItemBom?id=${speaker.id}`);
  await picture('item-bom');
  await open(`/production/Edit?item=${speaker.id}`);
  await page.fill('#production-form [name="Quantity"]', '3');
  await picture('order-new');
  await go('#production-form button[type="submit"]');
  const order = id();
  check((await text(`[data-production-components]`)).includes(chassis.name), 'the order has the components of the bill');
  await picture('order-planned');
  await go('[data-production-start]');
  await go('[data-production-components] tbody tr:nth-of-type(1) [data-actual] a');
  await page.fill('#production-actual [name="Quantity"]', '7');
  await picture('order-component');
  await go('#production-actual button[type="submit"]');
  check(/^7/.test(await text('[data-production-components] tbody tr:nth-of-type(1) [data-actual]')), 'the order takes seven');

  // more than ordered takes more, and the form says so before it reports; then two of three, with their numbers; without them the form says so
  await go('[data-production-complete]');
  check(/^7/.test(await text(`[data-take="${chassis.id}"]`)), 'the form says what is taken');
  await page.fill('#production-complete [name="Quantity"]', '4');
  await go('#production-complete button[type="submit"]');
  check(await page.locator('[data-production-look="more"]').count() === 1 && /^4/.test(await text(`[data-take="${board.id}"]`)), 'more pieces take more, and nothing is reported yet');
  await picture('complete-more');
  await page.fill('#production-complete [name="Quantity"]', '2');
  await go('#production-complete button[type="submit"]');
  check(at() === '/production/Complete' && await page.locator('#production-complete .mat-form-summary, #production-complete [aria-invalid="true"]').count() > 0, 'pieces with serial numbers need them');
  await page.fill('#production-complete textarea[name="Ext[tracking.numbers.serials]"]', `SB-${mark}-1\nSB-${mark}-2`);
  await picture('complete');
  await go('#production-complete button[type="submit"]');
  check(at() === '/production/Details', `the order opens again (${page.url()})`);
  check(await page.locator('[data-output="Booked"]').count() === 1, 'the pieces are booked');
  check((await text('[data-fact="made"]')).startsWith('2 von 3'), `two of three are done (${await text('[data-fact="made"]')})`);
  check((await text('[data-output-numbers]')).includes(`SB-${mark}-2`), 'the report names the serial numbers');
  await picture('order-started');

  // the last one ends the order
  await go('[data-production-complete]');
  await page.fill('#production-complete textarea[name="Ext[tracking.numbers.serials]"]', `SB-${mark}-3`);
  await go('#production-complete button[type="submit"]');
  check(await page.locator('[data-production-facts] [data-state="Completed"]').count() === 1, 'the order is done');
  await picture('order-done');
  await open(`/stock/Item?id=${chassis.id}`);
  check(/^13/.test(await text('[data-figure="available"] .mat-stat__value')), `seven left the stock (${await text('[data-figure="available"]')})`);

  // one report is taken back
  await open(`/production/Details?id=${order}`);
  await go('[data-output]:last-of-type [data-output-reverse]');
  await page.fill('#production-cancel [name="Reason"]', 'Kratzer im Lack');
  await picture('reverse');
  await go('#production-cancel button[type="submit"]');
  check(await page.locator('[data-output="Reversed"]').count() === 1, 'the report is taken back');
  check(await page.locator('[data-production-facts] [data-state="Started"]').count() === 1, 'the order is in progress again');
  await picture('order-reversed');

  // the rest is not made any more; what is left goes back into the stock unless somebody says it was used up
  await go('[data-production-close]');
  check(await page.locator('#production-close [name="Material"][value="back"]').isChecked(), 'the rest goes back into the stock by default');
  check((await text('#production-close [data-left]')).includes(chassis.name), 'the page says what is left');
  await picture('close');
  await page.check('#production-close [name="Material"][value="used"]', { force: true });
  await go('#production-close button[type="submit"]');
  check(await page.locator('[data-production-facts] [data-state="Completed"]').count() === 1 && await page.locator('[data-output-used]').count() === 1, 'the order is done, and the rest was used up');
  await picture('order-closed');

  // another one is given up
  await open(`/production/Edit?item=${speaker.id}`);
  await page.fill('#production-form [name="Quantity"]', '50');
  await go('#production-form button[type="submit"]');
  check(await page.locator('[data-component] .mat-pill--error').count() === 2, 'the order says which components are missing');
  await picture('order-short');
  await go('[data-production-cancel]');
  await picture('cancel');
  await page.click('#production-cancel button[type="submit"]');
  check(at() === '/production/Cancel' && await page.locator('#production-cancel [name$="Reason"]:invalid').count() === 1, 'giving an order up needs a reason');
  await page.fill('#production-cancel [name="Reason"]', 'Kunde hat storniert');
  await go('#production-cancel button[type="submit"]');
  check((await text('[data-production-reason]')).includes('Kunde hat storniert'), 'the order says why');
  await open(`/production/ItemOrders?id=${speaker.id}`);
  await picture('item-orders');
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

/** Whether every row of buttons ends where the page ends (nothing in its margin). */
function rowsFit(page) {
  return page.evaluate(() => [...document.querySelectorAll('main .mat-btn-row')].every(row =>
    [...row.children].every(b => b.getBoundingClientRect().right <= row.getBoundingClientRect().right + 1)));
}
