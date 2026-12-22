// Notifications and "Aufgaben" (K-17): the test account subscribes to "Eine Notiz wurde gespeichert" (the sample module), Lena Brandt (RoleDemo)
// writes a note in a browser of her own, the app's own dispatcher tells the test account within seconds: the bell counts it, the list shows it,
// opening it leads to the note and marks it read. Then the test account writes an own task and ticks it off. Every page in 1360 px and
// 390 px. Rights, sources, the clean-up and the API are checked by the server tests (MatBiz.Tests.Notifications).

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'notifications', path: '/Notifications', width: 1360 },
  { name: 'todos', path: '/Todos', width: 1360 },
  { name: 'todos-phone', path: '/Todos', width: 390 },
];

/** Lena Brandt of the demo (RoleDemo): a member of Klangwerk with the role "Mitarbeit". */
const lena = { email: 'lena.brandt@klangwerk.example', password: process.env.MATBIZ_E2E_PASSWORD || 'Start12345' };

const pages = ['/Notifications', '/Notifications/Settings', '/Todos', '/Todos/Edit'];

/** Clicks a submit button and waits for the page it leads to. */
async function submit(page, button) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), button.click()]);
}

export default async function notifications({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of pages) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // subscribe to "Eine Notiz wurde gespeichert"
  await page.goto(base + '/Notifications/Settings', { waitUntil: 'networkidle' });
  const created = page.locator('main #sub-sample-note-saved');
  check(await created.count() === 1, 'the settings offer the event sample.note.saved');
  if (!(await created.isChecked())) {
    await page.locator('main label[for="sub-sample-note-saved"]').click();
  }
  await submit(page, page.locator('main #subscriptions-save'));
  check(await page.locator('main #sub-sample-note-saved').isChecked(), 'the subscription is saved');

  // Lena writes a note in a browser of her own
  const title = `E2E Lena ${view.width}`;
  const browser = page.context().browser();
  const her = await browser.newContext({ viewport: { width: view.width, height: view.height }, isMobile: view.isMobile, hasTouch: view.isMobile, locale: 'de-DE', colorScheme: view.colorScheme });
  const lenaPage = await her.newPage();
  try {
    await lenaPage.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
    await lenaPage.fill('#login-form input[name="Email"]', lena.email);
    await lenaPage.fill('#login-form input[name="Password"]', lena.password);
    await Promise.all([lenaPage.waitForNavigation({ waitUntil: 'networkidle' }), lenaPage.click('#login-form button[type="submit"]')]);
    await lenaPage.goto(base + '/sample/Edit', { waitUntil: 'networkidle' });
    await lenaPage.fill('main input[name="Title"]', title);
    await lenaPage.fill('main textarea[name="Body"]', 'Ende zu Ende');
    await submit(lenaPage, lenaPage.locator('main form.mat-form button[type="submit"]').first());
    check(new URL(lenaPage.url()).pathname === '/sample', `Lena's note is saved (${lenaPage.url()})`);
  } finally {
    await her.close();
  }

  // the test account is told within seconds: the bell counts, the list shows it unread
  let row = page.locator('main #notification-list li.is-unread', { hasText: title });
  for (let i = 0; i < 20 && (await row.count()) === 0; i++) {
    await page.waitForTimeout(1000);
    await page.goto(base + '/Notifications', { waitUntil: 'networkidle' });
    row = page.locator('main #notification-list li.is-unread', { hasText: title });
  }
  check(await row.count() === 1, `the notification about "${title}" arrives`);
  check(await page.locator('#notification-bell .mat-topbar__badge').count() === 1, 'the bell shows a count');
  check(await noOverflow(page), `the notifications fit ${view.width} px`);
  await shot('notifications');

  // between the two views: the long title and two buttons, without the menu beside the page (640 px) and with it (from 901 px on)
  if (!view.isMobile) {
    for (const width of [640, 910]) {
      await page.setViewportSize({ width, height: view.height });
      await page.goto(base + '/Notifications', { waitUntil: 'networkidle' }); // guardHeader measures while the page loads
      check(await page.locator('#page-actions .mat-btn').count() === 2, `both buttons stand at the title at ${width} px`);
      check(await noOverflow(page), `the notifications fit ${width} px`);
      await shot(`notifications-${width}`);
    }
    await page.setViewportSize({ width: view.width, height: view.height });
    await page.goto(base + '/Notifications', { waitUntil: 'networkidle' });
  }

  // open it: the note opens, and the notification is read
  await submit(page, row.locator('button.mat-item__main'));
  check(new URL(page.url()).pathname === '/sample/Edit', `the notification opens the note (${page.url()})`);
  await page.goto(base + '/Notifications', { waitUntil: 'networkidle' });
  const readRow = page.locator('main #notification-list li', { hasText: title });
  check(await readRow.count() === 1 && !(await readRow.first().getAttribute('class'))?.includes('is-unread'), 'the opened notification is read');

  // an own task: write it, then tick it off
  const own = `E2E Eigene ${view.width}`;
  await page.goto(base + '/Todos/Edit', { waitUntil: 'networkidle' });
  await page.fill('main input[name="Title"]', own);
  await page.fill('main textarea[name="Note"]', 'Ende zu Ende');
  check(await noOverflow(page), `the form of a task fits ${view.width} px`);
  await submit(page, page.locator('main #todo-form button[type="submit"]').first());
  const ownRow = page.locator('main tr', { hasText: own });
  check(await ownRow.count() === 1, 'the own task is in the list');
  check(await noOverflow(page), `the list of tasks fits ${view.width} px`);
  await shot('todos');
  await submit(page, ownRow.locator('button[data-todo-close]'));
  check(await page.locator('main tr', { hasText: own }).count() === 0, 'the ticked-off task leaves the open list');
  await page.goto(base + '/Todos?state=done', { waitUntil: 'networkidle' });
  check(await page.locator('main tr', { hasText: own }).count() === 1, 'it is among the done ones');
  check(await noOverflow(page), `the done tasks fit ${view.width} px`);
}
