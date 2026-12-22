// The pages of the sign-in through MatIdentity (C-02) as far as they show without one: "Kein Zugang" with its way to the local form, and the
// sign-in with the message of a failed sign-in at MatIdentity, of an address MatIdentity has not confirmed and of an expired link. They fit the
// view and can be used in it. A browser of its own (nobody signed in): a signed-in browser would leave the sign-in at once.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'identity-denied-phone', path: '/Account/AccessDenied', width: 390 },
];

const signIns = [
  ['/Account/Login?local=1&ssoError=1', '#login-sso-error'],
  ['/Account/Login?local=1&ssoError=1&unverified=1', '#login-unverified'],
  ['/Account/Login?local=1&link=1', '#login-link-expired'],
];

export default async function identity({ page, base, view, check, shot, noOverflow, look }) {
  const context = await page.context().browser().newContext({ viewport: page.viewportSize(), colorScheme: view.colorScheme, locale: 'de-DE' });
  const anonymous = await context.newPage();
  try {
    // "Kein Zugang": one sentence and the way to the local form
    const denied = await anonymous.goto(base + '/Account/AccessDenied', { waitUntil: 'networkidle' });
    check(denied?.status() === 200, `/Account/AccessDenied answers 200 (${denied?.status()})`);
    check(await anonymous.isVisible('#access-denied'), '"Kein Zugang" shows its card');
    check(await noOverflow(anonymous), `"Kein Zugang" fits ${view.width} px`);
    check((await look(anonymous)) === 'airy', '"Kein Zugang" has data-look="airy"');
    await Promise.all([anonymous.waitForNavigation({ waitUntil: 'networkidle' }), anonymous.click('#access-denied-local')]);
    const local = new URL(anonymous.url());
    check(local.pathname === '/Account/Login' && local.searchParams.get('local') === '1', `"Kein Zugang" leads to the local form (${anonymous.url()})`);
    check(await anonymous.isVisible('#login-form input[name="Email"]'), 'the local form asks for the e-mail');

    for (const [path, message] of signIns) {
      const response = await anonymous.goto(base + path, { waitUntil: 'networkidle' });
      check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
      check(await anonymous.isVisible(message), `${path} shows ${message}`);
      check(await anonymous.isVisible('#login-form button[type="submit"]'), `${path} keeps the local form`);
      check(await noOverflow(anonymous), `${path} fits ${view.width} px`);
    }
  } finally {
    await context.close();
  }

  // the picture comes from the main page, which is signed in: "Kein Zugang" is open to everybody
  await page.goto(base + '/Account/AccessDenied', { waitUntil: 'networkidle' });
  await shot('identity-denied');
}
