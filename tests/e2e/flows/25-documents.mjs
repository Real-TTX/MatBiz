// The pages of a document (V-05) on the sample type sample.note: list, a new document with the contact chosen through the picker's source
// (FORM-25), saved with its head when the first line is added; five lines on their own page through "Speichern und nächste" (each item taken by
// the script), one changed, one moved with its button, one deleted; a discount, the totals the server computed, save, then issue it in the view.
// At 390 px the lines are cards. Each run makes documents of its own, so the desktop and the phone run side by side on one database. At 1360 px
// a second document checks what the review of 22.12.2026 found and a browser shows: Enter, late answers of the item lookup, another item and a
// cleared one. Leaving the page asks while something is not stored; the title of a line looks like a link.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'documents-list', path: '/sample/Notes', width: 1360 },
  { name: 'documents-editor', path: '/sample/Notes/Edit', width: 1360 },
  { name: 'documents-editor-phone', path: '/sample/Notes/Edit', width: 390 },
];

const items = ['A-00142', 'A-00063', 'A-00214', 'A-00045', 'A-00118'];

export default async function documents({ page, base, view, check, shot, noOverflow, look }) {
  const edit = base + '/sample/Notes/Edit';
  const lineUrl = base + '/sample/Notes/Line';
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  for (const path of ['/sample/Notes', '/sample/Notes/Edit', '/Settings/PaymentTerms']) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // the contact: the picker asks the page for contacts (FORM-25); choosing one posts the form to ?handler=Contact
  await page.goto(edit, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(edit + '?handler=Contacts&q=Elbblick')).json();
  const cafe = contacts.items?.find(i => i.name.startsWith('Caf\u00e9 Elbblick'));
  check(!!cafe, `the picker finds Café Elbblick (${JSON.stringify(contacts.items?.map(i => i.name))})`);
  await Promise.all([
    page.waitForNavigation({ waitUntil: 'networkidle' }),
    page.evaluate(id => {
      const input = document.querySelector('#doc-form [name="Input.ContactId"]');
      input.value = id;
      input.dispatchEvent(new Event('change', { bubbles: true }));
    }, cafe.value),
  ]);
  check((await page.textContent('#doc-form [data-doc-card]'))?.includes('Caf\u00e9 Elbblick'), 'the card shows the contact');
  check(await page.inputValue('#doc-form [name="Input.Billing.City"]') === 'Hamburg', 'the billing address is the contact\'s');

  // "Position hinzufügen" saves the head as a draft and opens the page of a new line
  await go('#doc-form [data-doc-add]');
  const first = new URL(page.url());
  check(first.pathname === '/sample/Notes/Line' && first.searchParams.get('new') === 'item', `the head is saved and a new line opens (${page.url()})`);
  const id = first.searchParams.get('id');

  // five lines, one after the other through "Speichern und nächste"; the item is filled in by the script, the amount comes from the server
  for (let i = 0; i < items.length; i++) {
    const found = await (await page.request.get(`${lineUrl}?handler=Items&q=${items[i]}`)).json();
    check(found.items?.length > 0, `the picker finds ${items[i]}`);
    check(await page.evaluate(() => !!document.activeElement?.closest('.mat-field')?.querySelector('[name="Line.ItemId"]')), `line ${i + 1}: the focus is in the item`);
    if (i === 0) {
      // the first through the picker itself (the picture shows the chosen item), the others as the picker sets them
      const field = page.locator('#line-form .mat-field', { has: page.locator('input[name="Line.ItemId"]') });
      await field.locator('.mat-picker__trigger').click();
      const panel = page.locator('.mat-picker__panel:not([hidden])');
      await panel.locator('input').first().fill(items[i]);
      await panel.locator('.mat-picker__option:not([hidden])', { hasText: items[i] }).first().click();
    } else {
      await choose(page, found.items[0].value);
    }

    await page.waitForFunction(() => document.querySelector('#line-form [name="Line.Name"]')?.value);
    if (i === 0) {
      await page.fill('#line-form [name="Line.Quantity"]', '12');
      await page.waitForFunction(() => document.querySelector('[data-doc-line-amount]')?.textContent.includes('1.068'));
      check((await page.textContent('[data-doc-line-amount]'))?.includes('1.068,00'), 'the amount of line 1 comes from the server (12 × 89,00)');
      const rate = await page.evaluate(() => document.querySelector('#line-form [name="Line.RateClass"]').closest('.mat-picker').querySelector('.mat-picker__trigger').textContent);
      check(rate?.includes('19'), `the rate on screen is the rate posted (${rate?.trim()})`);
      check(await noOverflow(page), `the page of a line fits ${view.width} px`);
      await top(page, '#line-form');
      await shot('documents-line');
    }

    await go('#line-form [data-line-next]');
    check(new URL(page.url()).searchParams.get('new') === 'item', `line ${i + 1} saved, an empty one follows`);
  }

  // back to the document: five lines to read, each a link to its page
  await go('#line-form [data-line-back]');
  const rows = '#doc-form tbody tr[data-doc-line-id]';
  check(await page.locator(rows).count() === 5, `the document has five lines (${await page.locator(rows).count()})`);

  // one changed on its page
  await go(`${rows}:nth-child(2) [data-doc-line-link]`);
  await page.fill('#line-form [name="Line.Quantity"]', '3');
  await go('#line-form [data-line-save]');
  check((await page.textContent(`${rows}:nth-child(2) td:nth-child(3)`))?.trim() === '3', 'the changed quantity shows in the table');

  // one moved with its button
  const third = await page.getAttribute(`${rows}:nth-child(3)`, 'data-doc-line-id');
  await go(`${rows}:nth-child(3) [data-doc-move="up"]`);
  check(await page.getAttribute(`${rows}:nth-child(2)`, 'data-doc-line-id') === third, 'line 3 is now line 2');

  // one deleted on its page (the page asks first)
  await go(`${rows}:last-child [data-doc-line-link]`);
  await page.click('#line-form [data-line-delete]');
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('dialog[open] button[value="ok"]')]);
  check(await page.locator(rows).count() === 4, 'four lines are left');

  // a discount of the document: the totals follow
  await page.fill('#doc-form [name="Input.Discount"]', '5');
  await page.waitForFunction(() => !document.querySelector('[data-doc-total="discount"]')?.hidden);
  check((await page.textContent('[data-doc-taxes]'))?.includes('19 %'), 'a tax line per rate');
  check(await noOverflow(page), `the document with four lines fits ${view.width} px`);
  if (view.width < 720) {
    const display = await page.evaluate(() => getComputedStyle(document.querySelector('#doc-form table[data-doc-lines] tbody tr')).display);
    check(display !== 'table-row', `at 390 px the lines are cards (${display})`);
  } else {
    const layout = await lines(page);
    check(layout.fits, `the lines need no sideways scrolling at ${view.width} px (${layout.scrollWidth} > ${layout.clientWidth})`);
    check(layout.headers && layout.amount, 'every column heading and the amount of line 1 lie inside the card');
  }

  // the title of a line looks like the link of a list (on the phone the title of the card) and stands flush with the item number below it
  const title = await page.evaluate(() => {
    const button = document.querySelector('#doc-form tbody tr[data-doc-line-id] [data-doc-line-link]');
    const number = button.parentElement.querySelector('.mat-mono');
    const link = document.createElement('a');
    link.href = '#';
    link.textContent = 'x';
    button.parentElement.append(link);
    const [b, l] = [getComputedStyle(button), getComputedStyle(link)];
    const result = {
      same: b.color === l.color && b.fontWeight === l.fontWeight && b.fontSize === l.fontSize && b.textDecorationLine === l.textDecorationLine,
      plain: b.backgroundColor === 'rgba(0, 0, 0, 0)' && b.borderTopWidth === '0px' && b.paddingLeft === '0px',
      shift: Math.round(button.getBoundingClientRect().left - number.getBoundingClientRect().left),
      looks: `${b.color} ${b.fontWeight} / ${l.color} ${l.fontWeight}`,
    };
    link.remove();
    return result;
  });
  check(title.same && title.plain, `the title of a line looks like a link (${title.looks})`);
  check(title.shift === 0, `the title stands flush with the item number (${title.shift} px)`);

  await pictures(page, shot, 'documents-editor');

  // the title of a line saves the head first: the discount typed above is still there when the person comes back
  await go(`${rows}:first-child [data-doc-line-link]`);
  check(new URL(page.url()).pathname === '/sample/Notes/Line', 'the title of a line opens its page');
  await go('#line-form [data-line-back]');
  check(await page.inputValue('#doc-form [name="Input.Discount"]') === '5', 'the discount typed before opening a line is stored');

  // save: the draft opens again with its lines and the discount
  await go('#doc-form .mat-btn-row--form button[type="submit"]:not([formaction])');
  const saved = new URL(page.url());
  check(saved.pathname === '/sample/Notes/Edit' && saved.searchParams.get('id') === id, `saving opens the draft (${page.url()})`);
  check(await page.locator(rows).count() === 4, 'the draft has four lines');
  const gross = (await page.textContent('[data-doc-total="gross"]'))?.trim();

  // leaving asks while something is not stored (V-05c-5): another term chosen in its picker, the page after "Brutto"; the saved page does not
  const draftUrl = page.url();
  const fresh = async () => {
    const accept = dialog => dialog.accept();
    page.on('dialog', accept);
    await page.goto(draftUrl, { waitUntil: 'networkidle' });
    page.off('dialog', accept);
  };
  const leave = async () => {
    let asked = '';
    const answer = dialog => {
      asked = dialog.type();
      return dialog.dismiss();
    };
    page.on('dialog', answer);
    await page.locator('.mat-crumbs a[href]:visible, #doc-form a.mat-btn[href]:visible').first().click({ noWaitAfter: true });
    await page.waitForTimeout(700);
    page.off('dialog', answer);
    return asked === 'beforeunload' ? 'asks' : new URL(page.url()).pathname;
  };
  const term = page.locator('#doc-form .mat-field', { has: page.locator('[name="Input.PaymentTerm"]') });
  if (await term.locator('.mat-picker__trigger').count() > 0) {
    await term.locator('.mat-picker__trigger').click();
    await page.locator('.mat-picker__panel:not([hidden]) .mat-picker__option:not([aria-selected="true"]):not([hidden])').first().click();
  } else {
    const other = await page.evaluate(() => [...document.querySelectorAll('#doc-form [name="Input.PaymentTerm"] option')].find(o => !o.selected)?.value);
    await page.selectOption('#doc-form [name="Input.PaymentTerm"]', other);
  }

  check(await leave() === 'asks', 'another term chosen in its picker: leaving asks first');
  await fresh();
  await go('#doc-form [data-mode="Gross"]');
  check(await leave() === 'asks', 'the page after "Brutto" (nothing stored): leaving asks first');
  await fresh();
  const left = await leave();
  check(left !== 'asks' && left !== '/sample/Notes/Edit', `the saved page leaves without a question (${left})`);

  // the view: issue it (the question first); it gets its number
  await page.goto(`${base}/sample/Notes/Details?id=${id}`, { waitUntil: 'networkidle' });
  check(await noOverflow(page), `the view fits ${view.width} px`);
  await page.locator('form[data-action="issue"] button[data-confirm]').click();
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('dialog[open] button[value="ok"]')]);
  check(await page.getAttribute('[data-doc-state]', 'data-doc-state') === 'open', 'the document is issued ("Offen")');
  check((await page.textContent('h1'))?.includes('BN-'), `it has its number (${(await page.textContent('h1'))?.trim()})`);
  check((await page.textContent('[data-doc-total="gross"]'))?.trim() === gross, `the view shows the same gross total (${gross})`);
  check(await page.locator('form[data-action="finish"]').count() === 1, 'the next action of its state is offered');
  await page.evaluate(() => window.scrollTo(0, 0));
  await shot('documents-view');

  if (view.width === 1360) {
    await review(page, edit, lineUrl, check);
  }
}

