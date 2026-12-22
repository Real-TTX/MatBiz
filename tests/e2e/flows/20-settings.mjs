// The settings (K-09): the page "Einstellungen" lists the pages of the administration, the form of the sample module on the level of the
// company shows a dependent field when its switch is on, and a secret is set and removed again. Signed in as the test account (an
// administrator, flows/10-account.mjs); the entries by right are checked by the server tests (SettingsPageTests).

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'settings', path: '/Settings', width: 1360 },
  { name: 'settings-general', path: '/Settings/General', width: 1360 },
  { name: 'settings-module', path: '/Settings/Module?id=sample', width: 1360 },
  { name: 'settings-phone', path: '/Settings', width: 390 },
];

const form = '/Settings/Module?id=sample&level=company';

/** Chooses `value` in the MatUi select of the field `name`. */
async function choose(page, name, value) {
  const field = page.locator('.mat-field', { has: page.locator(`input[name="${name}"]`) });
  await field.locator('.mat-picker__trigger').click();
  await page.locator(`.mat-picker__option[data-value="${value}"]:visible`).first().click();
}

/** Saves the form and waits for the page it leads back to. */
async function save(page) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator('form.mat-form button[type="submit"]').first().click()]);
}

export default async function settings({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of ['/Settings', '/Settings/General', '/Settings/Module?id=sample', '/Settings/Module?id=sample&level=global']) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // the directory: the company's pages, the module, the installation's pages
  await page.goto(base + '/Settings', { waitUntil: 'networkidle' });
  for (const href of ['/Company', '/Settings/General', '/Settings/Module?id=sample', '/Settings/Audit', '/Settings/Companies', '/Settings/Connections']) {
    check(await page.locator(`a.mat-item__main[href="${href}"]`).count() === 1, `/Settings links to ${href}`);
  }
  await shot('settings');

  // the time zone belongs to the company, as a list of cities; "General" has none
  await page.goto(base + '/Company', { waitUntil: 'networkidle' });
  const zone = page.locator('.mat-field', { has: page.locator('input[name="TimeZone"]') });
  check((await zone.locator('.mat-picker__value').textContent())?.trim() === 'Berlin', 'the time zone of the company says "Berlin"');
  await page.goto(base + '/Settings/General?level=global', { waitUntil: 'networkidle' });
  check(await page.locator('input[name="s_timeZone"]').count() === 0, 'the installation has no time zone');
  await shot('settings-general');

  // the level of the company: the address appears only while forwarding is on
  await page.goto(base + form, { waitUntil: 'networkidle' });
  const to = page.locator('input[name="s_sample.forwardTo"]');
  await choose(page, 's_sample.forward', 'false');
  check(!(await to.isVisible()), 'the address is hidden while forwarding is off');
  await choose(page, 's_sample.forward', 'true');
  check(await to.isVisible(), 'the address appears when forwarding is switched on');
  await to.fill('notizen@klangwerk.test');
  await page.fill('input[name="s_sample.apiKey"]', 'e2e-geheim');
  await save(page);
  check(new URL(page.url()).searchParams.get('level') === 'company', `saving comes back to the level of the company (${page.url()})`);
  check(await to.inputValue() === 'notizen@klangwerk.test', 'the address is kept');
  check(await page.locator('input[name="s_sample.apiKey"]').inputValue() === '', 'the secret is never shown');
  check(await page.getByText('Gesetzt. Leer lassen, um den Wert zu behalten.').count() === 1, 'the secret says it is set');
  check(await noOverflow(page), `the form fits ${view.width} px`);
  await shot('settings-module');

  // remove the secret, then take forwarding back to the value of all companies
  await page.locator('.mat-switch', { has: page.locator('input[name="c_sample.apiKey"]') }).click();
  await save(page);
  check(await page.locator('input[name="c_sample.apiKey"]').count() === 0, 'the secret is removed');
  check(await page.getByText('Nicht gesetzt.').count() >= 1, 'the secret says it is not set');
  await choose(page, 's_sample.forward', '');
  await save(page);
  check(!(await to.isVisible()), 'with the value of all companies (off) the address is hidden again');
}
