// The frame of every page (K-11): the menu from the modules (on a phone through the burger), the company switcher with two companies (the
// administrator makes the second one, "Klangwerk Studio GmbH", once, then switches to it and back, so Klangwerk stays the company of the later
// flows), the menu "New" in the header bar, and the account block at the foot of the menu: Lena Brandt (RoleDemo) signs out through it in a
// browser of her own. Nothing sticks out sideways, the account block stays reachable.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'shell-today', path: '/', width: 1360 },
  { name: 'shell-today-phone', path: '/', width: 390 },
];

/** The second company of the switch. */
const studio = 'Klangwerk Studio GmbH';

/** Lena Brandt of the demo (RoleDemo): a member of Klangwerk with the role "Mitarbeit". */
const lena = { email: 'lena.brandt@klangwerk.example', password: process.env.MATBIZ_E2E_PASSWORD || 'Start12345' };

/** Below 900 px the menu is a drawer: opens it through the burger; nothing on a wide screen. */
async function openMenu(page, view) {
  if (view.width >= 900) {
    return;
  }

  await page.click('.mat-burger');
  await page.waitForSelector('.mat-app.is-nav-open .mat-nav', { state: 'visible' });
  await page.waitForTimeout(400);
}

/** Whether the element is inside the window (not only in the page). */
async function inView(page, selector) {
  const box = await page.locator(selector).boundingBox();
  const size = page.viewportSize();
  return !!box && box.x >= 0 && box.y >= 0 && box.x + box.width <= size.width + 1 && box.y + box.height <= size.height + 1;
}

/** Chooses a company in the switcher; the switch goes to "Today". */
async function switchTo(page, base, view, name) {
  await page.goto(base + '/', { waitUntil: 'networkidle' });
  await openMenu(page, view);
  await page.click('#company-switch');
  await page.waitForSelector('#company-menu', { state: 'visible' });
  await Promise.all([
    page.waitForNavigation({ waitUntil: 'networkidle' }),
    page.click(`#company-menu button[role="menuitemradio"]:has-text("${name}")`),
  ]);
}

export default async function shell({ page, base, view, check, shot, noOverflow, look }) {
  // the menu of the modules: "Today", the notes of the sample under "Betrieb", the administration, the account block at the foot
  await page.goto(base + '/', { waitUntil: 'networkidle' });
  check((await look(page)) === 'airy', '/ has data-look="airy"');
  await openMenu(page, view);
  check(await page.isVisible('.mat-nav__item[data-menu-key="today"][aria-current="page"]'), `"Heute" is the current item at ${view.width} px`);
  check(await page.isVisible('.mat-nav__item[href="/sample"]'), 'the notes of the sample are in the menu');
  check((await page.textContent('.mat-nav__scroll'))?.includes('Verwaltung') === true, 'the administration is the last group');
  check(await inView(page, '#user-button'), `the account block is reachable at ${view.width} px`);
  check(await noOverflow(page), `the open menu fits ${view.width} px`);
  await shot('shell-menu');

  // the second company, made once by the administrator
  await page.goto(base + '/Settings/Companies', { waitUntil: 'networkidle' });
  if (!(await page.textContent('main'))?.includes(studio)) {
    await page.goto(base + '/Settings/Companies/Edit', { waitUntil: 'networkidle' });
    await page.fill('input[name="Name"]', studio);
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main form .mat-btn-row button[type="submit"]:not([formaction])')]);
    check((await page.textContent('main'))?.includes(studio) === true, `the company ${studio} is there`);
  }

  // switch to it: the switcher under the logo, a form button per company, then "Today"
  await switchTo(page, base, view, studio);
  check(new URL(page.url()).pathname === '/', `switching ends on "Heute" (${page.url()})`);
  check((await page.textContent('.mat-switcher__name'))?.includes('Studio') === true, `the switcher shows ${studio}`);
  await openMenu(page, view);
  await page.click('#company-switch');
  await page.waitForSelector('#company-menu', { state: 'visible' });
  check(await page.getAttribute(`#company-menu button:has-text("${studio}")`, 'aria-checked') === 'true', 'the current company is checked');
  check(await noOverflow(page), `the switcher fits ${view.width} px`);
  await shot('shell-switch');
  await page.keyboard.press('Escape');

  // and back, so Klangwerk is the company of the flows after this one (and its last one used)
  await switchTo(page, base, view, 'Klangwerk HiFi GmbH');
  check((await page.textContent('.mat-switcher__name'))?.includes('Klangwerk HiFi') === true, 'back in Klangwerk HiFi GmbH');

  // "New": the main action in the header bar opens the entries the person may use
  await page.goto(base + '/', { waitUntil: 'networkidle' });
  await page.click('#new-button');
  await page.waitForSelector('#new-menu', { state: 'visible' });
  check(await page.isVisible('#new-menu a[href="/sample/Edit"]'), '"Neu" offers a new note');
  check(await inView(page, '#new-menu'), `the menu "Neu" is inside the window at ${view.width} px`);
  check(await noOverflow(page), `"Neu" fits ${view.width} px`);
  await shot('shell-new');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#new-menu a[href="/sample/Edit"]')]);
  check(new URL(page.url()).pathname === '/sample/Edit', `"Neue Notiz" opens its page (${page.url()})`);

  // Lena signs out through the account block, in a browser of her own
  const browser = page.context().browser();
  const her = await browser.newContext({ viewport: { width: view.width, height: view.height }, isMobile: view.isMobile, hasTouch: view.isMobile, locale: 'de-DE', colorScheme: view.colorScheme });
  const lenaPage = await her.newPage();
  try {
    await lenaPage.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
    await lenaPage.fill('#login-form input[name="Email"]', lena.email);
    await lenaPage.fill('#login-form input[name="Password"]', lena.password);
    await Promise.all([lenaPage.waitForNavigation({ waitUntil: 'networkidle' }), lenaPage.click('#login-form button[type="submit"]')]);
    check(!new URL(lenaPage.url()).pathname.startsWith('/Account/Login'), `Lena Brandt signs in (${lenaPage.url()})`);

    await lenaPage.goto(base + '/', { waitUntil: 'networkidle' });
    await openMenu(lenaPage, view);
    check(!(await lenaPage.isVisible('.mat-nav__item[href="/Settings/Connections"]')), 'Lena sees no connections (administrators only)');
    check((await lenaPage.textContent('.mat-user__role'))?.includes('Mitarbeit') === true, 'Lena\'s role is under her name');
    check(await lenaPage.locator('.mat-nav__switch').count() === 0, 'one company: no switcher for Lena');
    check(await inView(lenaPage, '#user-button'), `Lena reaches the account block at ${view.width} px`);
    await lenaPage.click('#user-button');
    await lenaPage.waitForSelector('#user-menu', { state: 'visible' });
    check(await inView(lenaPage, '#shell-logout button'), '"Abmelden" is inside the window');
    check(await noOverflow(lenaPage), `the account menu fits ${view.width} px`);
    await Promise.all([lenaPage.waitForNavigation({ waitUntil: 'networkidle' }), lenaPage.click('#shell-logout button[type="submit"]')]);
    check(new URL(lenaPage.url()).pathname === '/Account/Login', `signing out ends on the sign-in (${lenaPage.url()})`);
  } finally {
    await her.close();
  }
}