/** Chooses the item `id` in the picker of the page of a line, as the picker does. */
async function choose(page, id) {
  await page.evaluate(value => {
    const input = document.querySelector('#line-form [name="Line.ItemId"]');
    input.value = value;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, id);
}

/**
 * The findings of the review of 22.12.2026 a browser shows: Enter on the document never presses net/gross (V-05-pages-3), the answer of the item
 * lookup never overwrites what was typed meanwhile and only the last choice counts (pages-7), another item replaces the description, a cleared
 * one leaves no number (pages-11).
 */
async function review(page, edit, lineUrl, check) {
  const ids = [];
  for (const number of ['A-00142', 'A-00063']) {
    ids.push((await (await page.request.get(`${lineUrl}?handler=Items&q=${number}`)).json()).items[0].value);
  }

  // Enter in a field of a gross document: it stays gross, nothing is left
  await page.goto(edit, { waitUntil: 'networkidle' });
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#doc-form [data-mode="Gross"]')]);
  const url = page.url();
  await page.focus('#doc-form [name="Input.Reference"]');
  await page.keyboard.press('Enter');
  await page.waitForLoadState('networkidle');
  check(page.url() === url && await page.inputValue('#doc-form [name="Input.PriceMode"]') === 'Gross', 'Enter in a field keeps the price mode and the page');

  // a late answer: the quantity typed meanwhile stays
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#doc-form [data-doc-add]')]);
  let delays = [800];
  await page.route(/handler=Item(&|$)/, async route => {
    await new Promise(resolve => setTimeout(resolve, delays.shift() ?? 0));
    await route.continue();
  });
  const late = page.waitForResponse(r => /handler=Item(&|$)/.test(r.url()));
  await choose(page, ids[0]);
  await page.fill('#line-form [name="Line.Quantity"]', '12');
  const firstAnswer = await (await late).json();
  await page.waitForFunction(name => document.querySelector('#line-form [name="Line.Name"]').value === name, firstAnswer.line.name);
  check(await page.inputValue('#line-form [name="Line.Quantity"]') === '12', 'the quantity typed while the item was looked up stays');
  check(await page.inputValue('#line-form [name="Line.Description"]') === (firstAnswer.line.description ?? ''), 'the item brings its description');

  // A, then B: A's answer comes last and counts for nothing; B replaces text, number and description
  delays = [1200, 0];
  const answers = [];
  page.on('response', r => { if (/handler=Item(&|$)/.test(r.url())) { answers.push(r); } });
  await choose(page, ids[0]);
  await page.waitForTimeout(100);
  await choose(page, ids[1]);
  await page.waitForTimeout(2000);
  const bodies = await Promise.all(answers.map(r => r.json()));
  const second = bodies.find(b => b.line?.itemNumber === 'A-00063');
  check(bodies.length === 2 && bodies[0] === second, `both answers came, B's first (${bodies.map(b => b.line?.itemNumber)})`);
  check(await page.inputValue('#line-form [name="Line.ItemNumber"]') === 'A-00063'
    && await page.inputValue('#line-form [name="Line.Name"]') === second?.line?.name, 'the line has the number and the text of the last choice');
  check(await page.inputValue('#line-form [name="Line.Description"]') === (second?.line?.description ?? ''), 'another item replaces the description');
  await page.unroute(/handler=Item(&|$)/);

  // the item cleared, a free text written: no number of the old item is saved
  await page.evaluate(() => {
    const input = document.querySelector('#line-form [name="Line.ItemId"]');
    input.value = '';
    input.dispatchEvent(new Event('change', { bubbles: true }));
  });
  await page.fill('#line-form [name="Line.Name"]', 'Montage');
  check(await page.inputValue('#line-form [name="Line.ItemNumber"]') === '', 'a cleared item leaves no number');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#line-form [data-line-save]')]);
  const id = new URL(page.url()).searchParams.get('id');
  await page.goto(`${edit.replace('/Edit', '/Details')}?id=${id}`, { waitUntil: 'networkidle' });
  check(!(await page.textContent('body')).includes('A-00063'), 'the view shows no number of the old item');
}

/** Scrolls the page and every box around `selector` to the top, takes the focus away and closes the toasts (for a picture). */
async function top(page, selector) {
  await page.evaluate(sel => {
    for (let el = document.querySelector(sel); el; el = el.parentElement) {
      el.scrollTop = 0;
    }

    window.scrollTo(0, 0);
    document.activeElement?.blur();
    document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
  }, selector);
}

/** How the table of the lines sits in its card: sideways scrolling, column headings and the first amount inside the card. */
async function lines(page) {
  return page.evaluate(() => {
    const table = document.querySelector('#doc-form table[data-doc-lines]');
    const wrap = table.closest('.mat-table-wrap');
    const card = table.closest('.mat-card').getBoundingClientRect();
    const inside = el => {
      const r = el.getBoundingClientRect();
      return r.width > 0 && r.left >= card.left - 1 && r.right <= card.right + 1;
    };
    return {
      fits: wrap.scrollWidth <= wrap.clientWidth,
      scrollWidth: wrap.scrollWidth,
      clientWidth: wrap.clientWidth,
      headers: [...table.querySelectorAll('thead th')].every(inside),
      amount: inside(table.querySelector('tbody tr [data-doc-amount]')),
    };
  });
}

/** Two pictures of the document: scrolled to the top (head and side) and at the lines; no caret, no toast over the page. */
async function pictures(page, shot, name) {
  await top(page, '#doc-form');
  await shot(`${name}-top`);
  await page.evaluate(() => document.querySelector('#doc-form [data-doc-lines-card]').scrollIntoView({ block: 'start' }));
  await shot(`${name}-lines`);
}
