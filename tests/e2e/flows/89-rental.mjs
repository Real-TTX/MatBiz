// Rental (E-12): a unit, a contract for next week, the reservation and its bar in the calendar, the deposit, a contract that goes out and comes back today with a part of its deposit kept, and its
// invoice draft; the lists with their views and the tab of the contact. In 1360 px and in 390 px, side by side on one database: each run makes units of its own.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'rental-calendar', path: '/rental/Calendar', width: 1360 },
  { name: 'rental-calendar-phone', path: '/rental/Calendar', width: 390 },
  { name: 'rental-contracts', path: '/rental/Contracts', width: 1360 },
];

const contracts = '/rental/Contracts';
const units = '/rental/Units';
const calendar = '/rental/Calendar';

export default async function rental({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const path = () => new URL(page.url()).pathname;
  const id = () => new URL(page.url()).searchParams.get('id');
  const amount = (shown, german) => shown.includes(german) || shown.includes(german.replace(',', '.'));
  const sound = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${name}: nothing is typed inside a table`);
  };
  const open = async address => {
    const response = await page.goto(base + address, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${address} answers 200 (${response?.status()})`);
    await sound(address);
  };
  const picture = async name => {
    await calm(page);
    await shot(name);
  };
  const pick = (field, value) => page.locator(`[name="${field}"]`).evaluate((input, chosen) => {
    input.value = chosen;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, value);
  const day = days => {
    const date = new Date();
    date.setUTCDate(date.getUTCDate() + days);
    return date.toISOString().slice(0, 10);
  };

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="rental"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="rental"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'the rental is on');

  // the demo
  await open(contracts);
  check((await look(page)) === 'airy', `${contracts} has data-look="airy"`);
  check(await page.locator('[data-rental-contracts] tbody tr').count() >= 4, 'the demo has contracts');
  await picture('rental-contracts');
  await open(units);
  check(await page.locator('[data-rental-units] tbody tr').count() >= 4, 'the demo has units');
  await picture('rental-units');

  // a unit: a price that is none is refused at its field
  const name = `Bühne ${view.width}-${Date.now().toString(36)}`;
  await open(`${units}/Edit`);
  await page.fill('[name="Name"]', name);
  await page.fill('[name="Quantity"]', '2');
  await page.fill('[name="DayPrice"]', 'viel');
  await go('#unit-form button[type="submit"].mat-btn--primary');
  check((await text('#DayPrice-error')) !== '', 'a price that is no number is refused at its field');
  await page.fill('[name="DayPrice"]', '80');
  await page.fill('[name="WeekPrice"]', '320');
  await page.fill('[name="Deposit"]', '200');
  await picture('rental-unit-new');
  await go('#unit-form button[type="submit"].mat-btn--primary');
  check(path() === `${units}/Details`, `the unit opens (${page.url()})`);
  const unit = id();
  await sound('the unit');

  // a contract for next week
  const contacts = await (await page.request.get(`${base}/contacts?handler=Pick&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  const contract = async (from, to) => {
    await open(`${contracts}/Edit?contact=${contact}`);
    await pick('FromDate', day(from));
    await pick('ToDate', day(to));
    await picture('rental-contract-new');
    await go('#contract-form button[type="submit"].mat-btn--primary');
    check(path() === `${contracts}/Line`, `the page of the first line opens (${page.url()})`);
    const made = id();
    await open(`${contracts}/Line?id=${made}`);
    const offered = await (await page.request.get(`${base}${contracts}/Line?id=${made}&handler=Units&q=${encodeURIComponent(name)}`)).json();
    check(offered.items.some(i => i.value === unit), 'the unit is offered');
    await pick('UnitId', unit);
    return made;
  };

  const next = await contract(7, 9);
  await page.fill('[name="Quantity"]', '3');
  await go('#line-form [data-line-save]');
  check((await text('#Quantity-error')) !== '', 'three of two pieces are refused at the field');
  await page.fill('[name="Quantity"]', '1');
  await sound('the line');
  await picture('rental-line');
  await go('#line-form [data-line-next]');
  check(path() === `${contracts}/Line` && !(new URL(page.url()).searchParams.get('line')), 'the page is there for the next line');
  await open(`${contracts}/Details?id=${next}`);
  check(amount(await text('[data-rent]'), '240,00'), `three days cost 240.00 (${await text('[data-rent]')})`);
  await go('[data-contract-reserve]');
  check(await page.locator('[data-status="Reserved"]').count() === 1, 'the contract is reserved');
  const number = (await text('h1')).match(/MV-\d{4}-\d+/)?.[0];
  check(!!number, 'the contract has its number');

  // the calendar shows the bar, on a phone the list of the days
  await open(`${calendar}?from=${day(7)}`);
  const place = view.width < 700 ? '[data-rental-days]' : '[data-rental-calendar]';
  check(await page.locator(`${place} [data-use="${number}"]`).first().isVisible(), 'the calendar shows the reservation');
  await picture('rental-calendar');
  await go('[data-calendar-view] a:nth-child(2)');
  await sound('the month');
  await picture('rental-calendar-month');

  // the deposit
  await open(`${contracts}/Details?id=${next}`);
  await go('[data-deposit-received]');
  await page.fill('[name="Amount"]', '200');
  await page.fill('[name="Method"]', 'Bar');
  await sound('the deposit');
  await picture('rental-deposit');
  await go('#deposit-form [data-deposit-save]');
  check(amount(await text('[data-held]'), '200,00'), 'the deposit is held');
  await picture('rental-contract-reserved');

  // another one from today: out, back with damage, a part of the deposit kept
  const today = await contract(0, 1);
  await go('#line-form [data-line-save]');
  await go('[data-contract-reserve]');
  await go('[data-deposit-received]');
  check(amount(await page.inputValue('[name="Amount"]'), '200'), 'the agreed deposit is suggested');
  await go('#deposit-form [data-deposit-save]');
  await go('[data-contract-handout]');
  await sound('the hand-out');
  await picture('rental-hand-out');
  await go('#contract-handout button[type="submit"].mat-btn--primary');
  check(await page.locator('[data-status="Out"]').count() === 1, 'the unit is out');
  await go('[data-contract-return]');
  await pick('Lines[0].State', 'Damaged');
  await page.fill('[name="Lines[0].Note"]', 'Geländer verbogen');
  await sound('the return');
  await picture('rental-return');
  await go('#contract-return button[type="submit"].mat-btn--primary');
  check(await page.locator('[data-status="Returned"]').count() === 1, 'the unit is back');
  await go('[data-deposit-retained]');
  await page.fill('[name="Amount"]', '50');
  await page.click('#deposit-form [data-deposit-save]');
  check(path() === `${contracts}/Deposit` && await page.locator('[name="Reason"]:invalid, [name="Reason"][aria-invalid="true"]').count() === 1, 'nothing is kept without a reason');
  await page.fill('[name="Reason"]', 'Geländer verbogen');
  await picture('rental-deposit-retained');
  await go('#deposit-form [data-deposit-save]');
  await go('[data-deposit-refunded]');
  await page.fill('[name="Amount"]', '150');
  await go('#deposit-form [data-deposit-save]');
  check(!amount(await text('[data-held]'), '150,00'), 'nothing is held any more');
  await sound('the contract');
  await picture('rental-contract-returned');

  // the invoice
  await go('[data-contract-bill]');
  await sound('the billing');
  check(amount(await text('[data-bill-amount]'), '160,00'), `two days are due (${await text('[data-bill-amount]')})`);
  await picture('rental-bill');
  await go('[data-bill-save]');
  check(path() === '/invoicing/Invoices/Details', `the draft opens (${page.url()})`);
  check((await text('body')).includes(name), 'the draft names the unit');
  await picture('rental-invoice');
  await open(`${contracts}/Details?id=${today}`);
  check(await page.locator('[data-billing-invoice]').count() === 1 && await page.locator('[data-contract-bill]').count() === 0, 'the contract leads to its invoice and is billed once');
  await picture('rental-contract-billed');

  // somebody takes the rent out of the draft: the contract says so and opens it again only on purpose
  await open(`${contracts}/Details?id=${today}`);
  await go('[data-billing-invoice]');
  await open(`/invoicing/Invoices/Edit?id=${id()}`);
  await go('button[formaction*="handler=OpenLine"] >> visible=true');
  await page.click('[data-line-delete]');
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await go('dialog[open] button[value="ok"]');
  await open(`${contracts}/Details?id=${today}`);
  check(await page.locator('[data-billing-missing]').count() === 1 && await page.locator('[data-missing]').count() === 1, 'the contract says what is no longer on its invoice');
  await picture('rental-contract-missing');
  await page.click('[data-contract-close]');
  await page.waitForSelector('dialog[open] button[value="ok"]');
  check(await page.locator('dialog[open]').count() === 1, 'closing asks first, because something is on no invoice');
  await go('dialog[open] button[value="ok"]');
  check(await page.locator('[data-status="Closed"]').count() === 1, 'the contract is closed');

  // the unit, the contact, the views and the forms with something in them
  await open(`${units}/Details?id=${unit}`);
  check((await text('main')).includes(number), 'the unit shows its contracts');
  await picture('rental-unit');
  await open(`${contracts}/Contact?id=${contact}`);
  check((await text('[data-rental-contact]')).includes(number), 'the contact shows the contract');
  await picture('rental-contact');
  await open(`${contracts}?status=Closed&view=none`);
  check(!(await text('[data-rental-contracts]')).includes(number), 'the list filters by the status');
  await open(`${contracts}/Edit?id=${next}`);
  await picture('rental-contract-edit');
  await open(`${contracts}/Cancel?id=${next}`);
  await picture('rental-cancel');
  await open(`${units}/Edit?id=${unit}`);
  await picture('rental-unit-edit');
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
