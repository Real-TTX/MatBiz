// The account (K-03): sign in as the test account, change the name in "Mein Konto", sign out, and the protected page leads to the sign-in
// again; the pages of the account and the administration of accounts fit the view. `before` signs in once before the pictures (shots.mjs)
// and before every view of run.mjs, so the flows of the modules work as a signed-in person.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'account-profile', path: '/Account/Profile', width: 1360 },
  { name: 'account-security', path: '/Account/Security', width: 1360 },
  { name: 'account-users', path: '/Settings/Users', width: 1360 },
  { name: 'account-profile-phone', path: '/Account/Profile', width: 390 },
];

/** Signs in with the test account (MATBIZ_E2E_EMAIL / MATBIZ_E2E_PASSWORD); nothing when the browser is signed in already. */
export async function before({ page, base, account }) {
  await page.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
  if (!new URL(page.url()).pathname.startsWith('/Account/Login')) {
    return;
  }

  await page.fill('#login-form input[name="Email"]', account.email);
  await page.fill('#login-form input[name="Password"]', account.password);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#login-form button[type="submit"]')]);
  if (new URL(page.url()).pathname.startsWith('/Account/Login')) {
    throw new Error(`the sign-in of ${account.email} failed`);
  }
}

const pages = ['/Account/Profile', '/Account/Security', '/Settings/Users', '/Settings/Users/Edit', '/Settings/Security'];

export default async function account({ page, base, view, check, shot, noOverflow, look, account: who }) {
  await before({ page, base, account: who });

  for (const path of pages) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // the name in "Mein Konto"
  const name = `Test Admin ${view.name}`;
  await page.goto(base + '/Account/Profile', { waitUntil: 'networkidle' });
  await page.fill('#profile-form input[name="Name"]', name);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#profile-form button[type="submit"]')]);
  check(new URL(page.url()).pathname === '/Account/Profile', `saving the profile comes back to it (${page.url()})`);
  check(await page.inputValue('#profile-form input[name="Name"]') === name, `the profile shows the new name ${name}`);
  await shot('account-profile');

  // sign out: the protected page leads to the sign-in again
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('#logout-form button[type="submit"]')]);
  check(new URL(page.url()).pathname === '/Account/Login', `signing out ends on the sign-in (${page.url()})`);
  const again = await page.goto(base + '/Account/Profile', { waitUntil: 'networkidle' });
  const url = new URL(page.url());
  check(again?.status() === 200 && url.pathname === '/Account/Login' && url.searchParams.get('returnUrl') === '/Account/Profile',
    `the protected page leads to the sign-in (${page.url()})`);
  check(await noOverflow(page), `the sign-in fits ${view.width} px`);
  check((await look(page)) === 'airy', 'the sign-in has data-look="airy"');
  await shot('account-login');

  // signed in again, for the flows after this one
  await before({ page, base, account: who });
  check(!new URL(page.url()).pathname.startsWith('/Account/Login'), 'signed in again');
}
