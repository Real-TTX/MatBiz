// Bookkeeping (E-11): the module on, an invoice issued and paid that the journal books by itself, the entries at the invoice, an entry by hand written line by line on pages of its own and undone again,
// a tax account taken away and given back with what could not be booked meanwhile, a month closed after its documents were locked, and the four reports. In 1360 px and in 390 px one after the other on
// one database: the first one closes no month, the second one the first month of the books.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'accounting-journal', path: '/accounting/Journal', width: 1360 },
  { name: 'accounting-journal-phone', path: '/accounting/Journal', width: 390 },
  { name: 'accounting-balances', path: '/accounting/Reports', width: 1360 },
];

const invoices = '/invoicing/Invoices';

export default async function accounting({ page, base, view, check, shot, noOverflow, look }) {
  const go = target => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), typeof target === 'string' ? page.click(target) : target.click()]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const path = () => new URL(page.url()).pathname;
  const id = () => new URL(page.url()).searchParams.get('id');
  const phone = view.width < 720;
  const sound = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${name}: nothing is typed inside a table`);
  };
  const open = async address => {
    const response = await page.goto(base + address, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${address} answers 200 (${response?.status()})`);
    await sound(address);
  };
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  };
  const picture = async name => {
    await calm(page);
    await shot(`accounting-${name}`);
  };

  // the worker books a moment after the click
  const booked = async (address, selector, count) => {
    for (let i = 0; i < 60; i++) {
      await page.goto(base + address, { waitUntil: 'networkidle' });
      if (await page.locator(selector).count() >= count) {
        return true;
      }

      await page.waitForTimeout(1000);
    }

    return false;
  };

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="accounting"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="accounting"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'the module is on');

  await open('/accounting/Journal');
  check((await look(page)) === 'airy', 'the journal has data-look="airy"');
  check(await page.locator('[data-journal] tbody tr').count() >= 10, 'the demo has a journal');
  await picture('journal');

  // an invoice over 100.00 net, issued and paid
  await page.goto(`${base}${invoices}/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}${invoices}/Edit?handler=Contacts&q=Hafenblick`)).json();
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value)]);
  await go('#doc-form [data-doc-add]');
  const invoice = id();
  await page.fill('#line-form [name="Line.Name"]', 'Beratung');
  await page.fill('#line-form [name="Line.Quantity"]', '1');
  await page.fill('#line-form [name="Line.UnitPrice"]', '100');
  await go('#line-form [data-line-save]');
  await open(`${invoices}/Details?id=${invoice}`);
  await confirmed('form[data-action="issue"] button');
  await go('a[href*="/payments/Payments/New?item="]');
  await go('#payment-form button[type="submit"]');
  await go('#payment-do');
  const entries = `/accounting/Document?type=invoicing.invoice&id=${invoice}`;
  check(await booked(entries, '[data-document-entry]', 2), 'the invoice and its payment are two entries');
  await sound('the entries of the invoice');
  const sides = await page.locator('[data-document-entry] [data-total]').evaluateAll(rows => rows.map(r => r.dataset.total));
  check(sides.length === 2 && sides.every(s => Number(s) > 100), `both sides of each come to the same (${sides})`);
  await picture('document');
  await go(page.locator('[data-document-entry] h2 a').first());
  check(path() === '/accounting/Entry', 'the entry opens');
  await sound('an entry');
  await picture('entry');

  // an entry by hand: each line on a page of its own
  const mark = `Miete ${view.width}`;
  await open('/accounting/Journal');
  await go('[data-entry-new]');
  await sound('the form of an entry');
  await page.fill('#draft-form [name="Text"]', mark);
  await picture('draft-form');
  await go('#draft-form button[type="submit"]:not([formaction])');
  check(path() === '/accounting/Line', 'the first line follows');
  await sound('the form of a line');
  await set(page, '#line-form [name="Account"]', '4210');
  await page.fill('#line-form [name="Debit"]', '1.000,00');
  await go('[data-line-next]');
  await set(page, '#line-form [name="Account"]', '1576');
  await page.fill('#line-form [name="Credit"]', '');
  await page.fill('#line-form [name="Debit"]', '190');
  await go('[data-line-next]');
  check(await page.inputValue('#line-form [name="Credit"]') === '1190,00', `the next line begins with what is missing (${await page.inputValue('#line-form [name="Credit"]')})`);
  await picture('line');
  await page.click('[data-line-save]');
  await page.waitForTimeout(500);
  check(await page.locator('#line-form').count() === 1 && path() === '/accounting/Line', 'a line without an account is refused');
  await set(page, '#line-form [name="Account"]', '1200');
  await go('[data-line-save]');
  check(path() === '/accounting/Draft' && await page.locator('[data-draft-lines] tbody tr[data-line]').count() === 3, 'the draft has its three lines');
  await sound('the draft');
  await picture('draft');
  await confirmed('[data-draft-post]');
  check(path() === '/accounting/Entry' && (await text('main')).includes(mark), 'it is booked');
  await confirmed('[data-entry-reverse]');
  check(await page.locator('[data-entry-undoes]').count() === 1 && await page.locator('[data-entry-reverse]').count() === 0, 'it is undone by another entry, which cannot be undone itself');
  await sound('a reversal');

  // the tax account of 19 % is gone: the next invoice waits, and comes in once it is back
  const rule = 'tr[data-rule="SaleTax~taxable~19"]';
  await open('/accounting/Rules');
  await picture('rules');
  const account = await page.getAttribute(rule, 'data-account');
  check(account === '1776', `the tax of 19 % has its account (${account})`);
  await setAccount('');
  const waiting = await second();
  check(await booked('/accounting/Unposted', '[data-unposted="TaxAccountMissing"]', 1), 'without it an invoice waits');
  await sound('what is not booked');
  await picture('unposted');
  await go(page.locator('[data-unposted="TaxAccountMissing"]').first());
  await sound('one that is not booked');
  await picture('unposted-item');
  await go('[data-unposted-fix]');
  check(path() === '/accounting/Rule', 'its button leads to the account that is missing');
  await sound('the account of a tax');
  await set(page, '#rule-form [name="Account"]', '1776');
  await picture('rule');
  await go('#rule-form button[type="submit"]:not([formaction])');
  await open('/accounting/Unposted');
  await go('[data-retry-all]');
  check(await page.locator('[data-unposted="TaxAccountMissing"]').count() === 0, '"try all again" books it');
  check(await booked(`/accounting/Document?type=invoicing.invoice&id=${waiting}`, '[data-document-entry]', 1), 'it is in the journal now');

  // accounts
  await open('/accounting/Accounts');
  await picture('accounts');
  await open('/accounting/Accounts/Edit');
  await picture('account');
  await open('/accounting/Setup');
  await picture('setup');

  // the months: the first one is closed in the view of the phone, after its documents were locked
  await open('/accounting/Periods');
  await picture('periods');
  if (phone) {
    // documents are locked month by month from the first one there is: that may lie before the books
    for (let i = 0; i < 24 && await page.locator('[data-period-close]').count() === 0 && await page.locator('[data-period-lock]').count() > 0; i++) {
      await go(page.locator('[data-period-lock]').first());
      await go('#tax-lock-check button');
      await confirmed('#tax-lock-form button');
      await open('/accounting/Periods');
    }

    const states = await page.locator('tr[data-period]').evaluateAll(rows => rows.map(r => `${r.dataset.period} ${r.dataset.state}`).join(', '));
    check(await page.locator('[data-period-close]').count() === 1, `one month can be closed (${states})`);
    const month = await page.locator('tr[data-period]:has([data-period-close])').getAttribute('data-period', { timeout: 2000 });
    await confirmed('[data-period-close]');
    check(await page.getAttribute(`tr[data-period="${month}"]`, 'data-state') === 'Closed', `${month} is closed`);
    await sound('the months after closing');
    await picture('periods-closed');
  }

  // the tab itself, as a person opens it: without a report in the address
  await open('/accounting/Journal');
  await go('.mat-tabs a[href$="/accounting/Reports"]');
  check(path() === '/accounting/Reports' && await page.locator('[data-balances]').count() === 1, 'the tab of the reports opens with the balances');
  await sound('the reports behind the tab');

  // the reports, and their files
  for (const [report, selector] of [['balances', '[data-balances]'], ['vat', '[data-vat]'], ['result', '[data-result]'], ['ledger&account=1200', '[data-ledger="1200"]']]) {
    await open(`/accounting/Reports?report=${report}`);
    check(await page.locator(selector).count() === 1, `the report ${report} is there`);
    check(await page.locator('[data-report-export]').count() === 1, `${report} has a file`);
    await picture(`report-${report.split('&')[0]}`);
  }

  await open('/accounting/Reports?report=balances');
  const [debit, credit] = await page.locator('tr[data-sum="balances"]').evaluate(r => [r.dataset.debit, r.dataset.credit]);
  check(Number(debit) > 0 && debit === credit, `debit is credit (${debit} = ${credit})`);

  // "Heute" with the tile, for the picture
  await open('/');
  await picture('home');

  async function setAccount(number) {
    await go(`${rule} a`);
    await set(page, '#rule-form [name="Account"]', number);
    await go('#rule-form button[type="submit"]:not([formaction])');
    check(path() === '/accounting/Rules', 'the account of the tax is stored');
  }

  async function second() {
    await page.goto(`${base}${invoices}/Edit`, { waitUntil: 'networkidle' });
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value)]);
    await go('#doc-form [data-doc-add]');
    const made = id();
    await page.fill('#line-form [name="Line.Name"]', 'Beratung');
    await page.fill('#line-form [name="Line.Quantity"]', '1');
    await page.fill('#line-form [name="Line.UnitPrice"]', '50');
    await go('#line-form [data-line-save]');
    await open(`${invoices}/Details?id=${made}`);
    await confirmed('form[data-action="issue"] button');
    return made;
  }
}

/** Sets a field and says so to the page: also one a picker or a calendar hides. */
async function set(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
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
