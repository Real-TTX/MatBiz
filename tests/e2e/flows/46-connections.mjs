// The connections (C-04): the page "Verbindungen" and the way to MatCloud against a small stand-in inside this process (127.0.0.1, a free
// port; nothing leaves the machine). Not connected, an address nobody answers at (the error stands at the field), waiting with the code,
// confirmed in the stand-in (the page moves on by itself), switched off, lost, connected again, disconnected. That the key of the device
// shows nowhere and that nobody but an administrator gets in is checked by the server tests (Connections/MatCloudTests).
import http from 'node:http';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'connections', path: '/Settings/Connections', width: 1360 },
  { name: 'connections-phone', path: '/Settings/Connections', width: 390 },
];

const overview = '/Settings/Connections';
const cloudPage = '/Settings/Connections/MatCloud';

/** A MatCloud on this machine: the sign-in, the account, the sign-out. */
function startCloud() {
  const cloud = { approved: false, switchedOff: false, removed: false, calls: [] };
  const server = http.createServer((request, response) => {
    const path = request.url.split('?')[0];
    cloud.calls.push(path);
    const answer = (status, body) => {
      response.writeHead(status, { 'content-type': 'application/json' });
      response.end(body === undefined ? undefined : JSON.stringify(body));
    };
    const person = { userName: 'klangwerk', displayName: 'Klangwerk HiFi GmbH', deviceName: 'MatBiz (localhost)', app: 'matbiz', serverVersion: '1.0' };
    request.resume();
    request.on('end', () => {
      if (path === '/api/v1/devices/link') {
        cloud.approved = false;
        answer(200, { code: 'KLNG-2026', verificationUrl: `${cloud.address}/Connect?code=KLNG-2026`, pollToken: 'poll', expiresInSeconds: 600, intervalSeconds: 2 });
      } else if (path === '/api/v1/devices/link/poll') {
        answer(200, cloud.approved ? { state: 'Approved', login: { token: 'e2e-device-key', deviceId: 1, account: person } } : { state: 'Pending' });
      } else if (cloud.removed) {
        answer(401, { message: 'raw words of the other side' });
      } else if (cloud.switchedOff) {
        answer(403, { message: 'raw words of the other side' });
      } else if (path === '/api/v1/account') {
        answer(200, person);
      } else if (path === '/api/v1/devices/logout') {
        answer(204);
      } else {
        answer(404, { message: 'raw words of the other side' });
      }
    });
  });
  return new Promise(resolve => server.listen(0, '127.0.0.1', () => {
    cloud.address = `http://127.0.0.1:${server.address().port}`;
    cloud.close = () => new Promise(done => {
      server.closeAllConnections();
      server.close(() => done());
    });
    resolve(cloud);
  }));
}

/** Clicks a button that submits a form and waits for the page after it. */
async function submit(page, selector) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator(selector).click()]);
}

