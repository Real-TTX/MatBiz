// The taxes (S-01): an invoice delivered in a month that is over brings its tax into the return of that month; a field leads to its documents, a document to its page; the month is checked, finalized,
// noted as submitted and loaded as CSV; a late invoice shows as a difference. The statements, the rates (a new one, taken away again) and the cases have their pages. In 1360 px and in 390 px: each
// run has a month of its own, so both views run side by side on one database.
import fs from 'node:fs';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'tax', path: '/tax', width: 1360 },
  { name: 'tax-phone', path: '/tax', width: 390 },
];

export default async function tax({ page, base, view, check, shot, noOverflow, look }) {
  const go = target => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), typeof target === 'string' ? page.click(target) : target.click()]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const number = async (selector, name) => Number(await page.getAttribute(selector, name));
  const same = (a, b) => Math.abs(a - b) < 0.005;
  const fits = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${name}: nothing is typed inside a table`);
    await tableFits(page, 'main', view, check, name);
    check(await page.locator('main .mat-item:not(:has(.mat-item__main))').count() === 0, `${name}: every row of a card has its padding`);
  };
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    await fits(path);
  };
  const picture = async (name, selector) => {
    await page.evaluate(sel => {
      document.activeElement?.blur();
      document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
      if (sel) document.querySelector(sel).scrollIntoView({ block: 'start' });
      else window.scrollTo(0, 0);
    }, selector ?? null);
    await shot(name);
  };
  const agree = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  };

  // the oldest return there is to do is the page of its own accord: the month before this one, or the hole the other view leaves when it finalizes the month before that
  const phone = view.width < 720;
  const last = monthOf(1);
  await open('/tax');
  check((await look(page)) === 'airy', '/tax has data-look="airy"');
  const first = await page.getAttribute('#tax-period', 'data-period');
  check([last, monthOf(3)].includes(first), `the page opens with ${last} (${first})`);
  await open(`/tax?period=${last}`);
  await go('#tax-previous');
  check(await page.getAttribute('#tax-period', 'data-period') === monthOf(2) && await page.getAttribute('#tax-return', 'data-state') === 'Submitted', 'the month before is submitted already');
  await go('#tax-next');
  await go('#tax-kinds [data-kind="Quarter"]');
  check(/^\d{4}-Q[1-4]$/.test(await page.getAttribute('#tax-period', 'data-period')), 'the switch shows the quarter');
  await picture('tax-quarter');

  // a month of its own: an invoice delivered in it counts there
  const month = phone ? monthOf(4) : last;
  const address = `/tax?period=${month}`;
  await open(address);
  const before = await number('[data-field="81"]', 'data-base');
  const price = phone ? 640 : 1280;
  await invoice(page, base, go, `${month}-20`, 'Beschallung', price);
  await open(address);
  const [net, owed] = [await number('[data-field="81"]', 'data-base'), await number('[data-field="81"]', 'data-tax')];
  check(same(net, before + price), `the invoice of ${month} counts ${price} € (${before} -> ${net})`);
  await picture('tax-return');
  await picture('tax-return-payable', '#tax-payable');

  // the filters keep the order of the form
  const order = await fieldsOf(page);
  check(order[0] === '81' && order.at(-1) === '67', `the fields stand in the order of the form (${order.join()})`);
  for (const filter of ['values', 'output', 'input']) {
    await go(`#tax-filter [data-show="${filter}"]`);
    const shown = await fieldsOf(page);
    check(shown.length > 0 && shown.length < order.length && order.filter(f => shown.includes(f)).join() === shown.join(), `"${filter}" shows some of them in the same order (${shown.join()})`);
    await fits(`the filter ${filter}`);
  }

  // a figure is the sum of its documents, and a document has its page
  await go('#tax-filter [data-show="values"]');
  await go(page.locator('[data-field="81"] td:nth-child(2) a'));
  check(new URL(page.url()).pathname === '/tax/Fields', 'a field leads to its documents');
  check(same(await number('#tax-field', 'data-base'), net) && same(await number('#tax-field', 'data-tax'), owed), 'they have the figure of the field');
  await fits('the documents of a field');
  await picture('tax-field');
  await go(page.locator('[data-document] a[href*="/invoicing/"]').first());
  check(new URL(page.url()).pathname.startsWith('/invoicing/'), `a document opens (${new URL(page.url()).pathname})`);

  // checked, finalized, submitted
  await open(address);
  const payable = await number('#tax-payable', 'data-value');
  await go('#tax-check-run');
  check(await page.locator('#tax-check [data-check]').count() === 7, 'the check has its seven points');
  const [bar, top] = await page.evaluate(() => [document.querySelector('.mat-topbar')?.getBoundingClientRect().bottom ?? 0, document.querySelector('#tax-check').getBoundingClientRect().top]);
  check(bar > 0 && top >= bar, `the check stands below the bar of the app (${Math.round(top)} of ${Math.round(bar)})`);
  await fits('the check');
  await picture('tax-check', phone ? '#tax-check' : undefined);
  if (await page.locator('#tax-finalize [name="AcceptOpen"]').count() > 0) {
    await agree('#tax-finalize button[type="submit"]');
    check((await text('main')).includes('Kläre die offenen Punkte'), 'open points have to be confirmed');
    await page.locator('#tax-finalize [name="AcceptOpen"][type="checkbox"]').check({ force: true });
  }

  await agree('#tax-finalize button[type="submit"]');
  check(await page.getAttribute('#tax-return', 'data-state') === 'Final' && same(await number('#tax-payable', 'data-value'), payable), `the return is finalized with ${payable} €`);
  const kept = await number('#tax-documents', 'data-count');
  await go('#tax-submit');
  await fits('the submission');
  await page.fill('[name="Reference"]', `E2E ${view.width}`);
  await picture('tax-submitted');
  await go('#tax-submitted-form button[type="submit"]:not([formaction])');
  check(await page.getAttribute('#tax-return', 'data-state') === 'Submitted' && (await text('#tax-submitted')).includes(`E2E ${view.width}`), 'the submission is noted with its reference');

  // the file says what the page says
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('#tax-csv')]);
  const csv = fs.readFileSync(await download.path(), 'utf8').replace(/^\uFEFF/, '').trim().split('\r\n');
  check(download.suggestedFilename() === `Voranmeldung-${month}.csv`, `the file is called ${download.suggestedFilename()}`);
  check(csv.some(line => line.startsWith('81;') && line.endsWith(`;${net.toFixed(2)};${owed.toFixed(2)}`)), 'the file has the figure of field 81');
  check(csv.at(-1).startsWith('83;') && csv.at(-1).endsWith(`;${payable.toFixed(2)}`), `the last line is the amount to pay (${csv.at(-1)})`);

  // a late invoice: what was handed in stays, the difference is shown
  await invoice(page, base, go, `${month}-21`, 'Nachzuegler', 100);
  await open(address);
  check(same(await number('#tax-payable', 'data-value'), payable), 'the finalized return keeps its figures');
  check(await number('#tax-documents', 'data-count') === kept, `it says how many documents it was made of (${kept})`);
  check(same(await number('[data-difference-payable]', 'data-difference-payable'), 19), 'the late invoice is a difference of 19 €');
  await picture('tax-difference');
  await go('[data-difference="81"] a');
  check(await page.locator('#tax-fields-which').count() === 1, 'the documents of the return and those of now are both there');

  // the statements
  await open(`/tax/Recapitulative?period=${last}`);
  await picture('tax-recapitulative');
  await go('#tax-previous');
  check(await page.getAttribute('#tax-period', 'data-period') === monthOf(2), 'the statement goes back a month');
  await open('/tax/Oss');
  check(await page.locator('#tax-oss-limit [data-limit]').count() === 2, 'the threshold is shown for two years');
  await picture('tax-oss');

  // a rate of its own, taken away again
  await open('/tax/Rates');
  await picture('tax-rates');
  await go('#tax-rate-new');
  await fits('the form of a rate');
  const year = phone ? 2031 : 2032;
  await set(page, '#tax-rate [name="RateClass"]', phone ? 'reduced' : 'standard');
  await page.fill('#tax-rate [name="Percent"]', '20,5');
  await set(page, '#tax-rate [name="ValidFrom"]', `${year}-01-01`);
  await set(page, '#tax-rate [name="ValidTo"]', `${year}-12-31`);
  await picture('tax-rate');
  await go('#tax-rate button[type="submit"]:not([formaction])');
  const own = page.locator(`[data-rate="DE-${phone ? 'reduced' : 'standard'}-${year}-01-01"][data-own="true"]`);
  check(await own.count() === 1, 'the new rate is in the list');
  await go(own.locator('a'));
  await agree('#tax-rate button[formaction*="Delete"]');
  check(await own.count() === 0, 'and gone again');

  // the cases
  await open('/tax/Cases');
  check(await page.locator('[data-case]').count() === 14, `the country has its 14 cases (${await page.locator('[data-case]').count()})`);
  await picture('tax-cases');
  await go('[data-case="export"] a');
  await fits('a case');
  await picture('tax-case');
}

