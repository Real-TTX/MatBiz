// Roles and rights (K-04): as the administrator take the right "Notizen lesen" of the sample module from the role "Mitarbeit" in the matrix;
// Lena Brandt (RoleDemo, role "Mitarbeit") gets 403 on the sample's page, and after "Auf Standard zurücksetzen" she sees it again. At 390 px the
// matrix is used the same way: every right is a card with one labelled check per role. The pages of people, roles, rights and keys fit the view.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'rights-matrix', path: '/Company/Rights', width: 1360 },
  { name: 'rights-people', path: '/Company/People', width: 1360 },
  { name: 'rights-matrix-phone', path: '/Company/Rights', width: 390 },
];

/** Lena Brandt of the demo (RoleDemo): a member of Klangwerk with the role "Mitarbeit". */
const lena = { email: 'lena.brandt@klangwerk.example', password: process.env.MATBIZ_E2E_PASSWORD || 'Start12345' };

const pages = ['/Company/People', '/Company/People/Edit', '/Company/Roles', '/Company/Roles/Edit', '/Company/Rights', '/Company/ApiKeys', '/Company/ApiKeys/Create'];

/** The status Lena gets for the sample's page, from a browser of her own (signed in once per view). */
async function lenaSees(page, base) {
  return (await page.request.get(base + '/sample', { maxRedirects: 0 })).status();
}

export default async function rights({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of pages) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // Lena signs in in a browser of her own
  const browser = page.context().browser();
  const her = await browser.newContext({ viewport: { width: view.width, height: view.height }, locale: 'de-DE' });
  const lenaPage = await her.newPage();
  try {
    await lenaPage.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
    await lenaPage.fill('#login-form input[name="Email"]', lena.email);
    await lenaPage.fill('#login-form input[name="Password"]', lena.password);
    await Promise.all([lenaPage.waitForNavigation({ waitUntil: 'networkidle' }), lenaPage.click('#login-form button[type="submit"]')]);
    check(!new URL(lenaPage.url()).pathname.startsWith('/Account/Login'), `Lena Brandt signs in (${lenaPage.url()})`);
    check(await lenaSees(lenaPage, base) === 200, 'Lena sees the notes of the sample');

    // the matrix: the cell of "Mitarbeit" and "Notizen lesen"
    const form = '#rights-form';
    const cell = `${form} td[data-label="Mitarbeit"] input[name="Grant"][value$="|sample.notes.read"]`;
    await page.goto(base + '/Company/Rights', { waitUntil: 'networkidle' });
    check(await page.isVisible(cell), `the cell of "Mitarbeit" shows at ${view.width} px`);

    check(await page.isChecked(cell), '"Mitarbeit" may read notes by default');
    await page.locator(cell).scrollIntoViewIfNeeded();
    await page.uncheck(cell);
    await Promise.all([
      page.waitForNavigation({ waitUntil: 'networkidle' }),
      page.click(`${form} > .mat-btn-row button[type="submit"]:not([formaction])`),
    ]);
    check(!(await page.isChecked(cell)), 'the matrix keeps the change');
    check(await page.locator(`${form} .mat-pill--warn`).count() > 0, 'the change is marked');
    check(await noOverflow(page), `the matrix fits ${view.width} px`);
    await shot('rights-matrix-changed');
    check(await lenaSees(lenaPage, base) === 403, 'Lena gets 403 on the notes now');

    // back to the default
    const reset = `${form} button[formaction*="handler=Reset"]:has-text("Mitarbeit")`;
    await page.click(reset);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('dialog[open] button[value="ok"]')]);
    check(await page.isChecked(cell), '"Mitarbeit" may read notes again');
    check(await lenaSees(lenaPage, base) === 200, 'Lena sees the notes again');
  } finally {
    await her.close();
  }

  // the people of Klangwerk: Lena with "Mitarbeit"
  await page.goto(base + '/Company/People', { waitUntil: 'networkidle' });
  check((await page.textContent('#people'))?.includes('Lena Brandt') === true, 'Lena Brandt is a person of Klangwerk');
  await shot('rights-people');
}
