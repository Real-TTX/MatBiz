// The cards of what the core connects itself (C-10) on the page "Verbindungen": MatIdentity (not set up here), mail against a small SMTP stand-in inside this
// process (127.0.0.1, a free port, takes every sign-in and counts those without a mail), a NAS nobody answers at (nas.invalid) with a week of backups, and three devices.
// "Prüfen" on a card, "Alle prüfen", a device disconnected from the card and from the list. Everything it makes is gone afterwards. Looked at in 1440 px
// light and 390 px dark; what the checks say in every case is tested by the server tests (Connections/ConnectionCardTests).
import net from 'node:net';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'connection-devices', path: '/Settings/Connections/Devices', width: 1360 },
];

const overview = '/Settings/Connections';
const devicesPage = '/Settings/Connections/Devices';
const api = '/api/apps/v1/';

/**
 * An SMTP server that takes every sign-in. A sign-in counts as a check until a mail follows in it: MatBiz tries mails that failed in an earlier flow again after ten
 * minutes, and one of them may come here meanwhile.
 */
function startMail() {
  const mail = { checks: 0 };
  const server = net.createServer(socket => {
    let checks = false;
    socket.setEncoding('utf8');
    socket.on('error', () => {});
    socket.write('220 mail.test ESMTP\r\n');
    socket.on('data', text => {
      for (const line of text.split('\r\n').filter(Boolean)) {
        const word = line.split(' ')[0].toUpperCase();
        if (word === 'EHLO') {
          socket.write('250-mail.test\r\n250 AUTH PLAIN\r\n');
        } else if (word === 'AUTH') {
          mail.checks++;
          checks = true;
          socket.write('235 ok\r\n');
        } else if (word === 'QUIT') {
          socket.end('221 bye\r\n');
        } else {
          if (word === 'MAIL' && checks) {
            mail.checks--;
            checks = false;
          }

          socket.write('250 ok\r\n');
        }
      }
    });
  });
  return new Promise(resolve => server.listen(0, '127.0.0.1', () => {
    mail.port = server.address().port;
    mail.close = () => new Promise(done => server.close(() => done()));
    resolve(mail);
  }));
}

/** Sets a choice (mat-field kind="select") without opening its list. */
async function choose(page, selector, value) {
  await page.evaluate(([s, v]) => {
    const field = document.querySelector(s);
    field.value = v;
    field.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

async function submit(page, selector) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator(selector).first().click()]);
}

/** Clicks a button that asks first, and says yes. */
async function confirmed(page, selector) {
  await page.locator(selector).first().scrollIntoViewIfNeeded();
  await page.locator(selector).first().click();
  await page.waitForSelector('dialog[open]');
  await submit(page, 'dialog[open] button[value="ok"]');
}

