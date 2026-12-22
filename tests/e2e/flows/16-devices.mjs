// Devices of the client API (K-16): a device starts its sign-in, the administrator allows the code in the browser, the device reads "me" with
// its key, "Verbundene Geräte" disconnects it, after that its key answers 401. Both pages are used the same way at 390 px.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'devices-list', path: '/Account/Devices', width: 1360 },
  { name: 'devices-link-phone', path: '/Account/Devices/Link', width: 390 },
];

const api = '/api/apps/v1/';

export default async function devices({ page, base, view, check, shot, noOverflow, look }) {
  const name = `E2E-${view.width}-${Date.now().toString(36)}`;

  // the device asks for a code (no key yet)
  const started = await page.request.post(base + api + 'device/start', { data: { client: 'matbiz-desktop', deviceName: name, platform: 'windows' } });
  check(started.status() === 200, `device/start answers 200 (${started.status()})`);
  const start = await started.json();
  check(/^[A-Z]{4}-\d{4}$/.test(start.userCode), `the code looks like WXYZ-1234 (${start.userCode})`);

  const pending = await page.request.post(base + api + 'device/poll', { data: { deviceCode: start.deviceCode } });
  check(pending.status() === 428 && (await pending.json()).error === 'authorization_pending', 'the device waits for the person');

  // the person allows it in the browser (signed in as admin@example.com)
  const link = new URL(start.verificationUrl);
  const response = await page.goto(base + link.pathname + link.search, { waitUntil: 'networkidle' });
  check(response?.status() === 200, `the link page answers 200 (${response?.status()})`);
  check((await page.textContent('[data-device-code]'))?.trim() === start.userCode, 'the page shows the code of the device');
  check(await noOverflow(page), `the link page fits ${view.width} px`);
  check((await look(page)) === 'airy', 'the link page has data-look="airy"');
  await shot('devices-link');
  await Promise.all([
    page.waitForNavigation({ waitUntil: 'networkidle' }),
    page.click('#device-link-form button[formaction*="handler=Allow"]'),
  ]);
  check(new URL(page.url()).pathname === '/Account/Devices', `allowing leads to the devices (${page.url()})`);

  // the device gets its key once and reads "me"
  const polled = await page.request.post(base + api + 'device/poll', { data: { deviceCode: start.deviceCode } });
  check(polled.status() === 200, `the device gets its key (${polled.status()})`);
  const { token } = await polled.json();
  check(token?.startsWith('mbz_'), 'the key starts with mbz_');
  const headers = { Authorization: `Bearer ${token}` };
  const me = await page.request.get(base + api + 'me', { headers });
  check(me.status() === 200, `GET me answers 200 (${me.status()})`);
  const body = me.status() === 200 ? await me.json() : {};
  check(body.person?.email === 'admin@example.com', `me names the person (${body.person?.email})`);
  check(body.device?.name === name, 'me names the device');

  // "Verbundene Geräte": the device is there; disconnect it after the question
  await page.goto(base + '/Account/Devices', { waitUntil: 'networkidle' });
  check((await page.textContent('#devices'))?.includes(name) === true, 'the device is in the list');
  check(await noOverflow(page), `the devices fit ${view.width} px`);
  await shot('devices-list');
  const row = page.locator('#devices tr', { hasText: name });
  await row.locator('button[data-confirm]').scrollIntoViewIfNeeded();
  await row.locator('button[data-confirm]').click();
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('dialog[open] button[value="ok"]')]);
  check(!((await page.textContent('#devices'))?.includes(name) ?? false), 'the device is gone from the list');

  const after = await page.request.get(base + api + 'me', { headers });
  check(after.status() === 401, `its key answers 401 now (${after.status()})`);
  check((await after.json()).code === 'unauthorized', 'the answer is a problem with code unauthorized');
}
