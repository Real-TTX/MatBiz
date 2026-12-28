// The industry "Handwerk" (B-03): a new company chooses it (K-22), its menu has the area "Baustellen" right after the sales, a customer with the certificate, an item sold by the
// running metre and the first building site with the fields of the industry are made, "Heute" counts it, in 1360 px and in 390 px without scrolling sideways. Then a look at its sample
// company „Elektro Brandt GmbH" (--demo). At the end back to Klangwerk, for the flows after this one.

import crypto from 'node:crypto';

/** The README pictures of this flow (shots.mjs). */
export const shots = [];

const projects = /\bProjekt\w*/;

export default async function handwerk({ page, base, view, check, shot, noOverflow }) {
  const main = page.locator('main');
  const go = locator => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), locator.click()]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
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
    await calm(page);
    await shot(name);
  };
  const save = () => go(page.locator('main form button[type="submit"]:not([formaction])').first());
  const pick = (selector, value) => page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
  const id = () => new URL(page.url()).searchParams.get('id');

  // ---------------------------------------------------------------------------------------------------- a company with the industry
  await open('/Settings/Companies/Edit');
  const card = main.locator('label[data-edition="handwerk"]');
  check((await card.textContent())?.includes('Aufma\u00df, Baustellen, \u00a7 13b') === true, 'the industry is a card with its short text');
  await card.click();
  check((await main.locator('#edition-preview').textContent())?.includes('Handwerk schaltet 11 Module ein') === true, 'the sentence names its eleven modules');
  const company = `Zunft ${view.name} ${crypto.randomBytes(3).toString('hex')}`;
  await main.locator('input[name="Name"]').fill(company);
  await picture('handwerk-new');
  await go(main.locator('form.mat-form button[type="submit"]').first());
  await switchTo(company);
  check((await page.locator('.mat-switcher small').first().textContent())?.includes('Branche: Handwerk') === true, 'the company says its industry');

  const menu = await text('.mat-nav__scroll');
  const places = ['Verkauf', 'Baustellen', 'Aufma\u00df', 'Zeiten', 'Bauvorhaben intern', 'Artikel & Leistungen', 'Lager'].map(word => menu.indexOf(word));
  check(places.every((at, i) => at >= 0 && (i === 0 || at > places[i - 1])), `the menu is the one of a trade (${menu})`);
  check(!projects.test(menu), 'the menu speaks of no projects');

  // the first look, before anything is there
  await open('/');
  await picture('handwerk-home-empty');
  await open('/site');
  await picture('handwerk-sites-empty');
  await open('/projects/Times');
  await picture('handwerk-times-empty');

  // ---------------------------------------------------------------------------------------------------- its work
  await open('/items/Edit');
  await page.fill('main input[name="Name"]', 'Kabelkanal');
  await page.fill('main input[name="SalesPrice"]', '12,50');
  check((await main.locator('.mat-field', { has: page.locator('[name="Unit"]') }).innerHTML()).includes('lfm'), 'the running metre can be chosen');
  await pick('main [name="Unit"]', 'lfm');
  await save();
  check((await text('main')).includes('A-00001'), 'the item has the first number of the goods');

  await open('/contacts/Edit?role=customer');
  await page.fill('main input[name="Name"]', 'Bau Beispiel GmbH');
  await page.fill('main input[name="Street"]', 'Elbchaussee 211');
  await page.fill('main input[name="PostalCode"]', '22605');
  await page.fill('main input[name="City"]', 'Hamburg');
  check((await text('main')).includes('Freistellungsbescheinigung \u00a7 48b'), 'the contact has the fields of the industry');
  await picture('handwerk-contact-new');
  await save();
  const customer = id();

  await open('/site/Edit');
  await page.fill('#site-form [name="Name"]', 'Neubau Halle 3');
  await pick('#site-form [name="ContactId"]', customer);
  const form = await text('main');
  check(['Gewerk', 'Bauleitung vor Ort', 'Zugang'].every(word => form.includes(word)), 'the site has the fields of the industry');
  await page.locator('#site-form .mat-field', { hasText: 'Bauleitung vor Ort' }).locator('input').first().fill('Frau Beispiel');
  await picture('handwerk-site-new');
  await page.locator('#site-form .mat-field', { hasText: 'Bauleitung vor Ort' }).scrollIntoViewIfNeeded();
  await shot('handwerk-site-new-fields');
  await go(page.locator('#site-form button[type="submit"].mat-btn--primary'));
  const site = await text('main');
  check(/BV-\d{4}-001/.test(await text('body')), 'it has the first number of the year');
  check(site.includes('Frau Beispiel'), 'the site shows what was entered in the field of the industry');
  check(await noOverflow(page), `the site fits ${view.width} px`);
  await picture('handwerk-site');
  await go(page.locator('[data-site-status="Running"]').first());

  await open('/');
  const tiles = await page.locator('[data-tile]').evaluateAll(all => all.map(t => t.getAttribute('data-tile')));
  check(tiles.slice(0, 4).join() === 'reports.revenue,invoicing.receivables,site.running,projects.hours', `"Heute" starts with the four figures (${tiles.join()})`);
  check(/Laufende Baustellen\D*1\b/.test(await text('[data-tile="site.running"]')), `it counts the site (${await text('[data-tile="site.running"]')})`);
  check(!projects.test(await text('main')), '"Heute" speaks of no projects');
  await picture('handwerk-home');

  // ---------------------------------------------------------------------------------------------------- the sample company
  await switchTo('Elektro Brandt GmbH');
  await open('/');
  await picture('brandt-home');
  await open('/site');
  check(await page.locator('[data-sites] tbody tr').count() >= 6, 'its sites');
  await picture('brandt-sites');
  await go(page.locator('[data-sites] tbody tr', { hasText: 'Kita Sonnenweg' }).locator('a').first());
  check(await noOverflow(page), `the site fits ${view.width} px`);
  await picture('brandt-site');
  await open('/site/Measurements');
  await picture('brandt-sheets');
  await open('/projects/Times');
  check((await text('h1')).startsWith('Zeiten'), `the hours are called "Zeiten" (${await text('h1')})`);
  await picture('brandt-times');
  await open('/projects');
  check(!projects.test(await text('main')), 'the internal ones are no projects');
  await picture('brandt-projects');
  await open('/items');
  await picture('brandt-items');
  await open('/invoicing/Invoices');
  await picture('brandt-invoices');
  await go(page.locator('main tbody tr', { hasText: 'Hansebau' }).locator('a').first());
  check((await text('main')).includes('Steuerschuldnerschaft'), 'the invoice to the builder says who owes the tax');
  check(await noOverflow(page), `it fits ${view.width} px`);
  await picture('brandt-invoice-builder');
  await open('/invoicing/Invoices');
  await go(page.locator('main tbody tr', { hasText: 'Sommer' }).locator('a').first());
  check((await text('main')).includes('652,12'), 'the invoice to the private customer says the share of labour');
  await picture('brandt-invoice-private');

  await switchTo('Klangwerk');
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
