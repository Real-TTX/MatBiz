// Construction sites (E-07): an order confirmed, the site made at it, a sheet measured line by line on pages of its own and finished, the first progress invoice issued, the second one with
// only what is new, extra work, the acceptance and the final invoice with its statement and what is kept back. In 1360 px and in 390 px, side by side on one database: each run makes its own.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'site-sites', path: '/site', width: 1360 },
  { name: 'site-sites-phone', path: '/site', width: 390 },
  { name: 'site-measurements', path: '/site/Measurements', width: 1360 },
];

const invoices = '/invoicing/Invoices';

export default async function site({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const path = () => new URL(page.url()).pathname;
  const id = () => new URL(page.url()).searchParams.get('id');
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
    await shot(name);
  };

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="site"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="site"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'the module is on');

  // the lists with the demo
  await open('/site');
  check((await look(page)) === 'airy', '/site has data-look="airy"');
  check(await page.locator('[data-sites] tbody tr').count() >= 1, 'the demo has a site');
  await picture('site-list');
  await open('/site/Measurements');
  check(await page.locator('[data-sheets] tbody tr').count() >= 2, 'the demo has sheets');
  await picture('site-sheets');

  // an order over two lines, confirmed
  const mark = `${view.width}-${Date.now().toString(36).slice(-5)}`;
  const contacts = await (await page.request.get(`${base}/sales/Orders/Edit?handler=Contacts&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  await open('/sales/Orders/Edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), pick(page, '#doc-form [name="Input.ContactId"]', contact)]);
  let order = null;
  for (const [name, quantity, price] of [['Innenputz', '100', '20,00'], ['T\u00fcren setzen', '4', '150,00']]) {
    if (order) {
      await page.goto(`${base}/sales/Orders/Edit?id=${order}`, { waitUntil: 'networkidle' });
    }

    // the first line stores the draft
    await go('#doc-form [data-doc-add]');
    order ??= id();
    await page.fill('#line-form [name="Line.Name"]', name);
    await page.fill('#line-form [name="Line.Quantity"]', quantity);
    await page.fill('#line-form [name="Line.UnitPrice"]', price);
    await go('#line-form [data-line-save]');
  }

  await open(`/sales/Orders/Details?id=${order}`);
  await confirmed('form[data-action="confirm"] button[data-confirm]');

  // the site is made at the order; 5 % are kept back for five years
  await go(`a[href*="/site/Edit"]`);
  check(path() === '/site/Edit', `the form of the site opens (${page.url()})`);
  check((await page.inputValue('#site-form [name="Customer"]')).startsWith('Hotel Hafenblick'), 'it has the customer of the order');
  await page.fill('[name="Name"]', `Haus am Deich ${mark}`);
  await day(page, '#site-form [name="StartDate"]', -20);
  await page.fill('[name="RetentionPercent"]', '5');
  await day(page, '#site-form [name="RetentionDueDate"]', 1825);
  await sound('the form of the site');
  await picture('site-edit');
  await go('#site-form button[type="submit"].mat-btn--primary');
  check(path() === '/site/Details', `the site opens (${page.url()})`);
  const site = id();
  const details = `/site/Details?id=${site}`;
  const siteNumber = /BV-\d{4}-\d{3}/.exec(await text('main'))?.[0] ?? '';
  check(siteNumber !== '', 'the site has a number');
  if (await page.locator('[data-site-status="Running"]').count() > 0) {
    await go('[data-site-status="Running"]');
  }

  check(await page.locator('[data-status="Running"]').count() >= 1, 'the site runs');
  await picture('site-new');

  // measured on site: a formula that is none is refused at its field, "save and next" goes on with the next line
  const measure = async (title, ago, lines) => {
    await open(`/site/Measurements/Edit?site=${site}`);
    await page.fill('[name="Title"]', title);
    await day(page, '#sheet-form [name="MeasureDate"]', -ago);
    await go('#sheet-form button[type="submit"].mat-btn--primary');
    check(path() === '/site/Measurements/Line', `the first line follows (${page.url()})`);
    const sheet = id();
    for (const [i, [line, formula, place]] of lines.entries()) {
      const value = await page.locator('#line-form [name="OrderLineId"]').evaluate((field, n) => field.tagName === 'SELECT'
        ? [...field.options].filter(o => o.value)[n].value
        : [...field.closest('.mat-field').querySelectorAll('.mat-picker__option')].filter(o => o.dataset.value)[n].dataset.value, line);
      await pick(page, '#line-form [name="OrderLineId"]', value);
      await page.fill('[name="Location"]', place);
      if (i === 0 && title.startsWith('Erd')) {
        await page.fill('[name="Formula"]', '4,20 x mal');
        await go('[data-line-save]');
        check((await text('#Formula-error')) !== '', 'a formula that is none is refused at its field');
        await sound('the line');
      }

      await page.fill('[name="Formula"]', formula);
      if (i === 0 && title.startsWith('Erd')) {
        await picture('site-measure-line');
      }

      await go(i < lines.length - 1 ? '[data-line-next]' : '[data-line-save]');
    }

    check(path() === '/site/Measurements/Details' && await page.locator('[data-sheet-lines] tbody [data-line]').count() === lines.length, `the sheet has ${lines.length} lines`);
    return sheet;
  };
  const ground = await measure('Erdgeschoss', 12, [[0, '3 \u00d7 4,20 \u00d7 2,50 + 8,5', 'Bad'], [1, '1', 'Flur']]);
  await sound('the sheet');
  await picture('site-sheet');
  await confirmed('[data-sheet-finalize]');
  await open(`/site/Measurements/Details?id=${ground}`);
  check(await page.locator('[data-status="Final"]').count() === 1 && await page.locator('[data-line-new], [data-line-edit]').count() === 0, 'a finished sheet changes no more');

  // the first progress invoice: a look, the draft, the issue
  const preview = `/site/Invoice?id=${site}&kind=Progress`;
  await open(preview);
  check(/950,00/.test(await text('[data-net]')), `40 of the plaster and one door are 950.00 (${await text('[data-net]')})`);
  check(/56,53/.test(await text('[data-retention]')), `5 % of the gross amount are kept back (${await text('[data-retention]')})`);
  await picture('site-invoice-first');
  const issue = async one => {
    await open(`${invoices}/Details?id=${one}`);
    await confirmed('form[data-action="issue"] button[data-confirm]');
    return { id: one, number: (await text('h1')).replace('Rechnung ', '') };
  };
  const bill = async () => {
    await go('#billing-form button[type="submit"]');
    return issue(id());
  };
  const first = await bill();
  check(/\d{4}/.test(first.number), `it has a number (${first.number})`);

  // the second one bills only what is new
  await measure('Obergeschoss', 5, [[0, '35', 'Flur']]);
  await confirmed('[data-sheet-finalize]');
  await open(details);
  await picture('site-details');
  await open(preview);
  check(/700,00/.test(await text('[data-net]')) && await page.locator('[data-preview-line]').count() === 1, `only the new 35 are billed (${await text('[data-net]')})`);
  check((await text('[data-preview-earlier]')).includes(first.number), 'the first one is listed');
  await picture('site-invoice-second');
  await go('#billing-form button[type="submit"]');
  const draft = id();

  // somebody writes on the draft: it is not issued until the site brought its statement up to date, and what was written stays
  await open(`${invoices}/Edit?id=${draft}`);
  const ending = '#doc-form [name="Input.ClosingText"]';
  await pick(page, ending, `${(await page.inputValue(ending)).replace('833,00', '1,00')}\n\nVielen Dank.`);
  await go('#doc-form .mat-btn-row--form button[type="submit"]:not([formaction])');
  await open(`${invoices}/Details?id=${draft}`);
  check((await text('main')).includes('Aufstellung aktualisieren'), 'the draft names the button that helps');
  await picture('site-draft-stale');
  await open(`${details}&tab=invoices`);
  await picture('site-tab-draft');
  await go('[data-statement-refresh]');
  const fresh = await text('main');
  check(id() === draft && fresh.includes('Vielen Dank.') && !fresh.includes('Drücke auf der Baustelle'), `the statement is right again and the text stays (${page.url()})`);
  const second = await issue(draft);

  // extra work, the rest, the acceptance
  await measure('Dachgeschoss', 3, [[0, '30', 'Studio'], [1, '3', 'Studio']]);
  await go('[data-extra-new]');
  await page.fill('[name="Description"]', 'Schutt entsorgt');
  await page.fill('[name="Formula"]', '3');
  await page.fill('[name="Unit"]', 'Std.');
  await page.fill('[name="UnitPrice"]', '50,00');
  await sound('the extra work');
  await picture('site-extra');
  await go('[data-line-save]');
  await confirmed('[data-sheet-finalize]');
  await open(details);
  await go('[data-site-accept]');
  await day(page, '#site-accept [name="Day"]', -1);
  await sound('the acceptance');
  await picture('site-accept');
  await go('#site-accept button[type="submit"].mat-btn--primary');
  check(await page.locator('[data-status="Accepted"]').count() >= 1, 'the site is accepted');

  // the final invoice: the rest, what is more than ordered, the extra work, every earlier invoice and what is kept back
  await open(`/site/Invoice?id=${site}&kind=Final`);
  const statement = await text('main');
  check(statement.includes(first.number) && statement.includes(second.number), 'the final invoice lists both');
  check(/1\.200,00/.test(await text('[data-net]')), `25 + 5 more of the plaster, three doors, three hours: 1,200.00 (${await text('[data-net]')})`);
  check(await page.inputValue('#billing-basis [name="basis"]') === 'Measured', 'it goes by the measurements, as the ones before');
  await picture('site-invoice-final');
  await go('#billing-form button[type="submit"]');
  const closingDraft = id();

  // while it is a draft the site offers nothing it would refuse
  for (const tab of ['overview', 'orders', 'measurements']) {
    await open(`${details}&tab=${tab}`);
    check(await page.locator('[data-sheet-new], [data-progress-edit], [data-order-add], [data-order-remove], [data-site-status]').count() === 0, `${tab}: nothing is offered that the draft of the final invoice refuses`);
  }

  await picture('site-final-draft');
  await open(await page.getAttribute('main a[href*="/site/Measurements/Details"]', 'href'));
  check(await page.locator('[data-sheet-facts]').count() === 1 && await page.locator('[data-price-edit], [data-line-new], [data-sheet-edit]').count() === 0, 'nor does the page of a sheet');
  await picture('site-final-sheet');
  const last = await issue(closingDraft);
  await picture('site-final-document');
  const pdf = await page.request.get(base + (await page.getAttribute('[data-doc-pdf]', 'href')));
  check(pdf.status() === 200 && (await pdf.body()).subarray(0, 4).toString() === '%PDF', 'the paper is a PDF');
  const closing = await text('main');
  check(closing.includes(`Aufstellung ${siteNumber}`) && closing.includes('Sicherheitseinbehalt'), 'the document has the statement and what is kept back');

  // everything is billed, once
  for (const tab of ['overview', 'orders', 'measurements', 'invoices', 'files']) {
    await open(`${details}&tab=${tab}`);
    await picture(`site-tab-${tab}`);
  }

  await open(`${details}&tab=invoices`);
  const listed = await text('[data-site-invoices]');
  check([first, second, last].every(i => listed.includes(i.number)), 'the site has its three invoices');
  await open(details);
  check(await page.locator('[data-bill-progress], [data-bill-final], [data-site-step="BillFinal"], [data-site-status="Running"]').count() === 0, 'nothing is left to bill or to take back');

  // a site billed in percent: no measurement is asked for, the final invoice goes on in percent and names what nobody said
  await percentSite({ page, open, go, pick, day, text, check, picture, confirmed, id, issue, mark, contact });
  await open(`/site/Contact?id=${contact}`);
  check((await text('[data-contact-sites]')).includes(mark), 'the contact shows the site');
  await picture('site-contact');
  await confirmedOr(page, go, details, base);
  check(await page.locator('[data-status="Closed"]').count() >= 1, 'the site is closed');
}

/** An order over one line, its site, a state in percent, one invoice at 50 % and the look at the final one. */
async function percentSite({ page, open, go, pick, day, text, check, picture, confirmed, id, issue, mark, contact }) {
  await open('/sales/Orders/Edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), pick(page, '#doc-form [name="Input.ContactId"]', contact)]);
  await go('#doc-form [data-doc-add]');
  const order = id();
  await page.fill('#line-form [name="Line.Name"]', 'Estrich');
  await page.fill('#line-form [name="Line.Quantity"]', '10');
  await page.fill('#line-form [name="Line.UnitPrice"]', '30,00');
  await go('#line-form [data-line-save]');
  await open(`/sales/Orders/Details?id=${order}`);
  await confirmed('form[data-action="confirm"] button[data-confirm]');
  await go('a[href*="/site/Edit"]');
  await page.fill('[name="Name"]', `Anbau ${mark}`);
  await day(page, '#site-form [name="StartDate"]', -20);
  await go('#site-form button[type="submit"].mat-btn--primary');
  const site = id();
  if (await page.locator('[data-site-status="Running"]').count() > 0) {
    await go('[data-site-status="Running"]');
  }

  // a state is from the day it was said, and the page says so
  await open(`/site/Details?id=${site}&tab=measurements`);
  await go('[data-progress-edit]');
  await page.fill('#progress-form [name="Percent"]', '30');
  await day(page, '#progress-form [name="Day"]', -10);
  await go('#progress-form [data-progress-save]');
  await go('[data-progress-edit]');
  check(await page.inputValue('#progress-form [name="Day"]') === '' && (await text('#progress-form')).includes('Stand vom'), 'the day of the state is said and today does not take its place');
  await picture('site-progress');
  await page.fill('#progress-form [name="Percent"]', '');
  await go('#progress-form [data-progress-save]');

  await open(`/site/Invoice?id=${site}&kind=Progress&basis=Percent&percent=50&day=${new Date(Date.now() - 5 * 86400000).toISOString().slice(0, 10)}`);
  check(/150,00/.test(await text('[data-net]')), `half of 300.00 (${await text('[data-net]')})`);
  await go('#billing-form button[type="submit"]');
  const half = await issue(id());
  await open(`/site/Details?id=${site}`);
  check(await page.locator('[data-site-step="BillProgress"]').count() === 1 && await page.locator('[data-site-done]').count() === 0, 'the next step is the next invoice, not a measurement');
  await picture('site-percent');
  await go('[data-site-accept]');
  await day(page, '#site-accept [name="Day"]', -1);
  await go('#site-accept button[type="submit"].mat-btn--primary');
  await open(`/site/Invoice?id=${site}&kind=Final`);
  check(await page.inputValue('#billing-basis [name="basis"]') === 'Percent' && (await text('[data-assumed]')).includes('Estrich'), 'the final invoice goes on in percent and names what nobody said');
  check(/150,00/.test(await text('[data-net]')), `the other half (${await text('[data-net]')})`);
  await picture('site-percent-final');

  // the first invoice is cancelled behind the final one: the site says what to do instead of asking to be closed
  await go('#billing-form button[type="submit"]');
  await issue(id());
  await open(`${invoices}/Details?id=${half.id}`);
  await page.fill('#reason-cancel', 'Falsche Anschrift');
  await confirmed('form[data-action="cancel"] button[data-confirm]');
  await open(`/site/Details?id=${site}`);
  check((await text('[data-final-outdated]')).includes('Storniere die Schlussrechnung') && await page.locator('[data-site-step]').count() === 0, 'the site names the final invoice that has to be made again');
  await picture('site-final-outdated');
}

/** Closes the site, with the question when there is one. */
async function confirmedOr(page, go, details, base) {
  await page.goto(base + details, { waitUntil: 'networkidle' });
  const closing = page.locator('[data-site-status="Closed"]');
  if (await closing.getAttribute('data-confirm')) {
    await closing.click();
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  } else {
    await go('[data-site-status="Closed"]');
  }
}

/** Sets a date field to today plus `days`. */
async function day(page, selector, days) {
  const at = new Date(Date.now() + days * 86400000).toISOString().slice(0, 10);
  await pick(page, selector, at);
}

/** Chooses `value` in a field as its picker does. */
async function pick(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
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
