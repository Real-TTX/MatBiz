// The page "Module" (K-06): the industries as cards, the preview of the development industry "Musterbranche" (Editions/Development/muster.json),
// applying it (the menu says "Merkzettel" for the notes, "Werkstatt" for Operations and leads with it), switching the sample module off and on
// again, the preview of the menu; at the end "Eigene Auswahl" takes the terms back, so the later flows see Klangwerk as before. On a phone the
// cards and tiles stand one under the other. Signed in as the test account (an administrator, flows/10-account.mjs).

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'modules', path: '/Settings/Modules', width: 1360 },
  { name: 'modules-edition', path: '/Settings/Modules/Edition?id=muster', width: 1360 },
  { name: 'modules-phone', path: '/Settings/Modules', width: 390 },
];

/** Clicks and waits for the page it leads to. */
async function go(page, selector) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator(selector).first().click()]);
}

/** The text of the notes' entry of the menu (also while the drawer of a phone is closed). */
async function notesEntry(page) {
  const entry = page.locator('.mat-nav__item[href="/sample"]');
  return (await entry.count()) === 0 ? null : (await entry.first().textContent())?.trim();
}

export default async function modules({ page, base, view, check, shot, noOverflow, look }) {
  const response = await page.goto(base + '/Settings/Modules', { waitUntil: 'networkidle' });
  check(response?.status() === 200, `/Settings/Modules answers 200 (${response?.status()})`);
  check((await look(page)) === 'airy', '/Settings/Modules has data-look="airy"');
  check(await noOverflow(page), `/Settings/Modules fits ${view.width} px`);
  const main = page.locator('main');
  check(await main.locator('a[data-edition="muster"]').count() === 1, 'the development industry is a card');
  check(await main.locator('a[data-edition=""]').count() === 1, '"Eigene Auswahl" is the last card');
  check(await main.locator('#core-modules [data-module-row="sample"]').count() === 1, 'the sample module is a core module with a switch');

  // on a phone the cards stand one under the other
  if (view.width < 600) {
    const first = await main.locator('#editions .mat-tile').nth(0).boundingBox();
    const second = await main.locator('#editions .mat-tile').nth(1).boundingBox();
    check(!!first && !!second && second.y > first.y && Math.abs(second.x - first.x) < 2, 'the cards of the industries stand one under the other at 390 px');
  }

  // the preview of the menu: a dialog that only shows
  await page.click('#menu-preview-open');
  await page.waitForSelector('#menu-preview[open]', { state: 'visible' });
  check((await page.textContent('#menu-preview'))?.includes('Notizen') === true, 'the preview of the menu shows the notes');
  await page.click('#menu-preview .mat-dialog__foot [data-dialog-close]');
  await page.waitForSelector('#menu-preview', { state: 'hidden' });

  // the preview of the industry: what applying would do, a module that is not there yet, a section without a step
  await go(page, 'main a[data-edition="muster"]');
  check(new URL(page.url()).pathname === '/Settings/Modules/Edition', `a card leads to its preview (${page.url()})`);
  check(await main.locator('[data-change="sample.Menu.Notes"]').count() === 1, 'the preview lists the term of the notes');
  const bare = await main.locator('[data-change]').evaluateAll(rows => rows.filter(r => r.querySelector('.mat-item__title')?.textContent.trim() === r.dataset.change).map(r => r.dataset.change));
  check(bare.length === 0, `nothing in the preview is named by its internal id (${bare})`);
  const layout = (await main.locator('[data-change="sample.layout"] .mat-item__text').textContent())?.trim();
  check(layout === 'Tabelle', `a setting says its value in words, as the page of the settings does (${layout})`);
  check(await noOverflow(page), `the preview fits ${view.width} px`);
  await shot('modules-edition');

  // apply: back on the page, the menu speaks the industry's words
  await go(page, '#edition-apply-button');
  check(new URL(page.url()).pathname === '/Settings/Modules', `applying leads back to the page (${page.url()})`);
  check(await notesEntry(page) === 'Merkzettel', `the menu says "Merkzettel" (${await notesEntry(page)})`);
  check((await page.textContent('.mat-nav__scroll'))?.includes('Werkstatt') === true, 'the area Operations is called "Werkstatt"');
  if (await page.locator('.mat-switcher').count() > 0) { // only a person with several companies has the block that says it
    check((await page.content()).includes('Branche: Musterbranche'), 'the company says its industry');
  }
  check(await main.locator('a[data-edition="muster"][aria-current="true"]').count() === 1, 'the card of the industry is active');
  await shot('modules');

  // switch the sample module off and on again
  await go(page, 'main form[data-module="sample"] .mat-switch');
  check(await notesEntry(page) === null, 'with the module off the notes are gone from the menu');
  check(!(await main.locator('form[data-module="sample"] input[type="checkbox"]').isChecked()), 'the switch is off');
  await go(page, 'main form[data-module="sample"] .mat-switch');
  check(await notesEntry(page) === 'Merkzettel', 'switched on again, the notes are back');
  check(await noOverflow(page), `the page fits ${view.width} px after switching`);

  // own choice takes the terms back
  await page.goto(base + '/Settings/Modules/Edition', { waitUntil: 'networkidle' });
  await go(page, '#edition-apply-button');
  check(await notesEntry(page) === 'Notizen', `own choice gives the notes their name back (${await notesEntry(page)})`);
}
