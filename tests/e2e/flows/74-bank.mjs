// The bank (E-06): an account of its own, a statement as CSV with its columns confirmed; one transfer names its invoice and is assigned by itself, one is assigned by hand from a suggestion
// and taken back again, the rent is set aside, and a second export with the same rent is pointed out; the invoice shows its movement; then the page of the account. In 1360 px and in 390 px; each run writes an account and invoices of its own.

import { Buffer } from 'node:buffer';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'bank', path: '/bank', width: 1360 },
  { name: 'bank-phone', path: '/bank', width: 390 },
];

const invoices = '/invoicing/Invoices';

export default async function bank({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
  };
  const picture = async (name, scope = 'main') => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${name}: nothing is typed inside a table`);
    await tableFits(page, scope, view, check, name);
    await calm(page);
    await shot(name);
  };

  // the module is an extension, and the server that runs does not know that the demo switched it on (the other view may have done it already)
  await open('/Settings/Modules');
  if (!await page.locator('main form[data-module="bank"] input[type="checkbox"]').isChecked()) {
    await go('main form[data-module="bank"] .mat-switch');
  }

  check(await page.locator('main form[data-module="bank"] input[type="checkbox"]').isChecked(), 'the bank is on');

  // the bank of the demo: one movement is assigned, one set aside, the others wait
  await open('/bank');
  check((await look(page)) === 'airy', '/bank has data-look="airy"');
  check(await page.locator('[data-movement-state="Matched"]').count() > 0, 'the demo has an assigned movement');
  await picture('bank');

  // an account of its own
  const name = `Zweitkonto ${view.width} ${Date.now() % 100000}`;
  await go('[data-account-new]');
  await page.fill('[name="Name"]', name);
  await picture('bank-account-new');
  await go('#bank-account button[type="submit"]');
  check((await text('[data-accounts]')).includes(name), 'the account is there');
  const account = new URL(await page.getAttribute(`[data-accounts] tr:has-text("${name}") a`, 'href'), base).searchParams.get('id');

  // two invoices, and a statement that pays them, the rent among it
  const clear = await invoice(page, base, go, { days: 5, name: 'Lautsprecher', price: '200' });
  const net = 300 + (Date.now() % 9000) / 100;
  const hand = await invoice(page, base, go, { days: 4, name: 'Montage', price: net.toFixed(2).replace('.', ',') });
  const gross = (Math.round(net * 100) + Math.round(Math.round(net * 100) * 0.19)) / 100;
  const euro = amount => amount.toFixed(2).replace('.', ',');
  const now = new Date();
  const day = [now.getDate(), now.getMonth() + 1, now.getFullYear()].map(n => String(n).padStart(2, '0')).join('.');
  const statement = [
    'Buchungstag;Beguenstigter/Zahlungspflichtiger;Kontonummer/IBAN;Verwendungszweck;Betrag;Waehrung',
    `${day};Hotel Hafenblick KG;;Rechnung ${clear.number};238,00;EUR`,
    `${day};HB Betriebsgesellschaft;;Montage;${euro(gross)};EUR`,
    `${day};Kontor Immobilien GmbH;;Miete Lager;-1190,00;EUR`,
    '',
  ].join('\r\n');

  await open('/bank/Import?account=' + account);
  check(await page.inputValue('#bank-import [name="account"]') === account, 'the account is chosen');
  await page.setInputFiles('input[type="file"][name="file"]', { name: 'umsaetze.csv', mimeType: 'text/csv', buffer: Buffer.from(statement, 'utf8') });
  await picture('bank-import');
  await go('#bank-import button[type="submit"]');
  check(await text('[data-import="added"]') === '3', `three movements are new (${await text('[data-import="added"]')})`);
  check(await page.locator('[data-import-columns]').count() === 1, 'the columns can be confirmed');
  await picture('bank-import-check');
  await go('#bank-import-do');
  check(await page.locator('[data-movements] tbody tr').count() === 3, 'the list shows the movements of the account');
  check((await page.locator('[data-movements] tbody tr', { hasText: 'Hotel Hafenblick KG' }).textContent()).includes('Zugeordnet'), 'the transfer with the number is assigned by itself');
  await picture('bank-imported');
  const mine = new URL(page.url()).search;

  // by hand, from the suggestion
  await go('[data-movements] tbody tr:has-text("HB Betriebsgesellschaft") a');
  const movement = page.url();
  check(await page.locator(`[data-match="${hand.number}"]`).count() === 1, `${hand.number} is suggested`);
  await picture('bank-movement');
  await go(`[data-match="${hand.number}"] [data-match-assign]`);
  check(await page.inputValue('[name="Amounts[0]"]') === new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2 }).format(gross), `the amount stands there (${await page.inputValue('[name="Amounts[0]"]')})`);
  await picture('bank-assign');
  await go('#bank-assign-do');
  check(await page.getAttribute('[data-movement] [data-movement-state]', 'data-movement-state') === 'Matched', 'the movement is assigned');
  await picture('bank-assigned');

  // taken back, and chosen from the whole list
  await go('[data-unassign]');
  await page.fill('[name="Reason"]', 'Falsche Rechnung');
  await picture('bank-unassign');
  await go('#bank-unassign button[type="submit"]');
  check(await page.getAttribute('[data-movement] [data-movement-state]', 'data-movement-state') === 'Open', 'the movement is open again');
  await go('[data-movement-assign]');
  await page.locator(`[data-choice="${hand.number}"] input`).check();
  await picture('bank-choose');

  // another search keeps what is ticked
  await page.fill('#bank-assign-choose [name="q"]', clear.number);
  await go('#bank-assign-search');
  check(await page.locator(`[data-choice="${hand.number}"] input`).isChecked(), 'the ticked invoice stays while another one is searched');
  check(await page.inputValue('#bank-assign-choose [name="q"]') === clear.number, 'the search stays in its field');
  await picture('bank-choose-search');
  await go('#bank-assign-choose .mat-btn--primary');
  await go('#bank-assign-do');
  check(await page.getAttribute('[data-movement] [data-movement-state]', 'data-movement-state') === 'Matched', 'the movement is assigned again');
  check(movement === page.url(), 'the movement shows itself');

  // the same bank writes the rent differently in another export: it is there twice perhaps, and the page says so
  await open('/bank/Import?account=' + account);
  const again = statement.split('\r\n').filter((_, i) => i === 0 || i === 3).join('\r\n').replace('Miete Lager', 'SEPA Miete Lager') + '\r\n';
  await page.setInputFiles('input[type="file"][name="file"]', { name: 'umsaetze-2.csv', mimeType: 'text/csv', buffer: Buffer.from(again, 'utf8') });
  await go('#bank-import button[type="submit"]');
  await picture('bank-import-similar');
  await go('#bank-import-do');
  await go('[data-movements] tbody tr:has-text("SEPA Miete Lager") a');
  check(await page.locator('[data-maybe-duplicate]').count() === 1, 'the movement says that it may be there twice');
  await picture('bank-maybe-twice');
  await go('[data-movement-ignore]');
  await page.fill('[name="Note"]', 'Doppelt');
  await go('#bank-ignore button[type="submit"]');

  // the rent belongs to no invoice
  await open('/bank' + mine);
  await go('[data-movements] tbody tr:has-text("Kontor Immobilien"):not(:has-text("SEPA")) a');
  await go('[data-movement-ignore]');
  await page.fill('[name="Note"]', 'Miete Lager');
  await picture('bank-ignore');
  await go('#bank-ignore button[type="submit"]');
  check((await text('[data-movement-note]')) === 'Miete Lager', 'the note says why');
  await picture('bank-ignored');

  // the invoice knows its movement, and the account its file
  await page.goto(clear.href, { waitUntil: 'networkidle' });
  await go('a[href*="/bank/Document"]');
  check(await page.locator('[data-document-movements] tbody tr').count() === 1, 'the invoice shows its movement');
  await picture('bank-document');
  await open('/bank' + mine);
  await go(`[data-accounts] tr:has-text("${name}") a`);
  check((await text('[data-imports]')).includes('umsaetze.csv'), 'the account names its file');
  await picture('bank-account');
}

/** An issued invoice for Hotel Hafenblick over one line, `days` old. */
async function invoice(page, base, go, { days, name, price }) {
  await page.goto(`${base}${invoices}/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}${invoices}/Edit?handler=Contacts&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contact)]);
  const day = new Date(Date.now() - days * 86400000);
  const local = [day.getFullYear(), day.getMonth() + 1, day.getDate()].map(n => String(n).padStart(2, '0')).join('-');
  await set(page, '#doc-form [name="Input.DocumentDate"]', local);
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
