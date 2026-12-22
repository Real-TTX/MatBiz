// The backup (K-19): a target in the data folder (backups) is added and checked, a plan is added and run by hand, the backup shows on the
// overview and at the target on the page of the restore. The pages fit the view. No restore here: it would sign everybody out.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'backup-overview', path: '/Settings/Backup', width: 1360 },
  { name: 'backup-plan', path: '/Settings/Backup/Plans', width: 1360 },
  { name: 'backup-restore-phone', path: '/Settings/Backup/Restore', width: 390 },
];

const pages = [
  '/Settings/Backup', '/Settings/Backup/Targets', '/Settings/Backup/Targets/Edit', '/Settings/Backup/Plans', '/Settings/Backup/Plans/Edit',
  '/Settings/Backup/Restore',
];

/** Sets a select of the form: the toolkit's picker posts its input (.mat-picker__input), the panel only fills it. */
async function choose(page, selector, value) {
  await page.evaluate(([s, v]) => {
    const select = document.querySelector(s);
    select.value = v;
    select.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

async function submit(page, selector) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
}

export default async function backup({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of pages) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // a target: the folder backups in the data folder, saved and checked in one go
  const target = `Datenordner ${view.name}`;
  await page.goto(base + '/Settings/Backup/Targets/Edit', { waitUntil: 'networkidle' });
  await page.fill('#target-form input[name="Name"]', target);
  await choose(page, '#target-form input[name="Kind"]', 'Local');
  await submit(page, '#target-check-button');
  check(await page.locator('#target-check.mat-alert--success').count() === 1, `the check of the target succeeds (${await page.locator('#target-check').textContent().catch(() => 'no answer')})`);
  check(await noOverflow(page), `the checked target fits ${view.width} px`);

  // a plan on it (the id of the target from the link of the list)
  await page.goto(base + '/Settings/Backup/Targets', { waitUntil: 'networkidle' });
  const href = await page.locator('a[href*="/Settings/Backup/Targets/Edit?id="]', { hasText: target }).getAttribute('href');
  const option = new URL(href, base).searchParams.get('id');
  await page.goto(base + '/Settings/Backup/Plans/Edit', { waitUntil: 'networkidle' });
  await page.fill('#plan-form input[name="Name"]', `Nachts ${view.name}`);
  await choose(page, '#plan-form input[name="TargetId"]', option);
  check(await page.locator('#plan-confidential').count() === 1, 'the plan says that a backup without a password is confidential');
  await submit(page, '#plan-form button[type="submit"]:not([formnovalidate])');
  check(new URL(page.url()).pathname === '/Settings/Backup/Plans', `saving the plan leads to the plans (${page.url()})`);
  await shot('backup-plan');

  // "Jetzt sichern" on the overview
  await page.goto(base + '/Settings/Backup', { waitUntil: 'networkidle' });
  await submit(page, `#backup-plans tr:has-text("Nachts ${view.name}") button[type="submit"]`);
  check(await page.locator('#backup-runs .mat-pill--ok').count() > 0, 'the run shows as succeeded');
  check(await noOverflow(page), `the overview fits ${view.width} px`);
  await shot('backup-overview');

  // the backup is at the target on the page of the restore
  await page.goto(base + '/Settings/Backup/Restore', { waitUntil: 'networkidle' });
  await choose(page, '#restore-target', option);
  await submit(page, '#restore-targets form[method="get"] button[type="submit"]');
  check(await page.locator('#restore-targets tbody tr').count() > 0, 'the backup is listed at its target');
  check(await noOverflow(page), `the restore fits ${view.width} px`);
  await shot('backup-restore');
}
