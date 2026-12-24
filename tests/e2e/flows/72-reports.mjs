// The reports (W-05): an invoice of last year is written, so both years have values; the period is switched and the figures follow; a figure leads to its single values and those to their
// document; a view "Umsatz nach Kunde" is made with the form, run, loaded as CSV, changed and deleted; "Heute" has the key figure and the chart. In 1360 px and in 390 px; each run writes an
// invoice and a view of its own, so both views run side by side on one database.
import fs from 'node:fs';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'reports', path: '/reports?period=year', width: 1360 },
  { name: 'reports-facts', path: '/reports/Facts', width: 1360 },
  { name: 'reports-phone', path: '/reports?period=year', width: 390 },
];

export default async function reports({ page, base, view, check, shot, noOverflow, look }) {
  const go = target => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), typeof target === 'string' ? page.click(target) : target.click()]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const revenue = async address => Number(/data-figure="revenue" data-value="([^"]*)"/.exec(await (await page.request.get(base + address)).text())?.[1] ?? 0);
  const drawn = () => page.evaluate(() => [1, 2].map(i => [...document.querySelectorAll('#reports-chart .mat-chart__data tbody tr')].reduce((sum, row) => sum + Number(row.children[i].dataset.value || 0), 0)));
  const same = (a, b) => Math.abs(a - b) < 0.005;
  const value = async name => Number(await page.getAttribute(`[data-figure="${name}"]`, 'data-value'));
  const fits = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${name}: nothing is typed inside a table`);
    await tableFits(page, 'main', view, check, name);
    await named(page, view, check, name);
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

  // an invoice of last year: its event tells the reports a moment later
  const lastYear = new Date().getFullYear() - 1;
  const past = `/reports?period=year&day=${lastYear}-06-15`;
  const before = await revenue(past);
  const price = view.width < 720 ? 2350 : 4800;
  await invoice(page, base, go, `${lastYear}-03-10`, 'Beschallung', price);
  let earlier = await revenue(past);
  for (let round = 0; round < 40 && earlier === before; round++) {
    await page.waitForTimeout(500);
    earlier = await revenue(past);
  }

  check(same(earlier, before + price), `the invoice of ${lastYear} counts ${price} € (${before} -> ${earlier})`);

  // the year: five figures, the chart of both years with its table, the best customers and items
  await open('/reports?period=year');
  check((await look(page)) === 'airy', '/reports has data-look="airy"');
  for (const name of ['revenue', 'orders', 'payments', 'expense', 'invoices']) {
    check(await value(name) > 0, `the demo has ${name} (${await value(name)})`);
  }

  check(await page.locator('#reports-chart svg').count() > 0, 'the chart is drawn');
  const heads = await page.locator('#reports-chart .mat-chart__data thead th').allTextContents();
  check(heads.map(h => h.trim()).slice(1).join() === `${lastYear + 1},${lastYear}`, `the table of the chart has both years (${heads.join()})`);
  const sums = await drawn();
  check(same(sums[0], await value('revenue')) && same(sums[1], earlier), `the chart adds up to both years (${sums.join(' / ')})`);
  check(await page.locator('#reports-top-contacts tbody tr').count() > 0 && await page.locator('#reports-top-items tbody tr').count() > 0, 'there are best customers and items');
  await legible(page, '#reports-chart', check, 'the chart of the year');
  await picture('reports-year');
  await picture('reports-year-top', '#reports-top-contacts');

  // the switch: the figures follow the period, week by week and day by day
  const full = await value('revenue');
  for (const kind of ['quarter', 'month', 'week']) {
    await go(`#reports-kinds [data-period="${kind}"]`);
    check(await page.getAttribute(`#reports-kinds [data-period="${kind}"]`, 'aria-current') === 'page', `the ${kind} is chosen`);
    check(await page.getAttribute('#reports-period', 'data-from') === start(kind), `the ${kind} starts ${start(kind)} (${await page.getAttribute('#reports-period', 'data-from')})`);
    check(same((await drawn())[0], await value('revenue')), `the chart of the ${kind} adds up to its revenue (${await value('revenue')} of ${full})`);
    await fits(`the ${kind}`);
    if (await page.locator('#reports-chart svg').count() > 0) {
      await legible(page, '#reports-chart', check, `the chart of the ${kind}`);
    }

    await picture(`reports-${kind}`);
  }

  await go('#reports-kinds [data-period="year"]');
  await go('#reports-previous');
  const back = await value('revenue');
  check(same(back, earlier), `one step back is ${lastYear} (${back})`);
  await go('#reports-kinds [data-period="quarter"]');
  check(!same(await value('revenue'), back), `"Quartal" changes the figures (${back} -> ${await value('revenue')})`);

  // a figure is the sum of its single values, and a single value leads to its document
  await go('#reports-figures [data-figure="revenue"]');
  check(new URL(page.url()).pathname === '/reports/Facts', 'the revenue leads to its single values');
  await fits('the single values');
  await picture('reports-facts');
  await go(page.locator('[data-facts] tbody a[href*="/invoicing/"]').first());
  check(new URL(page.url()).pathname.startsWith('/invoicing/'), `a single value leads to its document (${new URL(page.url()).pathname})`);
  await open('/reports/Facts');
  await go('#reports-rebuild');
  check((await text('body')).includes('alles war schon da'), 'reading everything anew changes nothing');

  // a view of one's own
  await open('/reports');
  await go('#reports-view-new');
  await fits('the form of a view');
  const name = `Umsatz nach Kunde ${view.width}`;
  await page.fill('[name="Name"]', name);
  await set(page, '#reports-view [name="Measure"]', 'revenue');
  await set(page, '#reports-view [name="GroupBy"]', 'contact');
  await set(page, '#reports-view [name="Period"]', 'thisYear');
  await set(page, '#reports-view [name="Compare"]', 'lastYear');
  await set(page, '#reports-view [name="Display"]', 'bar');
  await picture('reports-view-edit');
  await go('#reports-view button[type="submit"]:not([formaction])');
  check((await text('h1')) === name, `the view runs (${await text('h1')})`);
  await fits('the view');
  await legible(page, '#reports-view-chart', check, 'the chart of the view');
  const rows = await page.locator('#reports-view-table tbody tr:not([data-total])').count();
  const total = await text('#reports-view-table [data-total] [data-column="value"]');
  check(rows > 1 && total.startsWith(money(full)), `its customers add up to the year (${total})`);
  await picture('reports-view');
  await picture('reports-view-table', '#reports-view-table');

  // the same rows as a file
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('#reports-view-csv')]);
  const csv = fs.readFileSync(await download.path(), 'utf8').replace(/^\uFEFF/, '').trim().split('\r\n');
  check(download.suggestedFilename() === `${name}.csv`, `the file is called ${download.suggestedFilename()}`);
  check(csv.length === rows + 1 && csv[0].startsWith('Kunde;Umsatz netto;Vorjahr;'), `the file has the ${rows} rows of the table (${csv.length - 1}, ${csv[0]})`);
  const first = (await text('#reports-view-table tbody tr:first-child td:first-child'));
  check(csv[1].startsWith(first) || csv[1].startsWith(`"${first}`), `the first row is the same (${csv[1]})`);

  // about one customer, and about everyone again: the cross in the field empties it
  await go('#reports-view-edit');
  check(await page.inputValue('[name="GroupBy"]') === 'contact', 'the form has the stored view');
  const hotel = (await (await page.request.get(`${base}/reports/Views/Edit?handler=Contacts&q=Hafenblick`)).json()).items[0].value;
  await set(page, '#reports-view [name="ContactId"]', hotel);
  await go('#reports-view button[type="submit"]:not([formaction])');
  check(await page.locator('#reports-view-table tbody tr:not([data-total])').count() === 1, 'the view is about one customer');
  await go('#reports-view-edit');
  const customer = page.locator('.mat-picker', { has: page.locator('[name="ContactId"]') });
  check((await customer.locator('.mat-picker__value').textContent()).includes('Hafenblick'), 'the form names the customer');
  await picture('reports-view-edit-customer');
  await customer.locator('.mat-picker__clear').click();
  await go('#reports-view button[type="submit"]:not([formaction])');
  check(await page.locator('#reports-view-table tbody tr:not([data-total])').count() === rows, 'emptied, it is about every customer again');

  // the other ways to draw it
  await go('#reports-view-edit');
  for (const [group, compare, display] of [['contact', 'none', 'ring'], ['month', 'lastYear', 'line'], ['taxCase', 'none', 'table']]) {
    await set(page, '#reports-view [name="GroupBy"]', group);
    await set(page, '#reports-view [name="Compare"]', compare);
    await set(page, '#reports-view [name="Display"]', display);
    await go('#reports-view button[type="submit"]:not([formaction])');
    check(await page.locator('#reports-view-chart').count() === (display === 'table' ? 0 : 1), `the view by ${group} as ${display}`);
    await fits(`the view by ${group} as ${display}`);
    await picture(`reports-view-${display}`);
    await go('#reports-view-edit');
  }

  await page.click('#reports-view [formaction*="handler=Delete"]');
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await go('dialog[open] button[value="ok"]');
  check(new URL(page.url()).pathname === '/reports' && !(await text('#reports-views')).includes(name), 'the view is deleted');

  // "Heute": the key figure and the chart, and the way from them
  await page.goto(`${base}/?period=month`, { waitUntil: 'networkidle' });
  check(await page.isVisible('main #home-tiles [data-tile="reports.revenue"]'), '"Heute" has the revenue');
  check(await page.locator('main #home-tiles [data-tile="reports.revenueByMonth"] svg').count() > 0, '"Heute" has the chart');
  check(await noOverflow(page), `"Heute" fits ${view.width} px`);
  const broken = await page.evaluate(() => [...document.querySelectorAll('main [data-tile-kind="kpi"] .mat-stat__value')].filter(value => {
    const range = document.createRange();
    range.selectNodeContents(value);
    return new Set([...range.getClientRects()].filter(r => r.width > 0).map(r => Math.round(r.top / 8))).size > 1;
  }).map(value => value.textContent.trim()));
  check(broken.length === 0, `no amount on "Heute" breaks${broken.length ? ` (${broken.join(', ')})` : ''}`);
  await legible(page, 'main #home-tiles [data-tile="reports.revenueByMonth"]', check, 'the chart on "Heute"');
  await picture('reports-today');
  await picture('reports-today-chart', 'main #home-tiles [data-tile="reports.revenueByMonth"]');
  const shown = await text('main #home-tiles [data-tile="reports.revenue"]');
  await go(page.locator('main #home-tiles [data-tile="reports.revenue"]').locator('xpath=self::a|.//a').first());
  check(new URL(page.url()).pathname === '/reports', 'the tile leads to the reports');
  check(await page.getAttribute('#reports-period', 'data-from') === start('month') && shown.includes(money(await value('revenue'))), `with the month and the amount of the tile (${shown})`);
}

