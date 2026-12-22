// Custom fields and value lists (K-10): make an own list, give it three values, reorder them by the handle with the keyboard and save the
// order, then add a choice field that draws from the list for the notes of the sample module. Every page fits the view (390 px too).
// The list is named after the view, so the desktop and the phone run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'fields-lookups', path: '/Settings/Lookups', width: 1360 },
  { name: 'fields-targets', path: '/Settings/Fields', width: 1360 },
  { name: 'fields-lookups-phone', path: '/Settings/Lookups', width: 390 },
];

const pages = ['/Settings/Lookups', '/Settings/Lookups/List', '/Settings/Fields', '/Settings/Fields?type=sample.note', '/Settings/Fields/Edit?type=sample.note'];

export default async function fields({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of pages) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // an own list
  const name = `Zustand ${view.name}`;
  const key = `custom.zustand-${view.name}`;
  await page.goto(base + '/Settings/Lookups', { waitUntil: 'networkidle' });
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('a[href="/Settings/Lookups/List"] >> visible=true')]);
  await page.fill('input[name="Label"]', name);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('form button[type="submit"]')]);
  const listUrl = new URL(page.url());
  check(listUrl.pathname === '/Settings/Lookups/List' && listUrl.searchParams.get('list') === key, `the new list has its page (${page.url()})`);

  // three values, each on its own page
  for (const label of ['Neu', 'Gebraucht', 'Defekt']) {
    await page.goto(`${base}/Settings/Lookups/Edit?list=${encodeURIComponent(key)}`, { waitUntil: 'networkidle' });
    check(await noOverflow(page), `the page of a value fits ${view.width} px`);
    await page.fill('input[name="Label"]', label);
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('form button[type="submit"]')]);
  }

  check(JSON.stringify(await titles(page)) === JSON.stringify(['Neu', 'Gebraucht', 'Defekt']), `the values stand in the order they came (${await titles(page)})`);
  check(await noOverflow(page), `the list fits ${view.width} px`);

  // "Defekt" to the top: its handle, Space, two up, Space; then save the order
  const handle = page.locator('li.mat-item[data-item-key="defekt"] .mat-item__handle');
  await handle.focus();
  await page.keyboard.press('Space');
  await page.keyboard.press('ArrowUp');
  await page.keyboard.press('ArrowUp');
  await page.keyboard.press('Space');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('form:has(ul[data-reorder]) button[type="submit"]')]);
  check(JSON.stringify(await titles(page)) === JSON.stringify(['Defekt', 'Neu', 'Gebraucht']), `the saved order has Defekt first (${await titles(page)})`);
  await shot('fields-values');

  // a choice field of the notes that draws from the list
  await page.goto(base + '/Settings/Fields/Edit?type=sample.note', { waitUntil: 'networkidle' });
  const label = `Zustand der Notiz ${view.name}`;
  await page.fill('input[name="Label"]', label);
  await choose(page, 'FieldType', 'Select');
  check(await page.locator('[data-show-value="Select,MultiSelect"]').isVisible(), 'the choice of the list shows for a choice field');
  check(!(await page.locator('[data-show-value="Reference"]').isVisible()), 'the choice of a kind of record hides for a choice field');
  await choose(page, 'LookupKey', key);
  check(await noOverflow(page), `the page of a field fits ${view.width} px`);
  await shot('fields-edit');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('form button[type="submit"]')]);
  check(new URL(page.url()).pathname === '/Settings/Fields' && new URL(page.url()).searchParams.get('type') === 'sample.note', `saving the field comes back to the fields of notes (${page.url()})`);
  const row = page.locator('tr', { hasText: label });
  check(await row.count() === 1, `the field ${label} is in the list`);
  check((await row.textContent())?.includes('Auswahl'), 'the field is a choice');
  check(await noOverflow(page), `the fields of notes fit ${view.width} px`);
}

/** The titles of the values of a list, as they stand. */
async function titles(page) {
  return page.locator('ul[data-reorder] .mat-item__title').allTextContents();
}

/** Chooses a value of a select of the toolkit by its name (MatUi.picker.set, the script's own way). */
async function choose(page, name, value) {
  await page.evaluate(([n, v]) => {
    const input = document.querySelector(`[name="${n}"]`);
    const wrapper = input?.closest('[data-picker]');
    if (wrapper && window.MatUi?.picker?.set) {
      window.MatUi.picker.set(wrapper, v);
    } else if (input) {
      input.value = v;
      input.dispatchEvent(new Event('change', { bubbles: true }));
    }
  }, [name, value]);
}