/** The month <paramref name="back"/> months before this one, as an address writes it. */
function monthOf(back) {
  const now = new Date();
  const day = new Date(now.getFullYear(), now.getMonth() - back, 1);
  return `${day.getFullYear()}-${String(day.getMonth() + 1).padStart(2, '0')}`;
}

const fieldsOf = page => page.locator('#tax-return [data-field]').evaluateAll(rows => rows.map(r => r.dataset.field));

/** Writes and issues an invoice of <paramref name="day"/> over one line. */
async function invoice(page, base, go, day, name, price) {
  const invoices = '/invoicing/Invoices';
  await page.goto(`${base}${invoices}/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}${invoices}/Edit?handler=Contacts&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contact)]);
  await set(page, '#doc-form [name="Input.DocumentDate"]', day);
  await set(page, '#doc-form [name="Input.SupplyDate"]', day);
  await go('#doc-form [data-doc-add]');
  const id = new URL(page.url()).searchParams.get('id');
  await page.fill('#line-form [name="Line.Name"]', name);
  await page.fill('#line-form [name="Line.Quantity"]', '1');
  await page.fill('#line-form [name="Line.UnitPrice"]', String(price));
  await go('#line-form [data-line-save]');
  await page.goto(`${base}${invoices}/Details?id=${id}`, { waitUntil: 'networkidle' });
  await page.click('form[data-action="issue"] button[data-confirm]');
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await go('dialog[open] button[value="ok"]');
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

/** No table is wider than its card, and no amount breaks in its cell. */
async function tableFits(page, scope, view, check, name) {
  const wrong = await page.evaluate(([sel, narrow]) => [...document.querySelectorAll(`${sel} table:not(.mat-chart__data)`)].filter(t => t.getBoundingClientRect().width > 1).flatMap(table => {
    const box = table.closest('.mat-table-wrap') ?? table.parentElement;
    const right = box.getBoundingClientRect().right;
    if (narrow) {
      return [...table.querySelectorAll('td *')].filter(e => e.getBoundingClientRect().width > 1 && e.getBoundingClientRect().right > right + 1).map(e => e.textContent.trim());
    }

    const broken = [...table.querySelectorAll('td.mat-num')].filter(td => {
      const range = document.createRange();
      range.selectNodeContents(td);
      return new Set([...range.getClientRects()].filter(r => r.width > 0).map(r => Math.round(r.top / 8))).size > 1;
    });
    return [...(box.scrollWidth > box.clientWidth + 1 ? [`${box.scrollWidth} of ${box.clientWidth} px`] : []), ...broken.map(td => td.textContent.trim())];
  }), [scope, view.width < 720]);
  check(wrong.length === 0, `${name}: no table is wider than its card, no amount breaks${wrong.length ? ` (${wrong.join(', ')})` : ''}`);
}
