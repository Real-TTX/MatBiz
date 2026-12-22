// Forgotten password and invitations (K-24): the flow sets up mail to a test receiver inside this process (an SMTP server on 127.0.0.1 that
// only keeps what it gets; no mail leaves the machine) and the public address, invites a new person on the page "Personen" (an address
// without an account offers "Einladen"), opens the link of the mail in a browser of its own, chooses the password and lands signed in on
// "Heute". Then "Kennwort vergessen?" with the test account: the link sets the same password again, and the flow signs in again for the
// flows after it. The rules (once, 30 minutes, three an hour, only the hash) are checked by the server tests (AccountMailTests).
import net from 'node:net';
import { newContext } from '../lib.mjs';
import { before as signIn } from './10-account.mjs';

/** How long the flow waits for a mail: the sender of the app tries every 30 seconds. */
const mailWait = 90_000;

/** Clicks a submit button and waits for the page it leads to. */
async function submit(page, button) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle', timeout: 60000 }), button.click()]);
}

/** The text of a raw message: the body of its (single) part, quoted-printable or base64 undone. */
function textOf(raw) {
  const split = raw.indexOf('\r\n\r\n');
  const head = split < 0 ? '' : raw.slice(0, split);
  let body = split < 0 ? raw : raw.slice(split + 4);
  if (/content-transfer-encoding:\s*base64/i.test(head)) {
    body = Buffer.from(body.replace(/\s+/g, ''), 'base64').toString('utf8');
  } else if (/content-transfer-encoding:\s*quoted-printable/i.test(head)) {
    body = Buffer.from(body.replace(/=\r?\n/g, '').replace(/=([0-9A-F]{2})/gi, (_, hex) => String.fromCharCode(parseInt(hex, 16))), 'latin1').toString('utf8');
  }
  return body;
}

/** A test receiver: an SMTP server on 127.0.0.1 without TLS and without a password that keeps every message by recipient. */
function startReceiver() {
  const mails = [];
  const sockets = new Set();
  const server = net.createServer(socket => {
    sockets.add(socket);
    socket.on('close', () => sockets.delete(socket));
    let buffer = '';
    let data = null;
    let to = [];
    const say = line => socket.write(line + '\r\n');
    say('220 e2e receiver');
    socket.on('data', chunk => {
      buffer += chunk.toString('latin1');
      for (;;) {
        if (data !== null) {
          const end = buffer.indexOf('\r\n.\r\n');
          if (end < 0) {
            return;
          }

          data += buffer.slice(0, end);
          buffer = buffer.slice(end + 5);
          mails.push({ to, raw: data.replace(/\r\n\.\./g, '\r\n.') });
          data = null;
          to = [];
          say('250 kept');
          continue;
        }

        const newline = buffer.indexOf('\r\n');
        if (newline < 0) {
          return;
        }

        const line = buffer.slice(0, newline);
        buffer = buffer.slice(newline + 2);
        const verb = line.slice(0, 4).toUpperCase();
        if (verb === 'EHLO') {
          say('250-e2e receiver');
          say('250 8BITMIME');
        } else if (verb === 'RCPT') {
          to.push((/<([^>]*)>/.exec(line)?.[1] ?? '').toLowerCase());
          say('250 ok');
        } else if (verb === 'DATA') {
          data = '';
          say('354 go on');
        } else if (verb === 'QUIT') {
          say('221 bye');
          socket.end();
          return;
        } else {
          say('250 ok');
        }
      }
    });
    socket.on('error', () => {});
  });

  return new Promise(resolve => server.listen(0, '127.0.0.1', () => resolve({
    port: server.address().port,
    close: () => new Promise(done => {
      for (const socket of sockets) {
        socket.destroy();
      }

      server.close(() => done());
    }),
    /** Waits for the next message to `address` after `count` earlier ones; its text. */
    async next(address, count) {
      const started = Date.now();
      while (Date.now() - started < mailWait) {
        const mine = mails.filter(m => m.to.includes(address.toLowerCase()));
        if (mine.length > count) {
          return textOf(mine[mine.length - 1].raw);
        }

        await new Promise(r => setTimeout(r, 1000));
      }

      return null;
    },
    count: address => mails.filter(m => m.to.includes(address.toLowerCase())).length,
  })));
}

/** The link of a mail to the page of a new password. */
function linkOf(text, base) {
  const match = /(https?:\/\/[^\s]+\/Account\/Reset\?token=[A-Za-z0-9_-]+)/.exec(text ?? '');
  return match && match[1].startsWith(base + '/Account/Reset?token=') ? match[1] : null;
}

/** Chooses the password on the page of a link and waits for where it leads. */
async function choosePassword(page, password) {
  await page.fill('#reset-form input[name="Password"]', password);
  await page.fill('#reset-form input[name="PasswordRepeat"]', password);
  await submit(page, page.locator('#reset-form button[type="submit"]'));
}

