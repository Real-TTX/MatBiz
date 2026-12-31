// The whole sales chain (V-12) in a company of its own that starts empty: contact, items, quote, order, two part invoices with PDF and e-invoice, mail and link, payments, a reminder,
// a cancellation, an XRechnung; then the module payments off and on, a person who may not issue, the same pages in English. In 1360 px and in 390 px, each with a company of its own, at the
// end back to Klangwerk. MATBIZ_EINVOICE_OUT keeps the XML files; MATBIZ_KOSIT (a folder with validator.jar and config/) sends them through the validator of the KoSIT as well.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import zlib from 'node:zlib';
import { sink } from './68-dispatch.mjs';

/** The address behind the first row of a list that names `text`. */
const row = (list, text) => async ({ page, base }) => {
  await page.goto(base + list, { waitUntil: 'networkidle' });
  return page.locator('main tbody tr', { hasText: text }).first().locator('a[href*="id="]').first().getAttribute('href');
};

/** The address behind `selector` on the page `from` leads to. */
const behind = (from, selector) => async context => {
  await context.page.goto(context.base + await from(context), { waitUntil: 'networkidle' });
  return context.page.locator(selector).first().getAttribute('href');
};

const mockup = row('/invoicing/Invoices?q=-0431', '-0431');

/** The pictures of the README, in the order of the chain (shots.mjs): the sample company Klangwerk. */
export const shots = [
  { name: 'heute', path: '/', width: 1360 },
  { name: 'heute-dunkel', path: '/', width: 1360, dark: true },
  { name: 'kontakte', path: '/contacts?role=customer', width: 1360 },
  { name: 'kontakt', path: row('/contacts?q=Hafenblick', 'Hotel Hafenblick'), width: 1360 },
  { name: 'artikel', path: row('/items?q=A-00142', 'A-00142'), width: 1360 },
  { name: 'angebot-bearbeiten', path: async context => (await row('/sales/Quotes', 'Entwurf')(context)).replace('/Details', '/Edit'), width: 1360 },
  { name: 'auftrag', path: row('/sales/Orders', 'Best\u00e4tigt'), width: 1360 },
  { name: 'rechnungen', path: '/invoicing/Invoices', width: 1360 },
  { name: 'rechnung', path: mockup, width: 1360 },
  { name: 'freigabeseite', path: sharePage, width: 1360 },
  { name: 'zahlung-erfassen', path: behind(mockup, 'a[href*="/payments/Payments/New?item="]'), width: 1360 },
  { name: 'offene-posten', path: '/payments/OpenItems', width: 1360 },
  { name: 'mahnlauf', path: '/payments/Dunning', width: 1360 },
  { name: 'mahnschreiben', path: row('/payments/Dunning/Notices', '2. Mahnung'), width: 1360 },
  { name: 'module', path: '/Settings/Modules', width: 1360 },
  { name: 'heute-handy', path: '/', width: 390 },
  { name: 'rechnungen-handy', path: '/invoicing/Invoices', width: 390, dark: true },
  { name: 'rechnung-handy', path: mockup, width: 390 },
];

const invoices = '/invoicing/Invoices';

/** Words a heading of the English pages would only have in German. */
const german = /[\u00e4\u00f6\u00fc\u00df]|\b(Rechnung\w*|Kunde\w*|Datum|Betrag|Summe\w*|Verlauf|Positionen|Zahlung\w*|Offen|Angebot\w*|Auftrag\w*|Beleg\w*|Menge|Preis|Steuer|Vorschau|N\w*chste\w*|und|oder|von)\b/;

let server;

