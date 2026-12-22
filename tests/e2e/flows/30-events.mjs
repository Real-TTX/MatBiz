// Events and webhooks (K-07): the page "Ereignisse" shows the catalogue, a new webhook shows its secret once, the page of the webhook later
// does not, and "Test senden" leads to a delivery in the list below the form (the app's own sender delivers it within seconds). Signed in as
// the test account (an administrator, flows/10-account.mjs); rights, retries and signatures are checked by the server tests (MatBiz.Tests.Events).

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'events', path: '/Settings/Events', width: 1360 },
  { name: 'webhooks', path: '/Settings/Webhooks', width: 1360 },
  { name: 'events-phone', path: '/Settings/Events', width: 390 },
];

/** Clicks a submit button and waits for the page it leads to. */
async function submit(page, button) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), button.click()]);
}

export default async function events({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of ['/Settings/Events', '/Settings/Webhooks', '/Settings/Webhooks/Edit']) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // the catalogue: the kernel's events with their fields and a sample
  await page.goto(base + '/Settings/Events', { waitUntil: 'networkidle' });
  const test = page.locator('#event-catalogue details', { hasText: 'kernel.webhook.test' });
  check(await test.count() === 1, 'the catalogue lists kernel.webhook.test');
  await test.locator('summary').click();
  check(await test.locator('pre.mat-code').isVisible(), 'an event opens with its sample');
  check(await noOverflow(page), `the open catalogue fits ${view.width} px`);
  await shot('events');

  // a new webhook: the secret once
  await page.goto(base + '/Settings/Webhooks/Edit', { waitUntil: 'networkidle' });
  await page.fill('input[name="Name"]', `E2E ${view.width}`);
  await page.fill('input[name="Address"]', base + '/api/health');
  await submit(page, page.locator('form.mat-form button[type="submit"]').first());
  const secret = (await page.locator('#webhook-secret').textContent())?.trim() ?? '';
  check(secret.startsWith('whsec_'), `the secret shows once after creating (${secret.slice(0, 8)}...)`);
  check(await noOverflow(page), `the page with the secret fits ${view.width} px`);
  const id = await page.locator('main input[name="Id"]').inputValue();
  check(/^[0-9a-f-]{36}$/.test(id), `the new webhook has an id (${id})`);

  await page.goto(`${base}/Settings/Webhooks/Edit?id=${id}`, { waitUntil: 'networkidle' });
  check(await page.locator('#webhook-secret').count() === 0 && !(await page.content()).includes(secret), 'the secret is not shown again');

  // "Test senden": the delivery appears below the form
  await submit(page, page.locator('button[formaction*="handler=Test"]'));
  let delivered = false;
  for (let i = 0; i < 20 && !delivered; i++) {
    await page.waitForTimeout(1000);
    await page.goto(`${base}/Settings/Webhooks/Edit?id=${id}`, { waitUntil: 'networkidle' });
    // tried at least once: the row has the receiver's answer (the address answers a POST however it likes)
    delivered = await page.locator('#deliveries tr', { hasText: 'kernel.webhook.test' }).filter({ hasText: 'HTTP ' }).count() > 0;
  }
  check(delivered, 'the test shows a delivery with an answer');
  check(await noOverflow(page), `the deliveries fit ${view.width} px`);

  await page.goto(base + '/Settings/Webhooks', { waitUntil: 'networkidle' });
  check(await page.locator('a', { hasText: `E2E ${view.width}` }).count() >= 1, 'the list shows the new webhook');
  await shot('webhooks');
}