/** The first day of the week, month or quarter that holds today, as the page writes it into its address. */
function start(kind) {
  const day = new Date();
  if (kind === 'week') day.setDate(day.getDate() - (day.getDay() + 6) % 7);
  else day.setMonth(kind === 'quarter' ? Math.floor(day.getMonth() / 3) * 3 : day.getMonth(), 1);
  return [day.getFullYear(), day.getMonth() + 1, day.getDate()].map(n => String(n).padStart(2, '0')).join('-');
}

/** An amount as the German page writes it, without the sign of the currency. */
function money(value) {
  return value.toLocaleString('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

/** An issued invoice for Hotel Hafenblick over one line, dated `day`. */
async function invoice(page, base, go, day, name, price) {
  const invoices = '/invoicing/Invoices';
  await page.goto(`${base}${invoices}/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}${invoices}/Edit?handler=Contacts&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contact)]);
  await set(page, '#doc-form [name="Input.DocumentDate"]', day);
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

/** Sets `value` in a field as a person or its picker does. */
async function set(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

/** On a phone every figure of a table says what it is: the name of its column stands in front of it. */
async function named(page, view, check, name) {
  if (view.width >= 720) return;
  const silent = await page.evaluate(() => [...document.querySelectorAll('main table:not(.mat-chart__data) tbody td.mat-num')].filter(td => {
    const label = getComputedStyle(td, '::before');
    return td.getBoundingClientRect().width > 1 && td.textContent.trim() && (label.position !== 'static' || label.content === 'none' || label.content === '""');
  }).map(td => `${td.dataset.label}: ${td.textContent.trim()}`));
  check(silent.length === 0, `${name}: every figure has its name${silent.length ? ` (${silent.slice(0, 5).join(', ')})` : ''}`);
}

/** The words of a chart lie inside it and not on each other. */
async function legible(page, scope, check, name) {
  const wrong = await page.evaluate(sel => {
    const svg = document.querySelector(`${sel} svg`);
    if (!svg) return ['no picture'];
    const box = svg.getBoundingClientRect();
    const words = [...svg.querySelectorAll('text')].filter(t => t.textContent.trim() && getComputedStyle(t).visibility !== 'hidden').map(t => ({ text: t.textContent.trim(), at: t.getBoundingClientRect() }))
      .filter(w => w.at.width > 0);
    const out = words.filter(w => w.at.left < box.left - 1 || w.at.right > box.right + 1).map(w => `${w.text} sticks out`);
    for (let i = 0; i < words.length; i++) {
      for (const other of words.slice(i + 1)) {
        const a = words[i].at, b = other.at;
        if (Math.min(a.right, b.right) - Math.max(a.left, b.left) > 1 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 2) out.push(`${words[i].text} on ${other.text}`);
      }
    }
    return out;
  }, scope);
  check(wrong.length === 0, `${name}: every word can be read${wrong.length ? ` (${wrong.slice(0, 5).join(', ')})` : ''}`);
}

/** At 1360 px no table of `scope` is wider than its card, and no amount breaks into two lines; at 390 px nothing of a table is cut off. */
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
