// Sending and sharing documents (V-11): the own mail server is a small one inside this flow, so a real mail arrives with the stored PDF; an invoice is sent from its
// view, the view and the list say so; a link with a password is opened by a browser without a sign-in, which loads the PDF; the company ends the link. In 1360 px and
// in 390 px, each with an invoice of its own.
import net from 'node:net';
import { shot as pictureOf } from '../lib.mjs';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'shares', path: '/company/shares', width: 1360 },
  { name: 'shares-phone', path: '/company/shares', width: 390 },
];

const invoices = '/invoicing/Invoices';
const password = 'elbe-2026';
let server;

export default async function dispatch({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
  };
  const picture = async name => {
    await calm(page);
    await shot(name);
  };

  // the installation: the mail server of this flow and the public address of the links
  server ??= await sink();
  await open('/Settings/Mail');
  await page.fill('#mail-server input[name="Host"]', '127.0.0.1');
  await page.fill('#mail-server input[name="Port"]', String(server.port));
  await set(page, '#mail-server [name="Security"]', 'None');
  await page.fill('#mail-server input[name="FromAddress"]', 'rechnung@klangwerk.test');
  await go('#mail-server button[type="submit"]');
  await open('/Settings/General?level=global');
  await page.fill('[name="s_publicUrl"]', base);
  await go('form.mat-form button[type="submit"]');

  // an invoice: "Senden" stands at it once it is issued
  const one = await invoice(page, base, go);
  check(await page.locator('a[href^="/doc/Send?id="]').count() > 0, 'the issued invoice offers to send it');
  await picture('dispatch-invoice');
  await go('a[href^="/doc/Send?id="]');
  check((await look(page)) === 'airy', 'the page "Senden" has data-look="airy"');
  check(await page.inputValue('[name="Subject"]') === `Rechnung ${one.number}`, `the subject comes from the template (${await page.inputValue('[name="Subject"]')})`);
  check((await page.inputValue('[name="Body"]')).includes(one.number), 'the text names the invoice');
  const to = `kunde-${view.width}-${one.number.toLowerCase()}@klangwerk.test`;
  await page.fill('[name="To"]', to);
  check(await noOverflow(page), `the page "Senden" fits ${view.width} px`);
  await picture('dispatch-send');
  await go('#doc-send button[type="submit"]');
  check(new URL(page.url()).pathname === '/doc/Dispatch', `the page of the sending opens (${page.url()})`);
  for (let round = 0; round < 90 && await page.getAttribute('[data-dispatch]', 'data-dispatch') === 'Waiting'; round++) {
    await page.waitForTimeout(1000);
    await page.reload({ waitUntil: 'networkidle' });
  }

  check(await page.getAttribute('[data-dispatch]', 'data-dispatch') === 'Sent', `the mail went out (${await text('[data-dispatch]')})`);
  const mail = server.mails.find(m => m.includes(to));
  check(mail?.includes(`Rechnung-${one.number}.pdf`), 'the mail has the PDF');

  // the view and the list say so
  await page.goto(one.href, { waitUntil: 'networkidle' });
  check((await text('[data-doc-dispatch]')).includes(`per Mail an ${to}`), `the view says it (${await text('[data-doc-dispatch]')})`);
  check(await noOverflow(page), `the view fits ${view.width} px`);
  await picture('dispatch-view');
  await open(invoices);
  const row = page.locator('main tbody tr', { hasText: one.number }).first();
  for (let round = 0; round < 20 && !(await row.textContent())?.includes('Versendet'); round++) {
    // the day at the invoice comes with the event of the mail, a moment later
    await page.waitForTimeout(500);
    await page.reload({ waitUntil: 'networkidle' });
  }

  check((await row.textContent())?.includes('Versendet'), `the list says "Versendet" (${(await row.textContent())?.replace(/\s+/g, ' ').trim()})`);
  await picture('dispatch-list');

  // a link with a password
  await open(`/doc/Share?id=${one.id}`);
  await page.fill('[name="RecipientName"]', 'Hotel Hafenblick');
  await page.fill('[name="Message"]', 'Vielen Dank f\u00fcr Ihren Auftrag.');
  await page.fill('[name="Password"]', password);
  await picture('dispatch-share');
  await go('#doc-share button[type="submit"]');
  const link = await page.getAttribute('[data-share-link]', 'data-copy') ?? '';
  check(link.startsWith(`${base}/s/`), 'the link has the public address');
  check(await noOverflow(page), `the page of the sending with a link fits ${view.width} px`);
  await picture('dispatch-tab');
  await reader({ page, link, one, view, check, noOverflow });

  // the company ends it
  await open('/company/shares');
  const share = page.locator('#company-shares tbody tr', { hasText: one.number }).first();
  check((await share.textContent())?.includes('Hotel Hafenblick'), 'the list of the company has the link');
  check(!(await page.content()).includes(link.split('/s/')[1]), 'the list does not show it');
  await picture('dispatch-shares');
  await share.locator('button[data-confirm]').click();
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await go('dialog[open] button[value="ok"]');
  const ended = await page.request.get(link);
  check(ended.status() === 410 && (await ended.text()).includes('data-shared="Revoked"'), `the link says that it ended (${ended.status()})`);
}