export default async function invite({ page, base, view, check, noOverflow, look, account }) {
  const receiver = await startReceiver();
  const browser = page.context().browser();
  const contexts = [];
  try {
    // mail to the test receiver, and the public address the links point to
    await page.goto(base + '/Settings/Mail', { waitUntil: 'networkidle' });
    await page.fill('#mail-server input[name="Host"]', '127.0.0.1');
    await page.fill('#mail-server input[name="Port"]', String(receiver.port));
    await page.fill('#mail-server input[name="FromAddress"]', 'konten@klangwerk.test');
    await submit(page, page.locator('#mail-server button[type="submit"]'));
    check(await page.locator('#mail-server input[name="Host"]').inputValue() === '127.0.0.1', 'the test receiver is the mail server');

    await page.goto(base + '/Settings/General?level=global', { waitUntil: 'networkidle' });
    await page.fill('input[name="s_publicUrl"]', base);
    await submit(page, page.locator('form.mat-form button[type="submit"]').first());
    check(await page.locator('input[name="s_publicUrl"]').inputValue() === base, `the public address is ${base}`);

    // "Personen": an address without an account offers "Einladen"
    const email = `eingeladen-${view.width}-${Date.now()}@klangwerk.test`;
    await page.goto(base + '/Company/People/Edit', { waitUntil: 'networkidle' });
    await page.fill('#person-form input[name="Email"]', email);
    await submit(page, page.locator('#person-form button.mat-btn--primary'));
    check(await page.locator('#person-invite').isVisible(), 'an unknown address offers "Einladen"');
    check(await noOverflow(page), `the invitation fits ${view.width} px`);
    await page.fill('#person-invite input[name="Name"]', `Ida ${view.name}`);
    await submit(page, page.locator('#person-invite-button'));
    check(new URL(page.url()).pathname === '/Company/People/Edit' && new URL(page.url()).searchParams.has('id'), `the invited person is shown (${page.url()})`);

    // the invitation in the mail, opened in a browser of its own
    const invitation = await receiver.next(email, 0);
    const link = linkOf(invitation, base);
    check(link !== null, `the invitation came with a link to ${base} (${(invitation ?? 'no mail').slice(0, 120)})`);
    const invited = await newContext(browser, view);
    contexts.push(invited);
    const person = await invited.newPage();
    if (link) {
      await person.goto(link, { waitUntil: 'networkidle' });
      check((await person.locator('#reset-title').textContent())?.includes('Willkommen'), 'the link greets the invited person');
      check(await noOverflow(person), `the page of the link fits ${view.width} px`);
      check((await look(person)) === 'airy', 'the page of the link has data-look="airy"');
      await choosePassword(person, `Ida-Kennwort-${view.width}`);
      check(new URL(person.url()).pathname === '/', `the invited person lands signed in on "Heute" (${person.url()})`);
    }

    // "Kennwort vergessen?" with the test account
    const anonymous = await newContext(browser, view);
    contexts.push(anonymous);
    const forgot = await anonymous.newPage();
    await forgot.goto(base + '/Account/Login?local=1', { waitUntil: 'networkidle' });
    check(await forgot.locator('#login-forgot').isVisible(), 'the sign-in offers "Kennwort vergessen?"');
    await submit(forgot, forgot.locator('#login-forgot'));
    check(new URL(forgot.url()).pathname === '/Account/Forgot', `the link leads to /Account/Forgot (${forgot.url()})`);
    check(await noOverflow(forgot), `/Account/Forgot fits ${view.width} px`);
    const before = receiver.count(account.email);
    await forgot.fill('#forgot-form input[name="Email"]', account.email);
    await submit(forgot, forgot.locator('#forgot-form button[type="submit"]'));
    check(await forgot.locator('#forgot-sent').isVisible(), 'the answer is the one sentence');
    const reset = linkOf(await receiver.next(account.email, before), base);
    check(reset !== null, `the test account got a link to ${base}`);
    if (reset) {
      await forgot.goto(reset, { waitUntil: 'networkidle' });
      check((await forgot.locator('#reset-title').textContent())?.includes('Neues Kennwort'), 'the link asks for a new password');
      check(await noOverflow(forgot), `the page of the link fits ${view.width} px`);
      await choosePassword(forgot, account.password);
      check(!new URL(forgot.url()).pathname.startsWith('/Account/'), `the test account is signed in again (${forgot.url()})`);
      await forgot.goto(reset, { waitUntil: 'networkidle' });
      check(await forgot.locator('#reset-forgot').isVisible(), 'the link works only once');
    }
  } finally {
    for (const context of contexts) {
      await context.close();
    }

    await receiver.close();
  }

  // the new password ended every session of the test account: sign in again for the flows after this one
  await signIn({ page, base, account });
  check(!new URL(page.url()).pathname.startsWith('/Account/Login'), 'signed in again after the new password');
}
