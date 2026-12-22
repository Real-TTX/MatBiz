// The list toolkit and saved views (K-12) on the notes of the sample module: 22 notes of this view (every second without text), then search, filter
// in the dialog, sort in the dialog, page, save the view as the default with one column less, open the bare list (the default view applies) and delete
// the view again. At 390 px the rows are cards and toolbar, views and pager stay usable. The notes carry the view's name, so the desktop and the phone
// run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'lists-notes', path: '/sample?view=all', width: 1360 },
  { name: 'lists-notes-phone', path: '/sample?view=all', width: 390 },
  { name: 'lists-views', path: '/Views', width: 1360 },
];

const list = 'main .mat-list';

export default async function lists({ page, base, view, check, shot, noOverflow, look }) {
  const prefix = `Liste ${view.name}`;

  // 22 notes through the form of the page (one token for all of them)
  await page.goto(base + '/sample/Edit', { waitUntil: 'networkidle' });
  const token = await page.inputValue('main form input[name="__RequestVerificationToken"]');
  for (let i = 1; i <= 22; i++) {
    const title = `${prefix} ${String(i).padStart(2, '0')}`;
    await page.request.post(base + '/sample/Edit', { form: { Title: title, Body: i % 2 === 0 ? '' : `Text ${i}`, __RequestVerificationToken: token }, maxRedirects: 0 });
  }

  // the list as it is: views row, toolbar, table, pager
  const response = await page.goto(base + '/sample?view=all', { waitUntil: 'networkidle' });
  check(response?.status() === 200, `/sample answers 200 (${response?.status()})`);
  check((await look(page)) === 'airy', '/sample has data-look="airy"');
  check(await page.isVisible(`${list} nav.mat-tabs[data-views] a.is-active[aria-current="page"]`), 'the tab "Alle" is the current view');
  check(await noOverflow(page), `the list fits ${view.width} px`);

  // search: a field in the toolbar, Enter sends it
  await page.fill(`${list} input[name="q"]`, prefix);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.press(`${list} input[name="q"]`, 'Enter')]);
  check(new URL(page.url()).searchParams.get('q') === prefix, `the search is in the address (${page.url()})`);
  check(await rows(page) === 20, `the first page has 20 rows (${await rows(page)})`);
  check((await page.textContent(`${list} .mat-toolbar__info`))?.includes('22'), 'the toolbar counts 22 matching notes');

  // page 2 through the pager under the table
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(`${list} .mat-pager a[rel="next"]`)]);
  check(new URL(page.url()).searchParams.get('page') === '2', `the pager opens page 2 (${page.url()})`);
  check(await rows(page) === 2, `page 2 has the last 2 rows (${await rows(page)})`);

  // sort in the dialog: title, descending
  await page.click(`${list} button[data-dialog-open="sample-notes-sort"]`);
  await page.waitForSelector('#sample-notes-sort[open]');
  await page.click('#sample-notes-sort label:has(#sample-notes-sort-by-title)');
  await page.click('#sample-notes-sort label:has(#sample-notes-dir-desc)');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#sample-notes-sort button[type="submit"]')]);
  check((await titles(page))[0] === `${prefix} 22`, `sorted descending, ${prefix} 22 comes first (${(await titles(page))[0]})`);

  // filter in the dialog: without text
  await page.click(`${list} button[data-dialog-open="sample-notes-filter"]`);
  await page.waitForSelector('#sample-notes-filter[open]');
  await page.click('#sample-notes-filter label:has(#sample-notes-f-text-without)');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#sample-notes-filter button[type="submit"]')]);
  check(await rows(page) === 11, `the filter leaves the 11 notes without text (${await rows(page)})`);
  check(await page.isVisible(`${list} .mat-chips .mat-chip`), 'the filter in effect is a chip');
  check(await noOverflow(page), `the filtered list fits ${view.width} px`);
  if (view.width < 720) {
    const display = await page.evaluate(() => getComputedStyle(document.querySelector('main .mat-table tbody tr')).display);
    check(display !== 'table-row' && await page.locator('main .mat-table thead').evaluate(h => h.getBoundingClientRect().height <= 1), `at 390 px the rows are cards (${display})`);
    check(await page.isVisible(`${list} button[data-dialog-open="sample-notes-filter"]`) && await page.isVisible(`${list} input[name="q"]`), 'search and filter stay in reach');
  }
  await shot('lists-filtered');

  // save the view: name, default, without the column "Text"
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(`${list} a[data-view-save]`)]);
  check(new URL(page.url()).pathname === '/Views/Edit', `"Ansicht speichern" opens the page of a view (${page.url()})`);
  check(await noOverflow(page), `the page of a view fits ${view.width} px`);
  const name = `Ohne Text ${view.name}`;
  await page.fill('main input[name="Name"]', name);
  await page.click('main label.mat-switch:has(input[name="IsDefault"])');
  await page.click('main label[for="col-body"]');
  check(!(await page.isChecked('#col-body')), 'the column "Text" is cleared');
  await shot('lists-view-edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main form button[type="submit"]:not([formaction])')]);
  const saved = new URL(page.url());
  check(saved.pathname === '/sample' && saved.searchParams.has('view'), `saving opens the list with the view (${page.url()})`);
  check((await page.textContent(`${list} nav.mat-tabs a.is-active`))?.includes(name), 'the new view is the current tab');
  check(await page.locator(`${list} th[data-column="body"]`).count() === 0, 'the column "Text" is gone');
  check(await rows(page) === 11, `the view shows the 11 notes without text (${await rows(page)})`);

  // the bare list: the default view applies
  await page.goto(base + '/sample', { waitUntil: 'networkidle' });
  check((await page.textContent(`${list} nav.mat-tabs a.is-active`))?.includes(name), 'the bare list opens the default view');
  check(await rows(page) === 11 && await page.locator(`${list} th[data-column="body"]`).count() === 0, 'with its filter and its columns');
  check(await noOverflow(page), `the list with the view fits ${view.width} px`);

  // the overview of the views, then delete this one (the later flows see the plain list)
  await page.goto(base + '/Views', { waitUntil: 'networkidle' });
  check((await page.textContent('main'))?.includes(name), '/Views lists the view');
  check(await noOverflow(page), `/Views fits ${view.width} px`);
  const id = new URL(saved).searchParams.get('view');
  await page.goto(`${base}/Views/Edit?id=${id}`, { waitUntil: 'networkidle' });
  const editToken = await page.inputValue('main form input[name="__RequestVerificationToken"]');
  const deleted = await page.request.post(`${base}/Views/Edit?id=${id}&handler=Delete`, { form: { Id: id, __RequestVerificationToken: editToken }, maxRedirects: 0 });
  check(deleted.status() === 302, `the view is deleted (${deleted.status()})`);
  await page.goto(base + '/sample', { waitUntil: 'networkidle' });
  check(await page.isVisible(`${list} nav.mat-tabs a.is-active[href="/sample?view=all"]`), 'without the view the bare list is "Alle" again');
}

/** The rows of the table of the list. */
async function rows(page) {
  return page.locator('main .mat-table tbody tr').count();
}

/** The titles of the rows, in their order. */
async function titles(page) {
  return page.locator('main .mat-table tbody td[data-column="title"] a').allTextContents();
}
