// The search over every module (K-13): type in the field of the header bar, choose a suggestion (the note of the demo, "Beispielfirma
// Klangwerk"), then send the text and see the page /Search with a group per kind. On a phone the field is an icon button in the header bar
// that opens a panel over the whole screen. A search, no command palette: no key with Ctrl or Cmd.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'search-results', path: '/Search?q=Klangwerk', width: 1360 },
  { name: 'search-results-phone', path: '/Search?q=Klangwerk', width: 390 },
];

/** The title of the demo note (SampleDemo, German). */
const note = 'Beispielfirma Klangwerk';

/** Focuses the field of the header bar: on a phone through its icon button. */
async function openSearch(page, view) {
  if (view.width < 640) {
    await page.click('.mat-topbar__search .mat-search__open');
    await page.waitForSelector('.mat-topbar__search .mat-search.is-full #shell-search', { state: 'visible' });
  } else {
    await page.click('#shell-search');
  }
}

export default async function search({ page, base, view, check, shot, noOverflow }) {
  await page.goto(base + '/', { waitUntil: 'networkidle' });
  check(await page.locator('.mat-topbar__search form[role="search"][action="/Search"]').count() === 1, 'the header bar has the search');
  check(await page.getAttribute('.mat-topbar__search .mat-search', 'data-key') === null, 'the search has no key of its own (no command palette)');
  if (view.width < 640) {
    check(await page.isVisible('.mat-topbar__search .mat-search__open'), `at ${view.width} px the search is an icon button`);
  }

  // type, the suggestions come from /Search?handler=Suggest, choose the note
  await openSearch(page, view);
  await page.fill('#shell-search', 'Klangwerk');
  const option = page.locator('.mat-search__option', { hasText: note }).first();
  await option.waitFor({ state: 'visible' });
  check(await noOverflow(page), `the suggestions fit ${view.width} px`);
  await shot('search-suggest');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), option.click()]);
  check(new URL(page.url()).pathname === '/sample/Edit', `the suggestion opens the note (${page.url()})`);
  check((await page.inputValue('main input[name="Title"]')) === note, 'the note is the one that was chosen');

  // send the text: the page /Search with a group of notes
  await openSearch(page, view);
  await page.fill('#shell-search', 'Klangwerk');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.press('#shell-search', 'Enter')]);
  const url = new URL(page.url());
  check(url.pathname === '/Search' && url.searchParams.get('q') === 'Klangwerk', `Enter opens the results (${page.url()})`);
  check(await page.isVisible('main [data-search-group="sample.note"]'), 'the results have a group of notes');
  check((await page.textContent('main [data-search-group="sample.note"]'))?.includes(note) === true, 'the note is among them');
  check(await noOverflow(page), `the results fit ${view.width} px`);
  await shot('search-results');

  // too short a text and no hits have their empty state
  await page.goto(base + '/Search?q=K', { waitUntil: 'networkidle' });
  check(await page.isVisible('main .mat-empty'), 'one character: the start of the search');
  await page.goto(base + '/Search?q=Zzyzx', { waitUntil: 'networkidle' });
  check((await page.textContent('main .mat-empty'))?.includes('Zzyzx') === true, 'no hits: says what was searched');
}