export default async function salesChain({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator(selector).first().click()]);
  const text = async selector => (await page.locator(selector).first().textContent())?.replace(/\s+/g, ' ').trim() ?? '';
  const id = () => new URL(page.url()).searchParams.get('id');
  const state = () => page.getAttribute('[data-doc-state]', 'data-doc-state');
  const open = async address => {
    const response = await page.goto(base + address, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${address} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${address} fits ${view.width} px`);
    check(await page.locator('main table input:not([type="hidden"]):not([type="checkbox"])').count() === 0, `${address}: nothing is typed inside a table`);
  };
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  };
  const act = action => confirmed(`form[data-action="${action}"] button[data-confirm]`);
  const save = () => go('main form button[type="submit"]:not([formaction])');
  const fill = async values => {
    for (const [name, value] of Object.entries(values)) {
      await page.fill(`main form [name="${name}"]`, value);
    }
  };
  const picture = async name => {
    await calm(page);
    await shot(`chain-${name}`);
  };
  const file = async (kind, document) => {
    const response = await page.request.get(`${base}/doc/File?id=${document}&kind=${kind}`);
    check(response.status() === 200, `the ${kind.toUpperCase()} loads (${response.status()})`);
    return response.body();
  };
  const switchTo = async name => {
    const button = page.locator('#company-menu button[role="menuitemradio"]', { hasText: name }).first();
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), button.evaluate(b => b.form.requestSubmit())]);
    check((await text('.mat-switcher__name')).includes(name), `working in ${name}`);
  };

  // ------------------------------------------------------------------------------------------------------------- the company, empty
  const mark = crypto.randomBytes(3).toString('hex');
  const company = `Kette ${view.name} ${mark}`;
  await open('/Settings/Companies/Edit');
  await page.locator('main label[data-edition=""]').click();
  await page.fill('main input[name="Name"]', company);
  await save();
  await switchTo(company);
  await open('/Company');
  await fill({
    Street: 'Kai 1', PostalCode: '22767', City: 'Hamburg', Email: 'rechnung@kette.example', Phone: '+49 40 5550100', ContactName: 'Mara Klang', ContactPhone: '+49 40 5550101', ContactEmail: 'mara@kette.example',
  });
  await save();
  await open('/Company/Tax');
  await fill({ TaxNumber: '27/123/45678', VatId: 'DE305511829' });
  await save();
  await open('/Company/Bank/Edit');
  await fill({ Label: 'Hausbank', Iban: 'DE89 3704 0044 0532 0130 00' });
  await save();

  // ------------------------------------------------------------------------------------------------------------- contact and items
  const contact = async values => {
    await open('/contacts/Edit?role=customer');
    await fill(values);
    await save();
    check(new URL(page.url()).pathname === '/contacts/Details', `${values.Name} is saved (${page.url()})`);
    return id();
  };
  const hotel = await contact({
    Name: 'Hotel Hafenblick KG', Street: 'Am Sandtorkai 7', PostalCode: '20457', City: 'Hamburg', Email: `hotel-${mark}@hafenblick.example`, VatId: 'DE811204735', PaymentTermDays: '14',
  });
  await picture('contact');
  const items = {};
  for (const [name, kind, price, rate] of [['Deckenlautsprecher', 'Goods', '149', 'standard'], ['Handbuch Raumakustik', 'Goods', '25', 'reduced'], ['Montage', 'Service', '80', 'standard']]) {
    await open('/items/Edit');
    await set(page, 'main [name="Kind"]', kind);
    await fill({ Name: name, SalesPrice: price });
    await set(page, 'main [name="RateClass"]', rate);
    await save();
    check((await text('main')).includes(name) && !page.url().includes('/Edit'), `${name} is saved (${page.url()})`);
    items[name] = id();
  }

  // ------------------------------------------------------------------------------------------------------------- the quote
  await open('/sales/Quotes/Edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', hotel)]);
  await page.fill('#doc-form [name="Input.Subject"]', 'Beschallung Fr\u00fchst\u00fccksraum');
  await terms(page);
  await go('#doc-form [data-doc-add]');
  const quote = id();
  for (const [name, quantity, discount] of [['Deckenlautsprecher', '10'], ['Handbuch Raumakustik', '4'], ['Montage', '6', '10']]) {
    await set(page, '#line-form [name="Line.ItemId"]', items[name]);
    await page.waitForFunction(n => document.querySelector('#line-form [name="Line.Name"]')?.value === n, name);
    await page.fill('#line-form [name="Line.Quantity"]', quantity);
    if (discount) {
      await page.fill('#line-form [name="Line.DiscountPercent"]', discount);
    }

    await go(discount ? '#line-form [data-line-save]' : '#line-form [data-line-next]');
  }

  await open(`/sales/Quotes/Edit?id=${quote}`);
  const totals = await text('[data-doc-totals]');
  check(['2.022,00', '365,18', '7,00', '2.394,18'].every(sum => totals.includes(sum)), `the sums per rate: 365,18 at 19 %, 7,00 at 7 % (${totals})`);
  await picture('quote-editor');
  await open(`/sales/Quotes/Details?id=${quote}`);
  await act('send');
  check(await state() === 'sent', 'the quote is sent');
  check(/2\s*%/.test(await text('[data-doc-term]')), `the quote names the cash discount (${await text('[data-doc-term]')})`);
  const quoteNumber = (await text('h1')).replace('Angebot ', '');
  check((await file('pdf', quote)).subarray(0, 5).toString() === '%PDF-', 'the quote is a PDF');

  // ------------------------------------------------------------------------------------------------------------- the order
  await go('form[data-successor="sales.order"] button');
  const order = id();
  await open(`/sales/Orders/Details?id=${order}`);
  await act('confirm');
  check(await state() === 'confirmed', 'the order is confirmed');
  const orderNumber = (await text('h1')).replace('Auftrag ', '');
  check((await text('[data-doc-chain]')).includes(quoteNumber), 'the chain of the order names the quote');
  await open(`/sales/Quotes/Details?id=${quote}`);
  check(await state() === 'accepted' && (await text('[data-doc-chain]')).includes(orderNumber), 'the quote is accepted, its chain names the order');

  // ------------------------------------------------------------------------------------------------------------- a part, too much, the rest
  const line = async (document, position) => {
    await page.goto(`${base}${invoices}/Edit?id=${document}`, { waitUntil: 'networkidle' });
    await go(`#doc-form tbody tr[data-doc-line-id]:nth-child(${position}) [data-doc-line-link]`);
  };
  const issue = async document => {
    await open(`${invoices}/Details?id=${document}`);
    await act('issue');
    check(await state() === 'issued', 'the invoice is issued');
    return (await text('h1')).replace('Rechnung ', '');
  };
  await open(`/sales/Orders/Details?id=${order}`);
  await go('form[data-successor="invoicing.invoice"] button');
  const part = id();
  await line(part, 3);
  await confirmed('#line-form [data-confirm]');
  await line(part, 1);
  await page.fill('#line-form [name="Line.Quantity"]', '4');
  await go('#line-form [data-line-save]');
  const first = await issue(part);
  check(/^RE-\d{4}-0001$/.test(first), `it has the first number (${first})`);
  check((await text('[data-invoice="payable"]')).includes('816,24'), `it is over 816,24 € (${await text('[data-invoice="payable"]')})`);
  check((await text('[data-invoice-einvoice]')).includes('g\u00fcltig'), 'its e-invoice is valid');
  await picture('invoice');
  const pdf = await file('pdf', part);
  const xml = (await file('xml', part)).toString('utf8');
  check(pdfHas(pdf, 'factur-x.xml'), 'the PDF carries factur-x.xml');
  check([first, '696.00', '816.24', 'urn:cen.eu:en16931:2017'].every(word => xml.includes(word)), 'the XML names number, sums and EN 16931');

  await open(`/sales/Orders/Details?id=${order}`);
  await go('form[data-successor="invoicing.invoice"] button');
  const rest = id();
  check(await page.locator('#doc-form tbody tr[data-doc-line-id]').count() === 2, 'the rest are two positions');
  await line(rest, 1);
  await page.fill('#line-form [name="Line.Quantity"]', '7');
  await page.locator('#line-form [data-line-save]').first().click();
  await page.waitForLoadState('networkidle');
  await page.goto(`${base}${invoices}/Details?id=${rest}`, { waitUntil: 'networkidle' });
  const refused = page.locator('[data-doc-problems], .mat-alert--danger, .mat-form-summary');
  if (await page.locator('form[data-action="issue"] button').count() > 0 && await refused.count() === 0) {
    await act('issue');
  }

  check(await state() === 'draft' && (await text('main')).includes('gr\u00f6\u00dfer als die offene Menge'), `seven of six are refused (${await refused.allTextContents()})`);
  await picture('too-much');
  await line(rest, 1);
  await page.fill('#line-form [name="Line.Quantity"]', '6');
  await go('#line-form [data-line-save]');
  const second = await issue(rest);
  check(second === first.replace(/0001$/, '0002'), `the rest has the next number (${second})`);
  check((await text('[data-invoice="payable"]')).includes('1.577,94'), 'both invoices together are the order');

  // ------------------------------------------------------------------------------------------------------------- sent, and shown by a link
  server ??= await sink();
  await open('/Settings/Mail');
  await page.fill('#mail-server input[name="Host"]', '127.0.0.1');
  await page.fill('#mail-server input[name="Port"]', String(server.port));
  await set(page, '#mail-server [name="Security"]', 'None');
  await page.fill('#mail-server input[name="FromAddress"]', 'rechnung@klangwerk.test');
  await go('#mail-server button[type="submit"]');
  await publicAddress(page, base);
  await open(`/doc/Send?id=${part}`);
  const to = `hotel-${mark}@hafenblick.example`;
  check(await page.inputValue('[name="To"]') === to, `the mail goes to the address of the contact (${await page.inputValue('[name="To"]')})`);
  await go('#doc-send button[type="submit"]');
  for (let round = 0; round < 90 && await page.getAttribute('[data-dispatch]', 'data-dispatch') === 'Waiting'; round++) {
    await page.waitForTimeout(1000);
    await page.reload({ waitUntil: 'networkidle' });
  }

  check(await page.getAttribute('[data-dispatch]', 'data-dispatch') === 'Sent', `the mail went out (${await text('[data-dispatch]')})`);
  const mail = server.mails.find(m => m.includes(to));
  check(mail?.includes(`Rechnung-${first}.pdf`) === true, 'the mail server has it, with the PDF');
  await open(`/doc/Share?id=${part}`);
  await go('#doc-share button[type="submit"]');
  const link = await page.getAttribute('[data-share-link]', 'data-copy') ?? '';
  await stranger(page, view, async other => {
    const answer = await other.goto(link, { waitUntil: 'networkidle' });
    check(answer?.status() === 200 && ((await other.textContent('h1')) ?? '').includes(first), `the link opens without a sign-in (${answer?.status()})`);
    check(await noOverflow(other), `the page of the link fits ${view.width} px`);
  });

  // ------------------------------------------------------------------------------------------------------------- paid in parts, taken back, booked anew
  const owes = async (document, amount) => {
    await page.goto(`${base}${invoices}/Details?id=${document}`, { waitUntil: 'networkidle' });
    for (let round = 0; round < 40 && !(await text('[data-invoice="open"]')).startsWith(amount); round++) {
      await page.waitForTimeout(500);
      await page.reload({ waitUntil: 'networkidle' });
    }

    await page.reload({ waitUntil: 'networkidle' });
    check((await text('[data-invoice="open"]')).startsWith(amount), `the invoice owes ${amount} € (${await text('[data-invoice="open"]')})`);
  };
  const pay = async (document, amount) => {
    await page.goto(`${base}${invoices}/Details?id=${document}`, { waitUntil: 'networkidle' });
    await go('a[href*="/payments/Payments/New?item="]');
    check(await noOverflow(page), `the form of the payment fits ${view.width} px`);
    if (amount) {
      await page.fill('[name="Amount"]', amount);
    }

    await picture('payment');
    await go('#payment-form button[type="submit"]');
    const proposal = await text('[data-proposal-item]');
    await go('#payment-do');
    return proposal;
  };
  await pay(part, '300');
  await owes(part, '516,24');
  const proposal = await pay(part);
  check(proposal.includes('505,92') && proposal.includes('10,32'), `the rest less 2 % (${proposal})`);
  const payment = page.url();
  await owes(part, '0,00');
  check(await state() === 'paid', 'the invoice is paid');
  await page.goto(payment, { waitUntil: 'networkidle' });
  await go('[data-payment-reverse]');
  await page.fill('#payment-reverse [name="Reason"]', 'Falsches Konto');
  check(await noOverflow(page), `taking a payment back fits ${view.width} px`);
  await go('#payment-reverse button[type="submit"]');
  await owes(part, '516,24');
  check(await state() === 'partiallyPaid', 'taken back, the invoice is paid in part again');
  await pay(part);
  await owes(part, '0,00');
  check(await state() === 'paid', 'booked anew, it is paid');

  // ------------------------------------------------------------------------------------------------------------- overdue and reminded
  const direct = async (buyer, days, name, price, change) => {
    await open(`${invoices}/Edit`);
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', buyer)]);
    const day = new Date(Date.now() - days * 86400000);
    await set(page, '#doc-form [name="Input.DocumentDate"]', [day.getFullYear(), day.getMonth() + 1, day.getDate()].map(n => String(n).padStart(2, '0')).join('-'));
    await change?.();
    await go('#doc-form [data-doc-add]');
    const document = id();
    await page.fill('#line-form [name="Line.Name"]', name);
    await page.fill('#line-form [name="Line.Quantity"]', '1');
    await page.fill('#line-form [name="Line.UnitPrice"]', price);
    await go('#line-form [data-line-save]');
    return document;
  };
  const late = await direct(hotel, 40, 'Wartung', '200');
  const third = await issue(late);
  check((await text('[data-invoice-panel]')).includes('\u00fcberf\u00e4llig') || await page.locator('[data-invoice-overdue]').count() === 1, `${third} is overdue`);
  await open('/payments/Dunning');
  for (let round = 0; round < 40 && await page.locator('label.mat-check', { hasText: third }).count() === 0; round++) {
    await page.waitForTimeout(500);
    await page.reload({ waitUntil: 'networkidle' });
  }

  check(await page.locator('label.mat-check', { hasText: third }).locator('input[name="Items"]').isChecked(), `the run proposes ${third}`);
  await picture('dunning');
  await go('#dunning-do');
  check(/^Zahlungserinnerung MA-\d{4}-0001$/.test(await text('h1')), `the letter has its number (${await text('h1')})`);
  const letter = await page.request.get(base + (await page.getAttribute('[data-notice-pdf]', 'href')));
  check(letter.status() === 200 && (await letter.body()).subarray(0, 5).toString() === '%PDF-', `the letter is a PDF (${letter.status()})`);
  await picture('letter');
  await page.goto(`${base}${invoices}/Details?id=${late}`, { waitUntil: 'networkidle' });
  for (let round = 0; round < 40 && await page.locator('[data-invoice-dunning]').count() === 0; round++) {
    await page.waitForTimeout(500);
    await page.reload({ waitUntil: 'networkidle' });
  }

  check((await text('[data-invoice-dunning]')) === 'Zahlungserinnerung', 'the invoice says "Zahlungserinnerung"');

  // ------------------------------------------------------------------------------------------------------------- cancelled
  await open(`${invoices}/Details?id=${rest}`);
  await page.fill('#reason-cancel', 'Doppelt berechnet');
  await act('cancel');
  check(await state() === 'cancelled', `${second} is cancelled`);
  check(/GS-\d{4}-0001/.test(await text('[data-doc-chain]')), `the credit note has the first number (${await text('[data-doc-chain]')})`);
  await owes(rest, '0,00');
  await open('/payments/OpenItems');
  let posted = await text('main');
  for (let round = 0; round < 40 && posted.includes(second); round++) { // the open items hear of the cancellation by an event
    await page.waitForTimeout(500);
    await page.reload({ waitUntil: 'networkidle' });
    posted = await text('main');
  }

  check(!posted.includes(second) && posted.includes(third), 'its open item is gone, the one of the overdue invoice is there');

  // ------------------------------------------------------------------------------------------------------------- an XRechnung
  const library = await contact({
    Name: 'Stadtbibliothek Musterhafen', Street: 'Marktplatz 1', PostalCode: '20095', City: 'Hamburg', Email: 'eingang@bibliothek.example', BuyerReference: '04011000-12345-03', PaymentTermDays: '30',
  });
  const standard = await direct(library, 0, 'Beschallung Lesesaal', '500', () => set(page, '#doc-form [name="Input.EInvoiceFormat"]', 'XRechnung'));
  const fourth = await issue(standard);
  const xrechnung = (await file('xml', standard)).toString('utf8');
  check(/xrechnung/i.test(xrechnung) && xrechnung.includes('04011000-12345-03') && xrechnung.includes(fourth), 'the XRechnung names number and Leitweg-ID');
  validate({ [`flow-${view.name}-zugferd`]: xml, [`flow-${view.name}-xrechnung`]: xrechnung }, check);

  // ------------------------------------------------------------------------------------------------------------- the module payments off and on
  const status = async address => (await page.request.get(base + address, { maxRedirects: 0 })).status();
  const toggle = '[data-module="payments"]';
  await open('/Settings/Modules');
  await go(`main form${toggle} .mat-switch`);
  check(!(await page.locator(`main form${toggle} input[type="checkbox"]`).isChecked()), 'the module payments is off');
  await open(`${invoices}/Details?id=${late}`);
  check(await page.locator('a[href*="/payments/"]').count() === 0, 'without it the invoice offers no payment');
  check(await status('/payments/OpenItems') === 404, 'the open items answer 404');
  await open('/Settings/Modules');
  await go(`main form${toggle} .mat-switch`);
  check(await page.locator(`main form${toggle} input[type="checkbox"]`).isChecked(), 'the module payments is on again');
  await open('/payments/OpenItems');
  check((await text('main')).includes(third), 'the open items are there again');

  // ------------------------------------------------------------------------------------------------------------- a person who may not issue, in English
  const draft = await direct(hotel, 0, 'Kabel', '10');
  const person = { name: `Jo Kette ${mark}`, email: `jo-${mark}@kette.example`, password: `Kette-${mark}-${mark}` };
  await open('/Settings/Users/Edit');
  await fill({ Name: person.name, Email: person.email });
  const invite = page.locator('#user-form input[type="checkbox"][name="Invite"]');
  if (await invite.count() > 0 && await invite.isChecked()) {
    await page.click('#user-form label.mat-switch:has(input[name="Invite"])');
  }

  // with a mail server a new account has no field for a password: it gets one on its page
  const byHand = await page.locator('#user-form [name="Password"]').count() > 0;
  if (byHand) {
    await fill({ Password: person.password });
  }

  await go('#user-form button[type="submit"]:not([formaction])');
  if (!byHand) {
    await open('/Settings/Users');
    await go(`main tr:has-text("${person.name}") a, main a:has-text("${person.name}")`);
    await fill({ Password: person.password });
    await go('#user-form button[type="submit"]:not([formaction])');
  }

  await open('/Company/People/Edit');
  await page.fill('#person-form [name="Email"]', person.email);
  for (const role of await page.locator('#person-form label.mat-check').all()) {
    await role.locator('input').setChecked(((await role.textContent()) ?? '').includes('Mitarbeit'));
  }

  await go('#person-form button[type="submit"]:not([formaction])');
  const cell = '#rights-form td[data-label="Mitarbeit"] input[name="Grant"][value$="|invoicing.issue"]';
  await open('/Company/Rights');
  await page.locator(cell).setChecked(false);
  await go('#rights-form > .mat-btn-row button[type="submit"]:not([formaction])');
  check(!(await page.isChecked(cell)), '"Mitarbeit" may not issue invoices here');

  await stranger(page, view, async other => {
    const click = selector => Promise.all([other.waitForNavigation({ waitUntil: 'networkidle' }), other.locator(selector).first().click()]);
    await other.goto(`${base}/Account/Login`, { waitUntil: 'networkidle' });
    await other.fill('#login-form input[name="Email"]', person.email);
    await other.fill('#login-form input[name="Password"]', person.password);
    await click('#login-form button[type="submit"]');
    check(!new URL(other.url()).pathname.startsWith('/Account/Login'), `${person.name} signs in (${other.url()})`);
    await other.goto(`${base}${invoices}/Details?id=${draft}`, { waitUntil: 'networkidle' });
    check(await other.locator('[data-doc-view]').count() === 1 && await other.locator('form[data-action="issue"]').count() === 0, 'the draft opens without "Ausstellen"');
    const token = await other.locator('input[name="__RequestVerificationToken"]').first().inputValue();
    const revision = await page.request.get(`${base}${invoices}/Details?id=${draft}`).then(r => r.text()).then(html => /name="revision" value="(\d+)"/.exec(html)?.[1] ?? '1');
    const called = await other.request.post(`${base}${invoices}/Details?id=${draft}&handler=Action`, {
      form: { __RequestVerificationToken: token, action: 'issue', revision }, maxRedirects: 0,
    });
    check(called.status() === 403, `the call is refused (${called.status()})`);

    await other.goto(`${base}/Account/Profile`, { waitUntil: 'networkidle' });
    await set(other, '#profile-form [name="Language"]', 'en');
    await click('#profile-form button[type="submit"]');
    for (const address of [invoices, `${invoices}/Edit?id=${draft}`, `${invoices}/Details?id=${part}`]) {
      const response = await other.goto(base + address, { waitUntil: 'networkidle' });
      check(response?.status() === 200 && await other.getAttribute('html', 'lang') === 'en', `${address} answers in English (${response?.status()})`);
      check(await noOverflow(other), `${address} fits ${view.width} px in English`);
      const heads = await other.locator('h1, h2, h3, th, dt, label.mat-label, .mat-nav__scroll a').evaluateAll(all => all.map(e => e.textContent.replace(/\s+/g, ' ').trim()).filter(Boolean));
      const wrong = heads.filter(h => german.test(h));
      check(heads.length > 5 && wrong.length === 0, `${address}: no German heading (${wrong.join(' | ')})`);
      const keys = ((await other.locator('body').innerText()).match(/\b(doc|invoicing|payments|sales|contacts|items|shell|lists)\.[A-Z][A-Za-z]*(\.\w+)*/g) ?? []);
      check(keys.length === 0, `${address}: no missing text (${keys.join(' | ')})`);
    }
  });

  // ------------------------------------------------------------------------------------------------------------- the five pages at this width
  for (const address of ['/contacts', `/sales/Quotes/Edit?id=${quote}`, invoices, '/payments/Dunning']) {
    await open(address);
    check((await look(page)) === 'airy', `${address} has data-look="airy"`);
  }

  await switchTo('Klangwerk');
}

