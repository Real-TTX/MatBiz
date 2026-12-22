// The mail service (K-20): enter the own server on the page "E-Mail" (the sentence above says which way mails go), send a test mail (the
// server of the flow does not exist, so it fails in words and shows in the log), change the test mail's template and see it in the preview,
// and open the entry in the mail log. No mail leaves the machine: the server is "smtp.invalid". Signed in as the test account (an
// administrator, flows/10-account.mjs); sending, retries, limits and MatSMTP are checked by the server tests (MatBiz.Tests.Mail).

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'mail', path: '/Settings/Mail', width: 1360 },
  { name: 'mail-template', path: '/Settings/Mail/Templates/Edit?key=kernel.test&language=de', width: 1360 },
  { name: 'mail-log', path: '/Settings/Mail/Log', width: 1360 },
  { name: 'mail-phone', path: '/Settings/Mail', width: 390 },
];

/** Clicks a submit button and waits for the page it leads to. */
async function submit(page, button) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle', timeout: 60000 }), button.click()]);
}

export default async function mail({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of ['/Settings/Mail', '/Settings/Mail/Templates', '/Settings/Mail/Templates/Edit?key=kernel.test&language=de', '/Settings/Mail/Log']) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // the server of the installation
  const from = `rechnung-${view.width}@klangwerk.test`;
  await page.goto(base + '/Settings/Mail', { waitUntil: 'networkidle' });
  await page.fill('#mail-server input[name="Host"]', 'smtp.invalid');
  await page.fill('#mail-server input[name="Port"]', '2525');
  await page.fill('#mail-server input[name="FromAddress"]', from);
  await submit(page, page.locator('#mail-server button[type="submit"]'));
  check(await page.locator('#mail-server input[name="Host"]').inputValue() === 'smtp.invalid', 'the server is saved');
  check((await page.locator('#mail-way').textContent())?.includes(from), `the sentence names the way and the sender (${(await page.locator('#mail-way').textContent())?.trim()})`);
  check(await noOverflow(page), `the page with the server fits ${view.width} px`);

  // a test mail: the server is not there, the reason shows in words
  await page.fill('#mail-test input[name="TestTo"]', 'pruefer@klangwerk.test');
  await submit(page, page.locator('#mail-test-send'));
  const error = (await page.locator('#mail-test-error').textContent())?.trim() ?? '';
  check(error.length > 20 && !error.includes('Exception'), `the failed test mail says why (${error})`);
  check(await noOverflow(page), `the reason fits ${view.width} px`);
  await shot('mail');

  // the template of the test mail: change it, see the preview, save
  await page.goto(base + '/Settings/Mail/Templates', { waitUntil: 'networkidle' });
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator('#mail-templates a[href*="key=kernel.test"]').first().click()]);
  await page.fill('#mail-template input[name="Subject"]', `E2E ${view.width} {Company}`);
  await submit(page, page.locator('#mail-template-preview-button'));
  const preview = (await page.locator('#mail-preview-subject').textContent())?.trim() ?? '';
  check(preview === `E2E ${view.width} Klangwerk HiFi GmbH`, `the preview shows the sample values (${preview})`);
  await submit(page, page.locator('#mail-template button.mat-btn--primary'));
  check(await page.locator('#mail-template input[name="Subject"]').inputValue() === `E2E ${view.width} {Company}` && new URL(page.url()).searchParams.get('handler') === null && await page.locator('#mail-template-preview-button').count() === 1, 'the template is saved');
  check(await noOverflow(page), `the template fits ${view.width} px`);
  await page.goto(base + '/Settings/Mail/Templates', { waitUntil: 'networkidle' });
  check(await page.locator('#mail-templates .mat-pill--accent').count() >= 1, 'the list marks the template as changed');

  // the log: the test mail, opened with its reason
  await page.goto(base + '/Settings/Mail/Log', { waitUntil: 'networkidle' });
  const row = page.locator('#mail-log tr', { hasText: 'pruefer@klangwerk.test' }).first();
  check(await row.count() === 1, 'the log lists the test mail');
  check(await noOverflow(page), `the log fits ${view.width} px`);
  await shot('mail-log');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), row.locator('a').first().click()]);
  check(await page.locator('#mail-entry').isVisible(), 'the entry opens');
  const reason = (await page.locator('#mail-entry-error').textContent())?.trim() ?? '';
  check(reason.length > 0 && error.includes(reason), `the entry shows the same reason (${reason})`);
  check(await page.locator('#mail-retry').isVisible(), 'a failed mail can be sent again');
  check(await noOverflow(page), `the entry fits ${view.width} px`);
}
