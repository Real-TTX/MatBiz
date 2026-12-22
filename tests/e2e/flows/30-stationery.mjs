// The stationery of the company (V-07): the tab "Briefpapier" of the company's pages. Another design and accent are saved, and the sample
// invoice drawn with the saved stationery changes with them; the page is usable at 390 px. Signed in as the test account (an administrator,
// flows/10-account.mjs). The flow runs once per view, so it always switches to the design the company does not have yet.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'stationery', path: '/Company/Stationery', width: 1360 },
  { name: 'stationery-phone', path: '/Company/Stationery', width: 390 },
];

const path = '/Company/Stationery';

/** Chooses `value` in the MatUi select of the field `name`. */
async function choose(page, name, value) {
  const field = page.locator('.mat-field', { has: page.locator(`input[name="${name}"]`) });
  await field.locator('.mat-picker__trigger').click();
  await page.locator(`.mat-picker__option[data-value="${value}"]:visible`).first().click();
}

/** Sets the accent in the colour picker of MatUi. */
async function colourOf(page, value) {
  await page.evaluate(v => window.MatUi.picker.set(document.querySelector('input[name="AccentColor"]').closest('[data-picker]'), v), value);
}

/** The bytes of the sample the page shows now. */
async function sample(page, base) {
  const src = await page.locator('#stationery-sample').getAttribute('src');
  const response = await page.request.get(new URL(src, base).toString());
  return { ok: response.ok(), type: response.headers()['content-type'] ?? '', body: await response.body(), src };
}

export default async function stationery({ page, base, view, check, shot, noOverflow, look }) {
  const response = await page.goto(base + path, { waitUntil: 'networkidle' });
  check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
  check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  check(await page.locator('a[href="/Company/Stationery"]').count() >= 1, 'the company pages have the tab "Briefpapier"');
  check(await noOverflow(page), `${path} fits ${view.width} px`);

  const before = await sample(page, base);
  check(before.ok && before.type.startsWith('image/png'), `the sample is a PNG (${before.type})`);

  // switch to the other design and accent than the company has now
  const design = await page.locator('input[name="Design"]').inputValue();
  const next = design === 'accent' ? 'lines' : 'accent';
  const colour = next === 'accent' ? '#8b5e3c' : '#17b0a7';
  await choose(page, 'Design', next);
  await choose(page, 'Layout', next === 'accent' ? 'centered' : 'classic');
  await colourOf(page, colour);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator('form.mat-form button[type="submit"]').first().click()]);

  check(new URL(page.url()).pathname === path, `saving comes back to ${path} (${page.url()})`);
  check(await page.locator('input[name="Design"]').inputValue() === next, `the design is now ${next}`);
  check(await page.locator('input[name="AccentColor"]').inputValue() === colour, `the accent is now ${colour}`);
  check(await page.getByText(/Das Briefpapier ist gespeichert|The stationery is saved/).count() >= 1, 'the page says it is saved');

  const after = await sample(page, base);
  check(after.ok && after.src !== before.src, 'the sample is fetched anew after saving');
  check(!before.body.equals(after.body), 'the sample changed with the stationery');
  check(await noOverflow(page), `${path} still fits ${view.width} px`);
  await shot('stationery');

  // the placeholders of the footer are folded under its hint
  const placeholders = page.locator('details', { hasText: '{Iban}' });
  check(!(await placeholders.getByText('{Iban}').isVisible()), 'the placeholders of the footer are folded');
  await placeholders.locator('summary').click();
  check(await placeholders.getByText('{Iban}').isVisible(), 'a click shows the placeholders of the footer');
  check(await noOverflow(page), `${path} fits ${view.width} px with the placeholders shown`);
  await placeholders.scrollIntoViewIfNeeded();
  await shot('stationery-footer');

  // the picker offers colours only; what a page posts by itself is refused at its field
  await page.evaluate(() => { document.querySelector('input[name="AccentColor"]').value = 'blau'; });
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator('form.mat-form button[type="submit"]').first().click()]);
  check(await page.locator('.mat-field.is-invalid', { has: page.locator('input[name="AccentColor"]') }).count() === 1, 'a wrong colour is shown at its field');
}