/** Two per cent for whoever pays within ten days, else 14 days. */
async function terms(page) {
  await set(page, '#doc-form [name="Input.PaymentTerm"]', 'custom');
  await set(page, '#doc-form [name="Input.PaymentTermDays"]', '14');
  await set(page, '#doc-form [name="Input.CashDiscountPercent"]', '2');
  await set(page, '#doc-form [name="Input.CashDiscountDays"]', '10');
}

/** The public address of the installation, which a link starts with. */
async function publicAddress(page, base) {
  await page.goto(`${base}/Settings/General?level=global`, { waitUntil: 'networkidle' });
  await page.fill('[name="s_publicUrl"]', base);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('form.mat-form button[type="submit"]')]);
}

/** The page of a link to the invoice of the mockup, for its picture. */
async function sharePage(context) {
  const { page, base } = context;
  await publicAddress(page, base);
  const invoice = new URL(base + await mockup(context)).searchParams.get('id');
  await page.goto(`${base}/doc/Share?id=${invoice}`, { waitUntil: 'networkidle' });
  await page.fill('[name="Message"]', 'Vielen Dank f\u00fcr Ihren Auftrag.');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#doc-share button[type="submit"]')]);
  return new URL(await page.getAttribute('[data-share-link]', 'data-copy')).pathname;
}