export default async function connectionCards({ page, base, view, check, shot, noOverflow, look }) {
  const phone = view.width < 600;
  const size = phone ? { width: view.width, height: view.height } : { width: 1440, height: 900 };
  const open = path => page.goto(base + path, { waitUntil: 'networkidle' });
  const card = id => page.locator(`[data-connection="${id}"]`);
  const says = async (id, state, ...parts) => {
    const text = await card(id).innerText();
    const missing = parts.filter(p => !(p instanceof RegExp ? p.test(text) : text.includes(p)));
    const now = await card(id).getAttribute('data-state');
    check(now === state && missing.length === 0, `${id} is ${state}${missing.length ? ` (missing: ${missing.join(' | ')} in: ${text.replace(/\s+/g, ' ')})` : now === state ? '' : ` (${now})`}`);
  };
  const fits = async what => {
    check(await noOverflow(page), `${what} fits ${size.width} px`);
    const short = await page.locator('#connections .mat-item__title:visible, #connections .mat-item__text:visible').evaluateAll(
      parts => parts.filter(p => p.scrollWidth > p.clientWidth + 1 && p.clientWidth > 0).map(p => p.textContent.trim()));
    check(short.length === 0, `${what} cuts no line of a row${short.length ? ` (${short.join(', ')})` : ''}`);
    // the page cuts what runs out of it: every button, row and card is measured, too
    const cut = await page.locator('main .mat-btn:visible, main .mat-item:visible, main .mat-card:visible, main table:visible').evaluateAll(
      (parts, width) => parts.filter(p => p.getBoundingClientRect().right > width).map(p => p.textContent.trim().slice(0, 40)), size.width);
    check(cut.length === 0, `${what} shows everything at ${size.width} px${cut.length ? ` (${cut.join(', ')})` : ''}`);
  };
  /** A picture of the whole page: the window as high as the page. */
  const whole = async name => {
    const height = await page.evaluate(() => Math.max(...[document.documentElement, document.querySelector('main')].map(e => e?.scrollHeight ?? 0)));
    await page.setViewportSize({ width: size.width, height: Math.max(size.height, Math.min(height + 160, 4000)) });
    await shot(name);
    await page.setViewportSize(size);
  };

  const mail = await startMail();
  await page.setViewportSize(size);
  const target = `NAS ${view.name}`;
  const plan = `Nachts aufs NAS ${view.name}`;
  let before = null;
  let targetPage = null;
  try {
    // nothing of it set up: what there is to do
    before = await server();
    await server({ Host: '' });
    await open(overview);
    check((await look(page)) === 'airy', 'the page has data-look="airy"');
    check(await page.locator('#connections > [data-connection]').count() === 8, 'eight cards');
    const order = await page.locator('#connections > [data-connection]').evaluateAll(cards => cards.map(c => c.dataset.connection));
    check(order.join() === 'matcloud,identity,mail,nas,matpaper,matdo,matai,devices', `in their order (${order.join()})`);
    await says('identity', 'NotConnected', 'Eine Anmeldung für alle Apps, Rechte je Person.', 'Nicht verbunden');
    await says('mail', 'NotSetUp', 'Nicht eingerichtet', 'Verbinde einen Mailserver', 'Verbinden');
    await fits('the page with nothing connected');
    await whole('cards-empty');
    await submit(page, '[data-connection="nas"] .mat-card__foot a');
    check(new URL(page.url()).pathname === '/Settings/Backup/Targets/Edit', `"Verbinden" of the NAS leads to a new target (${page.url()})`);

    // a mail server that takes the sign-in
    await server({ Host: '127.0.0.1', Port: String(mail.port), Security: 'None', UserName: 'biz', Password: 'geheim-4711', FromAddress: 'rechnung@klangwerk.test' });

    // a target that has a backup: made in a folder of the server, then the target becomes the share (its run stays)
    await open('/Settings/Backup/Targets/Edit');
    await page.fill('#target-form input[name="Name"]', target);
    await choose(page, '#target-form [name="Kind"]', 'Local');
    await submit(page, '#target-form button[type="submit"]:not([formnovalidate])');
    await open('/Settings/Backup/Targets');
    targetPage = await page.locator('a[href*="/Settings/Backup/Targets/Edit?id="]', { hasText: target }).getAttribute('href');
    await open('/Settings/Backup/Plans/Edit');
    await page.fill('#plan-form input[name="Name"]', plan);
    await choose(page, '#plan-form [name="TargetId"]', new URL(targetPage, base).searchParams.get('id'));
    await submit(page, '#plan-form button[type="submit"]:not([formnovalidate])');
    await open('/Settings/Backup');
    await submit(page, `#backup-plans tr:has-text("${plan}") button[type="submit"]`);
    await open(targetPage);
    await choose(page, '#target-form [name="Kind"]', 'Smb');
    await page.fill('#target-form input[name="Host"]', 'nas.invalid');
    await page.fill('#target-form input[name="Share"]', 'backup');
    await page.fill('#target-form input[name="Path"]', '');
    await submit(page, '#target-form button[type="submit"]:not([formnovalidate])');

    // three devices
    const names = ['ANNA-PC', 'Werkstatt-MacBook', 'iPhone von Anna'].map(n => `${n} ${view.name === 'phone' ? 'P' : 'D'}`);
    const keys = [];
    for (const [i, platform] of ['windows', 'macos', 'ios'].entries()) {
      keys.push(await device(names[i], platform));
    }

    await open(overview);
    await says('mail', 'Connected', 'Verbunden', 'Mails gehen über einen eigenen Mailserver', 'Absender rechnung@klangwerk.test', 'Prüfen');
    await says('nas', 'Connected', /Sicherung täglich um \d\d:\d\d Uhr auf \\\\nas\.invalid\\backup/, 'Letzte Sicherung', 'Prüfen', 'Trennen');
    check(await card('nas').locator('[data-day]').count() === 7, 'the NAS shows seven days');
    check(await card('nas').locator('[data-day="Ok"]').count() === 1, 'today it was backed up');
    await says('devices', 'Connected', /\d+ verbunden/, ...names.map(n => `MatBiz · ${n}`), 'admin@example.com', 'Server verbinden', 'Alle Geräte');
    check(await card('devices').locator('[data-rows] > li').count() === 3, 'the card shows three devices');
    await fits('the page with everything connected');

    // the fixed words, and none of the others on a card
    const words = await page.locator('#connections').innerText();
    for (const word of ['Entfernen', 'Netzwerkfreigabe', 'Abmelden']) {
      check(!words.includes(word), `no card says "${word}"`);
    }
    check(!words.includes('geheim-4711') && !/\bbiz\b/.test(words), 'neither the user nor the password of the mail server shows');

    // "Prüfen" on the card: signs in, sends nothing
    await submit(page, '[data-connection="mail"] form[action*="handler=CheckOne"] button');
    check(new URL(page.url()).pathname === overview, `the check leads back (${page.url()})`);
    check(mail.checks === 1, `one sign-in, no mail (${mail.checks})`);
    await says('mail', 'Connected', /Geprüft/);
    await whole('cards-connected');

    // "Alle prüfen": the NAS does not answer, the mail server does
    await submit(page, '#connections-check');
    check(mail.checks === 2, '"Alle prüfen" checks the mail server once more');
    await says('mail', 'Connected');
    await says('nas', 'Problem', 'Prüfung fehlgeschlagen', 'Das NAS antwortet nicht richtig.');
    await fits('the page after a failed check');
    await whole('cards-nas-failed');

    // a device of the card: asked first, then its key stops working
    const first = card('devices').locator('[data-rows] > li').first();
    const name = names[2];
    check((await first.innerText()).includes(name), `the newest device stands first (${(await first.innerText()).replace(/\s+/g, ' ')})`);
    await first.locator('button[data-confirm]').scrollIntoViewIfNeeded();
    await first.locator('button[data-confirm]').click();
    await page.waitForSelector('dialog[open]');
    check((await page.locator('dialog[open]').innerText()).includes(`${name} trennen?`), 'the question names the device');
    await shot('cards-disconnect');
    await submit(page, 'dialog[open] button[value="ok"]');
    check(new URL(page.url()).pathname === overview, `back to the connections (${page.url()})`);
    check(!(await card('devices').innerText()).includes(name), 'the device is gone from the card');
    const me = await page.request.get(base + api + 'me', { headers: { Authorization: `Bearer ${keys[2]}` } });
    check(me.status() === 401, `its key answers 401 (${me.status()})`);

    // "Alle Geräte": the list, searched, the others disconnected there
    await submit(page, '[data-connection="devices"] .mat-card__foot a');
    check(new URL(page.url()).pathname === devicesPage, `"Alle Geräte" leads to the list (${page.url()})`);
    check((await page.locator('#connection-devices').innerText()).includes(names[0]), 'the list has the devices');
    await fits('the list of the devices');
    await whole('cards-devices');
    await open(`${devicesPage}?q=${encodeURIComponent(names[0])}`);
    check(await page.locator('#connection-devices tbody tr').count() === 1, 'the search finds one device');
    for (const n of names.slice(0, 2)) {
      await open(`${devicesPage}?q=${encodeURIComponent(n)}`);
      await confirmed(page, '#connection-devices tbody tr button[data-confirm]');
      check(new URL(page.url()).pathname === devicesPage, `"Trennen" in the list stays there (${page.url()})`);
    }

    // "Trennen" of the NAS leads to its target, where it is deleted; nothing ends on the card
    await open(overview);
    await submit(page, '[data-connection="nas"] .mat-card__foot a:has-text("Trennen")');
    check(new URL(page.url()).pathname === '/Settings/Backup/Targets/Edit', `"Trennen" leads to the target (${page.url()})`);
  } finally {
    await tidy();
    await mail.close();
    await page.setViewportSize({ width: view.width, height: view.height });
  }

  await open(overview);
  check(await card('nas').getAttribute('data-state') === 'NotConnected', 'without its target the NAS is not connected any more');

  /** The own mail server as the form has it; with values it is saved first. */
  async function server(values) {
    await open('/Settings/Mail');
    const field = name => page.locator(`#mail-server [name="${name}"]`).first();
    if (values) {
      for (const [name, value] of Object.entries(values)) {
        if (name === 'Security') {
          await choose(page, '#mail-server [name="Security"]', value);
        } else {
          await field(name).fill(value);
        }
      }
      await submit(page, '#mail-server button[type="submit"]');
    }
    return Object.fromEntries(await Promise.all(['Host', 'Port', 'Security', 'UserName', 'FromAddress'].map(async name => [name, await field(name).inputValue()])));
  }

  /** A device that signed in: the code allowed in the browser, the key fetched. */
  async function device(deviceName, platform) {
    const client = platform === 'ios' ? 'matbiz-ios' : 'matbiz-desktop';
    const start = await (await page.request.post(base + api + 'device/start', { data: { client, deviceName, platform } })).json();
    const link = new URL(start.verificationUrl);
    await open(link.pathname + link.search);
    await submit(page, '#device-link-form button[formaction*="handler=Allow"]');
    const polled = await page.request.post(base + api + 'device/poll', { data: { deviceCode: start.deviceCode } });
    return (await polled.json()).token;
  }

  /** The mail server as before; the plan and the target gone. */
  async function tidy() {
    if (before) {
      await server(before);
    }
    await open('/Settings/Backup/Plans');
    const link = page.locator('a[href*="/Settings/Backup/Plans/Edit?id="]', { hasText: plan });
    if (await link.count() > 0) {
      await open(await link.first().getAttribute('href'));
      await confirmed(page, '#plan-form [formaction*="handler=Delete"]');
    }
    if (targetPage) {
      await open(targetPage);
      await confirmed(page, '#target-form [formaction*="handler=Delete"]');
    }
  }
}