export default async function connections({ page, base, view, check, shot, noOverflow, look }) {
  const open = path => page.goto(base + path, { waitUntil: 'networkidle' });
  const text = selector => page.locator(selector).first().innerText();
  const fits = async what => {
    check(await noOverflow(page), `${what} fits ${view.width} px`);
    // the page cuts what runs out of it, so the buttons are measured, too
    const cut = await page.locator('main .mat-btn:visible').evaluateAll((buttons, width) => buttons.filter(b => b.getBoundingClientRect().right > width).map(b => b.textContent.trim()), view.width);
    check(cut.length === 0, `${what} shows every button at ${view.width} px${cut.length ? ` (${cut.join(', ')})` : ''}`);
  };

  // an address nobody listens at: a server that was there and is gone
  const gone = await startCloud();
  await gone.close();
  const cloud = await startCloud();
  try {
    // the way there: "Einstellungen" → "Verbindungen" → the card
    await open('/Settings');
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator(`a.mat-item__main[href="${overview}"]`).click()]);
    check((await look(page)) === 'airy', 'the page has data-look="airy"');
    check(await page.locator('[data-connection="matcloud"][data-state="NotConnected"]').count() === 1, 'MatCloud is a card and not connected');
    check(await page.locator(`.mat-nav__item[href="${overview}"][aria-current="page"]`).count() === 1, '"Verbindungen" is the current entry of the menu');
    check(await page.locator('#connections-check').count() === 0, '"Alle prüfen" waits for something to check');
    await fits('the overview');
    await shot('connections');

    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator('[data-connection="matcloud"] a').first().click()]);
    check(new URL(page.url()).pathname === cloudPage, `the card leads to MatCloud (${page.url()})`);
    check(await page.locator('input[name="Server"]').inputValue() === 'https://matcloud.info', 'the address of MatCloud is there already');
    await fits('the page of MatCloud');
    await shot('matcloud-connect');

    // nobody answers
    await page.fill('input[name="Server"]', gone.address);
    await submit(page, '#cloud-connect-button');
    check(/nicht erreichbar/.test(await text('form#cloud-connect')), 'an address nobody answers at says so at the field');
    check(await page.locator('input[name="Server"]').inputValue() === gone.address, 'the typed address stays');
    await fits('the page with an error');
    await shot('matcloud-error');

    // the code
    await page.fill('input[name="Server"]', cloud.address);
    await submit(page, '#cloud-connect-button');
    check((await text('#cloud-code')).trim() === 'KLNG-2026', 'the page shows the code');
    const link = page.locator('#cloud-open');
    check(await link.getAttribute('href') === `${cloud.address}/Connect?code=KLNG-2026`, 'the button leads to MatCloud with the code');
    check(await link.getAttribute('target') === '_blank', 'MatCloud opens beside MatBiz');
    await fits('the page with the code');
    await shot('matcloud-waiting');
    await open(overview);
    check(/Wartet auf Bestätigung/.test(await text('[data-connection="matcloud"]')), 'the card says that it waits');
    await fits('the overview while waiting');
    await shot('connections-waiting');

    // confirmed over there: the page finds out by itself
    await open(cloudPage);
    cloud.approved = true;
    await page.waitForSelector('#cloud-account', { timeout: 30000 });
    await page.waitForLoadState('networkidle');
    check(/Klangwerk HiFi GmbH \(klangwerk\)/.test(await text('#cloud-account')), 'the page moves on by itself and shows the account');
    await fits('the page connected');
    await shot('matcloud-connected');
    await submit(page, '#cloud-check');
    check(/Zuletzt geprüft/.test(await text('#cloud-account')), 'a check notes its time');
    await open(overview);
    check(await page.locator('[data-connection="matcloud"][data-state="Connected"]').count() === 1, 'the card says connected');
    await fits('the overview connected');
    await shot('connections-connected');

    // switched off over there: "Alle prüfen" finds out, the connection stays
    cloud.switchedOff = true;
    await submit(page, '#connections-check');
    check(/Ausgeschaltet/.test(await text('[data-connection="matcloud"]')), 'the card says switched off');
    await shot('connections-switched-off');
    await open(cloudPage);
    check(await page.locator('#cloud-switched-off').count() === 1, 'the page says that MatBiz is switched off');
    await fits('the page switched off');
    await shot('matcloud-switched-off');

    // removed over there: lost, and connected again with one click
    cloud.switchedOff = false;
    cloud.removed = true;
    await submit(page, '#cloud-check');
    check(await page.locator('#cloud-reconnect').count() === 1, 'a lost connection offers "Neu verbinden"');
    check(!/raw words/.test(await page.content()), 'the words of the other side never show');
    await fits('the page lost');
    await shot('matcloud-lost');
    await open(overview);
    await shot('connections-lost');
    await open(cloudPage);
    cloud.removed = false;
    await submit(page, '#cloud-reconnect');
    check(await page.locator('#cloud-code').count() === 1, '"Neu verbinden" shows a new code');
    cloud.approved = true;
    await page.waitForSelector('#cloud-account', { timeout: 30000 });
    await page.waitForLoadState('networkidle');

    // disconnected, after a question
    await page.locator('#cloud-disconnect').click();
    await page.waitForSelector('dialog[open]');
    await shot('matcloud-disconnect');
    await submit(page, 'dialog[open] button[value="ok"]');
    check(await page.locator('form#cloud-connect').count() === 1, 'after "Trennen" MatCloud is not connected');
    check(cloud.calls.includes('/api/v1/devices/logout'), 'the device is signed out over there');
  } finally {
    await cloud.close();
  }
}