/** A browser of its own, without a sign-in, in the same size. */
async function stranger(page, view, action) {
  const context = await page.context().browser().newContext({
    viewport: { width: view.width, height: view.height }, colorScheme: view.colorScheme, isMobile: view.isMobile, hasTouch: view.isMobile, locale: 'de-DE', timezoneId: 'Europe/Berlin',
  });
  try {
    await action(await context.newPage());
  } finally {
    await context.close();
  }
}

/** Whether a PDF names `word`: as it is, or inside one of its packed streams. */
function pdfHas(pdf, word) {
  const text = pdf.toString('latin1');
  if (text.includes(word)) {
    return true;
  }

  for (const found of text.matchAll(/stream\r?\n/g)) {
    const start = found.index + found[0].length;
    const end = text.indexOf('endstream', start);
    try {
      if (zlib.inflateSync(pdf.subarray(start, end)).toString('latin1').includes(word)) {
        return true;
      }
    } catch {
      // a picture or a font, packed another way
    }
  }

  return false;
}

/** Keeps the files in MATBIZ_EINVOICE_OUT, and sends them through the validator of the KoSIT where MATBIZ_KOSIT names one. */
function validate(files, check) {
  const kosit = process.env.MATBIZ_KOSIT;
  const folder = process.env.MATBIZ_EINVOICE_OUT || (kosit ? fs.mkdtempSync(path.join(os.tmpdir(), 'matbiz-xml-')) : null);
  if (!folder) {
    console.log('        XML not kept (MATBIZ_EINVOICE_OUT), KoSIT validator skipped (MATBIZ_KOSIT)');
    return;
  }

  fs.mkdirSync(folder, { recursive: true });
  const paths = Object.entries(files).map(([name, xml]) => {
    const file = path.join(folder, `${name}.xml`);
    fs.writeFileSync(file, xml);
    return file;
  });
  if (!kosit) {
    console.log('        KoSIT validator skipped (MATBIZ_KOSIT)');
    return;
  }

  const out = fs.mkdtempSync(path.join(os.tmpdir(), 'matbiz-kosit-'));
  const run = spawnSync('java', ['-jar', path.join(kosit, 'validator.jar'), '-s', path.join(kosit, 'config', 'scenarios.xml'), '-r', path.join(kosit, 'config'), '-o', out, ...paths], { encoding: 'utf8' });
  check(/Rejected:\s+0\b/.test(`${run.stdout}${run.stderr}`), `the validator of the KoSIT rejects none (${`${run.stdout}${run.stderr}${run.error ?? ''}`.slice(-300)})`);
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
