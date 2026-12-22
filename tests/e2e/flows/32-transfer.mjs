// Import and export (K-21) with the notes of the sample module: upload a CSV file whose headers are not recognised, match the columns by hand,
// check (one row without a title), import, then export the list of notes with its search and sort from "Exportieren" and read that file in
// again (its headers are recognised). The three pages of an import fit 390 px (the mapping is a list of field and choice). The notes carry the
// view's name, so the desktop and the phone run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'transfer', path: '/transfer', width: 1360 },
  { name: 'transfer-import', path: '/transfer/import?type=sample.notes', width: 1360 },
  { name: 'transfer-phone', path: '/transfer', width: 390 },
];

export default async function transfer({ page, base, view, check, shot, noOverflow, look }) {
  const prefix = `Import ${view.name}`;

  // the overview: what may be imported and exported
  const response = await page.goto(base + '/transfer', { waitUntil: 'networkidle' });
  check(response?.status() === 200, `/transfer answers 200 (${response?.status()})`);
  check((await look(page)) === 'airy', '/transfer has data-look="airy"');
  check(await page.isVisible('main #transfer-import [data-target="sample.notes"]'), 'the notes are a target');
  check(await page.isVisible('main #transfer-export [data-source="sample.notes"]'), 'the notes are a source');
  check(await noOverflow(page), `/transfer fits ${view.width} px`);

  // step 1: the fields of the notes and the upload; the headers of this file are not recognised
  await page.goto(base + '/transfer/import?type=sample.notes', { waitUntil: 'networkidle' });
  check(await page.isVisible('main #import-fields [data-field="title"]'), 'the page names the fields of the target');
  check(await noOverflow(page), `the upload fits ${view.width} px`);
  const file = `\u00dcberschrift;Notiz;Extra\n${prefix} 1;Eins;x\n${prefix} 2;Zwei;y\n;ohne Titel;z\n${prefix} 3;Drei;w\n`;
  await upload(page, `notizen-${view.name}.csv`, Buffer.from(file, 'utf8'));
  check(new URL(page.url()).pathname.toLowerCase() === '/transfer/job', `the upload opens the mapping (${page.url()})`);
  check(await noOverflow(page), `the mapping fits ${view.width} px`);
  if (view.width < 720) {
    const box = await page.locator('main #job-mapping .mat-card').boundingBox();
    check(box !== null && box.width <= view.width, 'at 390 px the mapping is one column of field and choice');
  }

  // step 2: match the columns by hand, check
  await choose(page, 'Map[title]', '0');
  await choose(page, 'Map[body]', '1');
  await shot('transfer-mapping');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main #job-check')]);
  check((await page.textContent('main #job-valid'))?.trim() === '3', `the check finds 3 rows fine (${await page.textContent('main #job-valid')})`);
  check((await page.textContent('main #job-invalid'))?.trim() === '1', 'and 1 row with an error');
  check((await page.locator('main #job-errors tbody tr').count()) === 1, 'the error is listed');
  check((await page.textContent('main #job-errors tbody td.mat-table__keep-label'))?.trim() === '4', 'at line 4 of the file');
  check(await noOverflow(page), `the result of the check fits ${view.width} px`);

  // step 3: import
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main #job-run')]);
  check(await page.isVisible('main #job-done'), 'the import is done');
  check((await page.textContent('main #job-imported'))?.trim() === '3', `3 notes are imported (${await page.textContent('main #job-imported')})`);
  const report = await page.request.get(base + (await page.getAttribute('main #job-error-report', 'href')));
  check(report.status() === 200 && (await report.text()).includes('Zeile;Spalte;Meldung'), 'the error list downloads as CSV');
  check(await noOverflow(page), `the result fits ${view.width} px`);
  await shot('transfer-done');

  // export from the list of notes: its search and its sort (title, descending), without pages
  await page.goto(`${base}/sample?view=all&q=${encodeURIComponent(prefix)}&sort=title&dir=desc`, { waitUntil: 'networkidle' });
  const href = await page.getAttribute('main [data-list-export]', 'href');
  check(href?.startsWith('/transfer/export?type=sample.notes') && href.includes('dir=desc'), `the list offers "Exportieren" with its state (${href})`);
  check(await noOverflow(page), `the list with "Exportieren" fits ${view.width} px`);
  const exported = await page.request.get(base + href);
  check(exported.status() === 200 && (exported.headers()['content-type'] ?? '').startsWith('text/csv'), `the export is a CSV file (${exported.status()})`);
  const text = await exported.text();
  const titles = text.split(/\r?\n/).slice(1).filter(l => l.length > 0).map(l => l.split(';')[0]);
  check(JSON.stringify(titles) === JSON.stringify([`${prefix} 3`, `${prefix} 2`, `${prefix} 1`]), `the file has the 3 notes of the search, sorted descending (${titles})`);

  // the exported file goes back in: its headers are recognised
  await page.goto(base + '/transfer/import?type=sample.notes', { waitUntil: 'networkidle' });
  await upload(page, `export-${view.name}.csv`, await exported.body());
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main #job-check')]);
  check((await page.textContent('main #job-valid'))?.trim() === '3' && (await page.textContent('main #job-invalid'))?.trim() === '0', 'the exported file checks without an error');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main #job-run')]);
  check((await page.textContent('main #job-imported'))?.trim() === '3', 'and imports its 3 notes again');
  await page.goto(`${base}/sample?view=all&q=${encodeURIComponent(prefix)}`, { waitUntil: 'networkidle' });
  check((await page.textContent('main .mat-list .mat-toolbar__info'))?.includes('6'), 'the list now has 6 notes of this view');
}

/** Puts a file into the upload of /transfer/import and sends it. */
async function upload(page, name, buffer) {
  await page.setInputFiles('main #import-form input[type="file"]', { name, mimeType: 'text/csv', buffer });
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main #import-form button[type="submit"]:not([formaction])')]);
}

/** Sets a choice (a native select or a MatUi picker). */
async function choose(page, name, value) {
  await page.evaluate(([n, v]) => {
    const input = document.querySelector(`main [name="${n}"]`);
    const wrapper = input?.closest('[data-picker]');
    if (wrapper && window.MatUi?.picker?.set) {
      window.MatUi.picker.set(wrapper, v);
    } else if (input) {
      input.value = v;
      input.dispatchEvent(new Event('change', { bubbles: true }));
    }
  }, [name, value]);
}
