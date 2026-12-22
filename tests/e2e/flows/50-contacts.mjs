// Contacts (V-01): the lists "Kunden" and "Lieferanten", a new company through its form, a new person as its contact person, a second shipping
// address that becomes the default, a note in the history, and the list of suppliers saved as a view (deleted again at the end). Every page
// fits the view (390 px too). The names carry the view's name, so the desktop and the phone run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'contacts-customers', path: '/contacts?role=customer', width: 1360 },
  { name: 'contacts-customers-phone', path: '/contacts?role=customer', width: 390 },
];

export default async function contacts({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of ['/contacts', '/contacts?role=customer', '/contacts?role=supplier', '/contacts/Edit', '/contacts/Edit?kind=person']) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // a new company (a customer: the form comes from the list of customers)
  const name = `Klangraum ${view.name}`;
  await page.goto(base + '/contacts/Edit', { waitUntil: 'networkidle' });
  await page.fill('main input[name="Name"]', name);
  await page.fill('main input[name="Street"]', 'Elbchaussee 211');
  await page.fill('main input[name="PostalCode"]', '22605');
  await page.fill('main input[name="City"]', 'Hamburg');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main form button[type="submit"]:not([formaction])')]);
  const details = new URL(page.url());
  check(details.pathname === '/contacts/Details' && details.searchParams.has('id'), `saving opens the page of the contact (${page.url()})`);
  const id = details.searchParams.get('id');
  check((await page.textContent('main'))?.includes('Elbchaussee 211'), 'the overview shows the address');
  check(await noOverflow(page), `the page of the contact fits ${view.width} px`);
  check(await page.locator('.mat-crumbs a[href="/contacts?role=customer"]').count() === 1, 'the way back leads to the list of customers');
  await shot('contacts-details');

  // a contact person: a new person from first and last name, the main contact
  await page.goto(`${base}/contacts/Details?id=${id}&tab=persons`, { waitUntil: 'networkidle' });
  check(await noOverflow(page), `the tab "Ansprechpartner" fits ${view.width} px`);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main a[data-action="link"]')]);
  check(await noOverflow(page), `the form of a contact person fits ${view.width} px`);
  await page.fill('main input[name="FirstName"]', 'Jule');
  await page.fill('main input[name="LastName"]', `Martens ${view.name}`);
  await page.fill('main input[name="Position"]', 'Inhaberin');
  await page.click('main label.mat-switch:has(input[name="IsPrimary"])');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main form button[type="submit"]:not([formaction])')]);
  check((await page.textContent('main #persons'))?.includes(`Jule Martens ${view.name}`), 'the tab lists the new contact person');
  await shot('contacts-persons');

  // two shipping addresses, the second one the default
  for (const [label, isDefault] of [['Hof', false], ['Lager', true]]) {
    await page.goto(`${base}/contacts/Address?contact=${id}`, { waitUntil: 'networkidle' });
    check(await noOverflow(page), `the form of an address fits ${view.width} px`);
    await choose(page, 'Kind', 'Shipping');
    await page.fill('main input[name="Name"]', label);
    await page.fill('main input[name="City"]', 'Hamburg');
    if (isDefault) {
      await page.click('main label.mat-switch:has(input[name="IsDefault"])');
    }
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main form button[type="submit"]:not([formaction])')]);
  }
  const defaults = await page.locator('main #addresses .mat-card:has([data-default])').allTextContents();
  check(defaults.length === 1 && defaults[0].includes('Lager'), `"Lager" is the default shipping address (${defaults.map(d => d.trim().slice(0, 40))})`);
  check(await noOverflow(page), `the tab "Anschriften" fits ${view.width} px`);

  // a note in the history
  await page.goto(`${base}/contacts/Note?contact=${id}`, { waitUntil: 'networkidle' });
  check(await noOverflow(page), `the form of a note fits ${view.width} px`);
  await choose(page, 'Kind', 'Call');
  await page.fill('main textarea[name="Text"]', `Angebot bis Freitag (${view.name})`);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main form button[type="submit"]:not([formaction])')]);
  check((await page.textContent('main #history'))?.includes(`Angebot bis Freitag (${view.name})`), 'the history shows the note');
  check(await noOverflow(page), `the tab "Verlauf" fits ${view.width} px`);
  await shot('contacts-history');

  // the list of suppliers as a saved view
  await page.goto(base + '/contacts?role=supplier', { waitUntil: 'networkidle' });
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main .mat-list a[data-view-save]')]);
  check(new URL(page.url()).pathname === '/Views/Edit', `"Ansicht speichern" opens the page of a view (${page.url()})`);
  const viewName = `Lieferanten ${view.name}`;
  await page.fill('main input[name="Name"]', viewName);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main form button[type="submit"]:not([formaction])')]);
  const saved = new URL(page.url());
  check(saved.pathname === '/contacts' && saved.searchParams.has('view'), `saving opens the list with the view (${page.url()})`);
  check((await page.textContent('main .mat-list nav.mat-tabs a.is-active'))?.includes(viewName), 'the new view is the current tab');
  check(await noOverflow(page), `the list with the view fits ${view.width} px`);

  // clean up the view, so a second run starts as the first
  const viewId = saved.searchParams.get('view');
  await page.goto(`${base}/Views/Edit?id=${viewId}`, { waitUntil: 'networkidle' });
  const token = await page.inputValue('main form input[name="__RequestVerificationToken"]');
  const deleted = await page.request.post(`${base}/Views/Edit?id=${viewId}&handler=Delete`, { form: { Id: viewId, __RequestVerificationToken: token }, maxRedirects: 0 });
  check(deleted.status() === 302, `the view is deleted (${deleted.status()})`);
}

/** Chooses <value> in the select <name> (the toolkit's picker or the plain select). */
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
