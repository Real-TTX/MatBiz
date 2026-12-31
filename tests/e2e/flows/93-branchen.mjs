// The industries "Produktion", "Gastronomie" and "Großhandel" (B-04), one step each: a new company chooses the industry (K-22), its menu speaks its words, a typical piece of work is
// done (a production order; a receipt with food and a drink; a price list for a customer), and "Heute" is looked at, in 1360 px and in 390 px without scrolling sideways. Then the
// sample company of the industry (--demo). At the end back to Klangwerk, for the flows after this one.

import crypto from 'node:crypto';

/** The README pictures of this flow (shots.mjs). */
export const shots = [];

export default async function branchen({ page, base, view, check, shot, noOverflow }) {
  const main = page.locator('main');
  const go = locator => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), (typeof locator === 'string' ? page.locator(locator).first() : locator).click()]);
  const text = async selector => (await page.locator(selector).first().textContent({ timeout: 10000 }).catch(() => ''))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
  };
  const switchTo = async name => {
    const button = page.locator('#company-menu button[role="menuitemradio"]', { hasText: name }).first();
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), button.evaluate(b => b.form.requestSubmit())]);
    check((await text('.mat-switcher__name')).includes(name), `working in ${name}`);
  };
  const picture = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    await calm(page);
    await shot(name);
  };
  const look = async (path, name) => {
    await open(path);
    await picture(name);
  };
  const save = () => go(page.locator('main form button[type="submit"]:not([formaction])').first());
  const set = (selector, value) => page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
  const id = () => new URL(page.url()).searchParams.get('id');
  const tiles = () => page.locator('[data-tile]').evaluateAll(all => all.map(t => t.getAttribute('data-tile')));

  /** One industry; when it breaks off, the others are still looked at. */
  const step = async (name, run) => {
    try {
      await run();
    } catch (error) {
      check(false, `${name} ran to its end (${error.message.split('\n')[0]})`);
    }
  };

  /** A new company with the industry; its menu has the words in this order. */
  const found = async (edition, name, short, words) => {
    await open('/Settings/Companies/Edit');
    const card = main.locator(`label[data-edition="${edition}"]`);
    check((await card.textContent())?.includes(short) === true, `${edition} is a card with its short text`);
    await card.click();
    check((await text('#edition-preview')).includes(`${name} schaltet`), `the sentence is the one of ${name}`);
    check(await main.locator('[data-edition-practice]:visible').count() === (edition === 'gastronomie' ? 1 : 0), `${edition}: only a till says that it is for practice`);
    const company = `${name} ${view.name} ${crypto.randomBytes(3).toString('hex')}`;
    await main.locator('input[name="Name"]').fill(company);
    await picture(`${edition}-new`);
    await go(main.locator('form.mat-form button[type="submit"]').first());
    await switchTo(company);
    const menu = await text('.mat-nav__scroll');
    const places = words.map(word => menu.indexOf(word));
    check(places.every((at, i) => at >= 0 && (i === 0 || at > places[i - 1])), `the menu is the one of the industry (${menu})`);
    await look('/', `${edition}-home-empty`);
    return menu;
  };
  const item = async (name, price, unit) => {
    await open('/items/Edit');
    await page.fill('main input[name="Name"]', name);
    await page.fill('main input[name="SalesPrice"]', price);
    await set('main [name="Unit"]', unit);
    await save();
    return id();
  };

  // ---------------------------------------------------------------------------------------------------- Produktion: a production order
  await step('Produktion', async () => {
    await found('produktion', 'Produktion', 'St\u00fccklisten, Fertigung', ['Verkauf', 'Fertigung', 'Fertigungsauftr\u00e4ge', 'St\u00fccklisten', 'Ware', 'Finanzen']);
    await open('/items/Edit');
    const fields = await text('main');
    check(['Zeichnungsnummer', 'Werkstoff'].every(word => fields.includes(word)), 'the item has the fields of the industry');
    await picture('produktion-item-new');
    const part = await item('Rohr 40 mm', '6', 'stueck');
    const product = await item('Gestell G1', '95', 'stueck');
    await open(`/production/Boms/Line?id=${product}`);
    await set('#bom-line [name="ComponentId"]', part);
    await page.fill('#bom-line [name="Quantity"]', '4');
    await go('#bom-line [data-line-save]');
    await open(`/production/Edit?item=${product}`);
    await page.fill('#production-form [name="Quantity"]', '3');
    await go('#production-form button[type="submit"]');
    check((await text('main')).includes('Rohr 40 mm') && (await text('body')).includes('FA-00001'), 'the first production order has its component');
    await picture('produktion-order');
    await open('/');
    check((await tiles()).slice(0, 4).join() === 'production.open,stock.value,reports.revenue,invoicing.receivables', `"Heute" starts with the production (${(await tiles()).join()})`);
    check(/\b1\b/.test(await text('[data-tile="production.open"]')), 'it counts the order');
    await picture('produktion-home');

    await switchTo('Regalwerk S\u00fcd GmbH');
    await look('/', 'regalwerk-home');
    check(/\b1\b/.test(await text('[data-tile="production.open"]')), 'one order is open');
    await look('/production', 'regalwerk-orders');
    check((await text('main')).includes('FA-00002'), 'it has two orders');
    await look('/production/Boms', 'regalwerk-boms');
    await look('/stock', 'regalwerk-stock');
    await look('/purchasing', 'regalwerk-purchases');
    await look('/items', 'regalwerk-items');
  });

  // ---------------------------------------------------------------------------------------------------- Gastronomie: a receipt with food and a drink
  await step('Gastronomie', async () => {
    await open('/Settings/Modules/Edition?id=gastronomie');
    check((await text('#edition-till-practice')).startsWith('Nur zum \u00dcben'), 'the preview says that the till is for practice');
    await picture('gastronomie-preview');
    const menu = await found('gastronomie', 'Gastronomie', 'Kasse, Chargen, MHD', ['Verkauf', 'G\u00e4ste', 'Kasse', 'Ware', 'Speisen & Getr\u00e4nke', 'Warenlager', 'Finanzen']);
    check(!/Angebote|Auftr\u00e4ge|Kunden/.test(menu), `no quotes, no orders, no customers (${menu})`);
    await open('/items/Edit');
    await picture('gastronomie-item-new');
    await main.locator('.mat-field', { hasText: 'Allergene' }).first().scrollIntoViewIfNeeded();
    await shot('gastronomie-item-allergens');
    const soup = await item('Linsensuppe', '10.70', 'portion');
    check(/7\s*%|Speisen/.test(await text('main')), 'a dish is taxed as food');
    await open('/items/Edit');
    await page.fill('main input[name="Name"]', 'Limonade');
    await page.fill('main input[name="SalesPrice"]', '5.95');
    await set('main [name="RateClass"]', 'standard');
    await save();
    check(!!soup && !!id(), 'both are on the card');
    await open('/pos');
    check(await page.locator('[data-till-practice]').count() === 1, 'the till says that it is for practice');
    await page.fill('[name="OpeningCash"]', '100,00');
    await go('#till-open button[type="submit"]');
    for (const [index, number] of ['A-00001', 'A-00002'].entries()) {
      await page.fill('#till-q', number);
      await page.press('#till-q', 'Enter');
      await page.waitForFunction(n => document.querySelectorAll('[data-till-line-open]').length === n, index + 1, { timeout: 10000 });
    }

    await page.waitForFunction(() => document.querySelector('[data-till-total]').textContent.startsWith('16,65'), null, { timeout: 10000 }).catch(() => {});
    check((await text('[data-till-total]')).startsWith('16,65'), `both prices are gross (${await text('[data-till-total]')})`);
    await page.waitForSelector('[data-till-pay]:not([disabled])', { timeout: 10000 });
    await picture('gastronomie-basket');
    await page.click('[data-till-pay]');
    await page.fill('[name="pay-amount"]', '20');
    await page.waitForSelector('[data-pay-change-row]:not([hidden])');
    await page.waitForSelector('[data-pay-finish]:not([disabled])', { timeout: 10000 });
    await page.click('[data-pay-finish]');
    await page.waitForSelector('#till-done[open]', { timeout: 15000 });
    await shot('gastronomie-sold');
    await open('/pos/Sales');
    await go(page.locator('main tbody tr a').first());
    const receipt = await text('main');
    check(/\b7\s*%/.test(receipt) && /\b19\s*%/.test(receipt), `the receipt has two rates (${receipt.slice(0, 400)})`);
    await picture('gastronomie-receipt');
    await open('/');
    check((await tiles())[0] === 'pos.today' && (await text('[data-tile="pos.today"]')).includes('16,65'), `"Heute" starts with the till (${await text('[data-tile="pos.today"]')})`);
    await picture('gastronomie-home');

    await switchTo('Caf\u00e9 Elbblick GmbH');
    await look('/', 'elbblick-home');
    check((await text('[data-tile="tracking.expiring"]')).includes('1'), 'a batch runs out');
    await look('/items', 'elbblick-items');
    await go(page.locator('main tbody tr', { hasText: 'Bagel' }).locator('a').first());
    check((await text('main')).includes('Sesamsamen'), 'a dish names its allergens');
    await picture('elbblick-item');
    await look('/pos', 'elbblick-till');
    await look('/pos/Sales', 'elbblick-receipts');
    await look('/tracking/Expiring', 'elbblick-expiring');
    await look('/contacts?role=customer', 'elbblick-guests');
    await look('/invoicing/Invoices', 'elbblick-invoices');
  });

  // ---------------------------------------------------------------------------------------------------- Großhandel: a price list for a customer
  await step('Gro\u00dfhandel', async () => {
    await found('grosshandel', 'Gro\u00dfhandel', 'Preislisten, Lagerpl\u00e4tze', ['Verkauf', 'Kunden', 'Preislisten', 'Ware', 'Finanzen']);
    await open('/contacts/Edit?role=customer');
    await page.fill('main input[name="Name"]', 'Phonohandel Beispiel');
    await page.fill('main input[name="Street"]', 'Hafenweg 3');
    await page.fill('main input[name="PostalCode"]', '24103');
    await page.fill('main input[name="City"]', 'Kiel');
    check((await text('main')).includes('Mindestbestellwert netto'), 'the contact has the fields of the industry');
    await picture('grosshandel-contact-new');
    await save();
    const customer = id();
    await open('/pricelists/Edit');
    await page.fill('#pricelist [name="Name"]', 'Fachhandel');
    await page.fill('#pricelist [name="Code"]', 'FH');
    await go('#pricelist button[type="submit"].mat-btn--primary');
    const list = id();
    await open(`/pricelists/Details?id=${list}&tab=for`);
    await go('[data-pricelist-assign]');
    await set('#pricelist-assign [name="ContactId"]', customer);
    await go('#pricelist-assign button[type="submit"].mat-btn--primary');
    check((await text('[data-pricelist-assignments]')).includes('Phonohandel Beispiel'), 'the list is for the customer');
    await picture('grosshandel-assigned');
    await open('/');
    check((await tiles()).slice(0, 4).join() === 'reports.revenue,invoicing.receivables,stock.value,pricelists.overLimit', `"Heute" starts with revenue and receivables (${(await tiles()).join()})`);
    await picture('grosshandel-home');

    await switchTo('Audiovertrieb S\u00fcd GmbH');
    await look('/', 'audiovertrieb-home');
    await look('/pricelists', 'audiovertrieb-lists');
    await look('/pricelists/Credit', 'audiovertrieb-credit');
    await look('/pricelists/Bins', 'audiovertrieb-bins');
    await look('/stock', 'audiovertrieb-stock');
    await look('/invoicing/Invoices', 'audiovertrieb-invoices');
    await go(page.locator('main tbody tr', { hasText: 'Wiener Klanghaus' }).locator('a').first());
    check(/innergemeinschaftlich/i.test(await text('main')), 'the invoice to Vienna says why it has no tax');
    await picture('audiovertrieb-invoice-vienna');
  });

  await switchTo('Klangwerk');
  await look('/Settings/Modules', 'modules');
  check(await page.locator('[data-till-practice]').count() === 1, 'the page says that the till is for practice');
  const cards = await page.locator('#editions [data-edition]').evaluateAll(all => all.map(c => c.getAttribute('data-edition')));
  check(cards.at(-1) === '' && cards.filter(c => c && !['muster', 'werkstatt'].includes(c)).join() === 'dienstleistung,handwerk,produktion,gastronomie,grosshandel', `the industries in their order (${cards.join()})`);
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
