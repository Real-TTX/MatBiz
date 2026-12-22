// The module "Dokumente" (V-13): the list with the demo documents of Klangwerk, upload a document on its own page, upload a new version on
// the page of the document, download the old version (an attachment, never a page), then switch the module off on /Settings/Modules (the
// pages answer 404 and the menu forgets it) and on again (the document is back). Every page fits the view, 390 px too. The document carries
// the view's name, so the desktop and the phone run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'documents', path: '/documents', width: 1360 },
  { name: 'documents-upload', path: '/documents/Upload', width: 1360 },
  { name: 'documents-phone', path: '/documents', width: 390 },
];

/** Clicks and waits for the page it leads to. */
async function go(page, selector) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator(selector).first().click()]);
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

/** Whether the menu has the entry of the documents (also while the drawer of a phone is closed). */
async function inMenu(page) {
  return (await page.locator('.mat-nav__item[href="/documents"]').count()) > 0;
}

export default async function documents({ page, base, view, check, shot, noOverflow, look }) {
  const name = `Pruefprotokoll ${view.name}`;

  // the list with the demo documents
  const response = await page.goto(base + '/documents', { waitUntil: 'networkidle' });
  check(response?.status() === 200, `/documents answers 200 (${response?.status()})`);
  check((await look(page)) === 'airy', '/documents has data-look="airy"');
  check(await noOverflow(page), `/documents fits ${view.width} px`);
  check((await page.textContent('main #documents'))?.includes('Mietvertrag Au\u00dfenlager') === true, 'the demo documents of Klangwerk are listed');
  check(await inMenu(page), 'the menu has "Dokumente"');

  // upload on its own page: without a title the file name is the title
  check(await page.locator('#documents-upload').count() === 1, 'the head of the list offers "Hochladen"');
  await page.goto(base + (await page.getAttribute('#documents-upload', 'href')), { waitUntil: 'networkidle' });
  check(new URL(page.url()).pathname === '/documents/Upload', `"Hochladen" opens the upload (${page.url()})`);
  check(await noOverflow(page), `the upload fits ${view.width} px`);
  await page.setInputFiles('main #document-upload input[type="file"]', { name: `${name}.txt`, mimeType: 'text/plain', buffer: Buffer.from('Messwerte Version 1\n', 'utf8') });
  await choose(page, 'Kind', 'certificate');
  await page.fill('main #document-upload input[name="Tags"]', 'Pr\u00fcfung, Werkstatt');
  await shot('documents-upload-filled');
  await go(page, 'main #document-upload button[type="submit"]:not([formaction])');
  check(new URL(page.url()).pathname === '/documents/Details', `the upload opens the page of the document (${page.url()})`);
  check((await page.textContent('h1'))?.includes(name) === true, 'the title is the file name without its ending');
  check((await page.textContent('main [data-fact="kind"]'))?.trim() === 'Nachweis', 'the kind is "Nachweis"');
  check(await page.locator('main #document-versions tr[data-version]').count() === 1, 'it has one version');
  check(await noOverflow(page), `the page of the document fits ${view.width} px`);

  // a new version
  await page.setInputFiles('main #document-version input[type="file"]', { name: `${name}.txt`, mimeType: 'text/plain', buffer: Buffer.from('Messwerte Version 2\n', 'utf8') });
  await page.fill('main #document-version input[name="Comment"]', 'Nachgemessen');
  await go(page, 'main #document-version button[type="submit"]:not([formaction])');
  check(await page.locator('main #document-versions tr[data-version]').count() === 2, 'it has two versions');
  check((await page.textContent('main #document-versions tr[data-version="2"]'))?.includes('Nachgemessen') === true, 'the new version carries its comment');
  check(await noOverflow(page), `the page with two versions fits ${view.width} px`);
  await shot('documents-details');

  // the old version downloads as an attachment
  const href = await page.getAttribute('main #document-versions a[data-download="1"]', 'href');
  const old = await page.request.get(base + href);
  check(old.status() === 200, `the old version downloads (${old.status()})`);
  check((old.headers()['content-disposition'] ?? '').startsWith('attachment'), 'as an attachment');
  check(old.headers()['x-content-type-options'] === 'nosniff', 'with nosniff');
  check((await old.text()) === 'Messwerte Version 1\n', 'with the content of version 1');
  const detailsUrl = page.url();

  // the module off: its pages answer 404 and the menu forgets it; on again: everything is back
  await page.goto(base + '/Settings/Modules', { waitUntil: 'networkidle' });
  await go(page, 'main form[data-module="documents"] .mat-switch');
  check(!(await page.locator('main form[data-module="documents"] input[type="checkbox"]').isChecked()), 'the switch of the documents is off');
  check(!(await inMenu(page)), 'with the module off "Dokumente" is gone from the menu');
  const off = await page.request.get(detailsUrl);
  check(off.status() === 404, `the page of the document answers 404 while the module is off (${off.status()})`);
  await go(page, 'main form[data-module="documents"] .mat-switch');
  check(await inMenu(page), 'switched on again, "Dokumente" is back');
  await page.goto(detailsUrl, { waitUntil: 'networkidle' });
  check(await page.locator('main #document-versions tr[data-version]').count() === 2, 'the document is back with both versions');

  // the list finds it by its tag
  await page.goto(`${base}/documents?q=${encodeURIComponent('Werkstatt')}`, { waitUntil: 'networkidle' });
  check((await page.textContent('main #documents'))?.includes(name) === true, 'the search finds the document by its tag');
  check(await noOverflow(page), `the list with a search fits ${view.width} px`);
}
