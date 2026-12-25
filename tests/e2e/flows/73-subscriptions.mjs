// Subscriptions (E-04): the head, two lines on their own page ("Speichern und nächste"), the start, "Jetzt ausführen", the invoice with its period in the PDF, the run in the tab "Läufe";
// pause and go on, the tax case with its reason, the notice of the contract with its day; an issued invoice that goes on as a subscription (the first date follows the interval);
// the list, the tab of the contact. In 1360 px and in 390 px; each run makes subscriptions of
// its own, so both views run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'subscriptions', path: '/subscriptions', width: 1360 },
  { name: 'subscriptions-phone', path: '/subscriptions', width: 390 },
];

const list = '/subscriptions';

export default async function subscriptions({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${path}: nothing is typed inside a table`);
  };
  const pick = async (name, value) => {
    await page.locator('.mat-field', { has: page.locator(`[name="${name}"]`) }).locator('.mat-picker__trigger').click();
    await page.locator(`.mat-picker__option[data-value="${value}"]:visible`).first().click();
  };
  const picture = async name => {
    await calm(page);
    await shot(name);
  };
  const confirm = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  };

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="subscriptions"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="subscriptions"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'the subscriptions are on');

  // the list: the demo has three, the next date first
  await open(list);
  check((await look(page)) === 'airy', `${list} has data-look="airy"`);
  check(await page.locator('[data-subscriptions] tbody tr').count() >= 3, 'the demo has three subscriptions');
  await picture('subscriptions');

  // a new one: the head first, then a line for each position
  const contacts = await (await page.request.get(`${base}/contacts?handler=Pick&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  const name = `Klangpflege ${view.width}-${Date.now().toString(36)}`;
  await open(`${list}/Edit?contact=${contact}`);
  await page.fill('[name="Form.Name"]', name);
  await page.fill('[name="Form.Title"]', 'Klangpflege');
  await page.fill('[name="Form.MinimumTermMonths"]', '12');
  await page.fill('[name="Form.NoticeDays"]', '30');
  await picture('subscriptions-new');
  await go('#subscription-form button[type="submit"].mat-btn--primary');
  check(new URL(page.url()).pathname === `${list}/Line`, `the first line follows (${page.url()})`);
  const id = new URL(page.url()).searchParams.get('id');
  await line(page, 'Klangpflege', '1', '150');
  check((await text('#line-form')).includes('Einzelpreis (netto)'), 'the price of a line is named as net');
  check(await noOverflow(page), `the page of a line fits ${view.width} px`);
  await picture('subscriptions-line');
  await go('#line-form [data-line-next]');
  await line(page, 'Ersatznadel', '2', '25');
  await go('#line-form [data-line-save]');
  check(new URL(page.url()).pathname === `${list}/Edit`, `back to the subscription (${page.url()})`);
  check(await page.locator('[data-doc-line-id]').count() === 2, 'it has two lines');
  check(await noOverflow(page), `the form with its lines fits ${view.width} px`);
  await picture('subscriptions-edit');
  await go('#subscription-form .mat-btn-row--form button.mat-btn--primary, #subscription-form > .mat-btn-row button.mat-btn--primary');

  // started and run now: 200,00 € net are 238,00 €
  check(await page.getAttribute('[data-subscription-facts] [data-state]', 'data-state') === 'New', 'it is not started yet');
  check((await text('[data-fact="prices"]')) === 'Netto', 'it says that its prices are net');
  await picture('subscriptions-template');
  await go('[data-subscription-resume]');
  check(await page.locator('[data-upcoming]').count() === 6, 'six dates follow');
  const next = await page.getAttribute('[data-upcoming]', 'data-upcoming');
  check((await text('[data-fact="amount"]')).startsWith('238,00'), `a run asks for 238,00 € (${await text('[data-fact="amount"]')})`);
  await picture('subscriptions-started');
  await confirm('[data-subscription-run]');
  check(await page.locator('[data-run="Created"]').count() === 1, 'the run stands in the tab "Läufe"');
  check(await noOverflow(page), `the runs fit ${view.width} px`);
  const number = await text('[data-run-invoice]');
  check(/^RE-\d{4}-\d{4}$/.test(number), `the invoice has its number (${number})`);
  await picture('subscriptions-runs');

  // the invoice: issued, with its date and period, also on the paper
  await go('[data-run-invoice]');
  check((await text('h1')).includes(number), `the invoice opens (${page.url()})`);
  const invoice = new URL(page.url()).searchParams.get('id');
  const end = new Date(`${next}T00:00:00Z`);
  const anchor = end.getUTCDate();
  end.setUTCDate(1);
  end.setUTCMonth(end.getUTCMonth() + 1);
  end.setUTCDate(Math.min(anchor, new Date(Date.UTC(end.getUTCFullYear(), end.getUTCMonth() + 1, 0)).getUTCDate()) - 1);
  const last = end.toISOString().slice(0, 10).split('-').reverse().join('.');
  check((await text('body')).includes(last), `it names the period until ${last}`);
  await picture('subscriptions-invoice');
  const pdf = await page.request.get(`${base}/doc/File?id=${invoice}`);
  check(pdf.status() === 200 && (await pdf.body()).subarray(0, 4).toString() === '%PDF', `the invoice is a PDF (${pdf.status()})`);

  // paused and gone on: the date that has its invoice does not come again
  await page.goto(`${base}${list}/Details?id=${id}`, { waitUntil: 'networkidle' });
  await go('[data-subscription-pause]');
  check(await page.getAttribute('[data-subscription-facts] [data-state]', 'data-state') === 'Paused', 'it is paused');
  await go('[data-subscription-resume]');
  check(await page.getAttribute('[data-upcoming]', 'data-upcoming') > next, 'it goes on with the next date');

  // the form says from where a change goes on; the reason of a tax exemption is asked for with the case that needs it
  await open(`${list}/Edit?id=${id}`);
  check(await page.locator('[data-invoiced-to]').count() === 1, 'it says until when it is invoiced');
  await picture('subscriptions-edit-invoiced');
  const reason = page.locator('[name="Form.ExemptionReason"]');
  check(!(await reason.isVisible()), 'no reason is asked for');
  await pick('Form.TaxCase', 'exempt');
  check(await reason.isVisible(), 'a tax exemption asks for its reason');
  await calm(page);
  await reason.evaluate(field => field.scrollIntoView({ block: 'center' }));
  await shot('subscriptions-edit-tax');

  // the contract: the notice of today
  await open(`${list}/Details?id=${id}&tab=contract`);
  await picture('subscriptions-contract');
  await go('[data-subscription-cancel]');
  check(await noOverflow(page), `the notice fits ${view.width} px`);
  await picture('subscriptions-cancel');
  const today = await page.inputValue('[name="On"]');
  await page.fill('[name="On"]', '');
  await page.click('[data-cancel-do]');
  check((await text('#On-error')) !== '', 'without a day nothing is cancelled');
  await page.fill('[name="On"]', today);
  await go('[data-cancel-check]');
  check(await page.locator('[data-cancel-end]').count() === 1, 'the end is worked out from the day in the field');
  await go('[data-cancel-do]');
  check(await page.locator('[data-contract="end"]').count() === 1, 'the contract has its end');
  await picture('subscriptions-cancelled');

  // the invoice goes on as a subscription of its own
  await page.goto(`${base}/invoicing/Invoices/Details?id=${invoice}`, { waitUntil: 'networkidle' });
  await go('[data-action="subscriptions.fromInvoice"]');
  check((await text('[data-subscription-source]')).includes('Ersatznadel'), 'the lines of the invoice are taken over');
  const first = await page.inputValue('[name="Form.StartDate"]');
  await pick('Form.Interval', 'Yearly');
  const yearly = await page.inputValue('[name="Form.StartDate"]');
  check(yearly > first, `the first date follows the interval (${first}, ${yearly})`);
  await picture('subscriptions-from');
  await page.fill('[name="Form.Name"]', `${name} b`);
  await go('#subscription-form button[type="submit"].mat-btn--primary');
  check((await text('[data-subscription-lines]')).includes('Ersatznadel'), 'the new subscription has them');

  // the tab of the contact
  await open(`${list}/Contact?id=${contact}`);
  check((await text('[data-subscriptions-contact]')).includes(name), 'the contact shows it');
  await picture('subscriptions-contact');
}

/** Fills the page of a line. */
async function line(page, name, quantity, price) {
  await page.fill('#line-form [name="Line.Name"]', name);
  await page.fill('#line-form [name="Line.Quantity"]', quantity);
  await page.fill('#line-form [name="Line.UnitPrice"]', price);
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