/** The reader of the link: a browser of its own without a sign-in, in the same size. */
async function reader({ page, link, one, view, check, noOverflow }) {
  const context = await page.context().browser().newContext({
    viewport: { width: view.width, height: view.height }, colorScheme: view.colorScheme, isMobile: view.isMobile, hasTouch: view.isMobile, locale: 'de-DE', timezoneId: 'Europe/Berlin',
  });
  try {
    const other = await context.newPage();
    const errors = [];
    other.on('console', m => m.type() === 'error' && errors.push(m.text()));
    other.on('pageerror', e => errors.push(String(e)));
    const picture = name => pictureOf(other, `${view.name}-${name}`);
    const answer = await other.goto(link, { waitUntil: 'networkidle' });
    check(answer?.status() === 200 && !(await other.content()).includes(one.number), 'before the password the page names no document');
    check(await noOverflow(other), `the page of the password fits ${view.width} px`);
    await picture('dispatch-public-password');
    await other.fill('[name="Password"]', password);
    await Promise.all([other.waitForNavigation({ waitUntil: 'networkidle' }), other.click('#shared-password button[type="submit"]')]);
    check(((await other.textContent('h1')) ?? '').includes(one.number), `the document opens (${await other.textContent('h1')})`);
    const width = await other.locator('[data-shared-page="1"]').evaluate(img => (img.complete ? img.naturalWidth : 0));
    check(width > 500, `the paper is there (${width} px)`);
    check(await noOverflow(other), `the document fits ${view.width} px`);
    const button = await other.locator('[data-shared-pdf]').boundingBox();
    check(button && button.x >= 0 && button.x + button.width <= view.width && button.height >= 32, 'the button for the PDF is in reach');
    await picture('dispatch-public');
    const [download] = await Promise.all([other.waitForEvent('download'), other.click('[data-shared-pdf]')]);
    check(download.suggestedFilename() === `Rechnung-${one.number}.pdf`, `the PDF loads (${download.suggestedFilename()})`);
    check(errors.length === 0, `the page of the link has no errors in the console (${errors.join(' | ')})`);
  } finally {
    await context.close();
  }
}

/** An issued invoice of today for the hotel of the demo. */
async function invoice(page, base, go) {
  await page.goto(`${base}${invoices}/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}${invoices}/Edit?handler=Contacts&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contact)]);
  await go('#doc-form [data-doc-add]');
  const id = new URL(page.url()).searchParams.get('id');
  await page.fill('#line-form [name="Line.Name"]', 'Lautsprecher');
  await page.fill('#line-form [name="Line.Quantity"]', '2');
  await page.fill('#line-form [name="Line.UnitPrice"]', '100');
  await go('#line-form [data-line-save]');
  const href = `${base}${invoices}/Details?id=${id}`;
  await page.goto(href, { waitUntil: 'networkidle' });
  await page.click('form[data-action="issue"] button[data-confirm]');
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await go('dialog[open] button[value="ok"]');
  return { id, href, number: ((await page.textContent('h1')) ?? '').replace('Rechnung', '').trim() };
}

/** Sets `value` in a field as a person or its picker does. */
async function set(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

async function calm(page) {
  await page.evaluate(() => {
    window.scrollTo(0, 0);
    document.activeElement?.blur();
    document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
  });
}

/** A mail server that takes every mail and keeps its text (no TLS, no sign-in, this machine only). */
export function sink() {
  const mails = [];
  const listener = net.createServer(socket => {
    let data = false;
    let buffer = '';
    socket.on('error', () => {});
    socket.write('220 sink\r\n');
    socket.on('data', chunk => {
      buffer += chunk.toString('latin1');
      for (;;) {
        const end = buffer.indexOf(data ? '\r\n.\r\n' : '\r\n');
        if (end < 0) { return; }
        const part = buffer.slice(0, end);
        buffer = buffer.slice(end + (data ? 5 : 2));
        if (data) {
          mails.push(part);
          data = false;
          socket.write('250 taken\r\n');
        } else if (/^DATA/i.test(part)) {
          data = true;
          socket.write('354 go on\r\n');
        } else if (/^QUIT/i.test(part)) {
          socket.end('221 bye\r\n');
        } else {
          socket.write('250 ok\r\n');
        }
      }
    });
  });
  listener.unref();
  return new Promise(resolve => listener.listen(0, '127.0.0.1', () => resolve({ port: listener.address().port, mails })));
}
