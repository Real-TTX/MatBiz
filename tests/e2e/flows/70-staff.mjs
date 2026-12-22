// The module "Personal" (E-13): the pages of the staff fit the view; the administrator links Lena Brandt (RoleDemo, role "Mitarbeit") to an
// employee, Lena signs in in a browser of her own, clocks in and out on "Meine Zeit" and asks for three days of vacation; the administrator
// (Jonas Petersen of the demo) approves it under "Abwesenheiten", and the year overview counts the days as taken. The calendar has every day of the
// month on the screen in both views, loads the month a person turns to, opens a day as a list and an absence as its page. Lena's pages are used at
// the width of the view, 390 px too. The desktop and the phone run one after the other on one database: the second view finds Lena an employee
// already and asks for another week.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'staff-mytime', path: '/staff', width: 1360 },
  { name: 'staff-employees', path: '/staff/Employees', width: 1360 },
  { name: 'staff-absences', path: '/staff/Absences', width: 1360 },
  { name: 'staff-calendar', path: '/staff/Absences?view=calendar', width: 1360 },
  { name: 'staff-mytime-phone', path: '/staff', width: 390 },
  { name: 'staff-calendar-phone', path: '/staff/Absences?view=calendar', width: 390 },
];

/** Lena Brandt of the demo. */
const lena = { email: 'lena.brandt@klangwerk.example', password: process.env.MATBIZ_E2E_PASSWORD || 'Start12345', name: 'Lena Brandt' };

const pages = ['/staff', '/staff/Employees', '/staff/Employees/Edit', '/staff/Absences', '/staff/Absences?view=calendar', '/staff/Absences?view=year', '/staff/Absences/Edit', '/staff/Holidays'];

/** Clicks and waits for the page it leads to. */
async function go(page, selector) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator(selector).first().click()]);
}

/** Sets a choice (a native select or a MatUi picker). */
async function choose(page, name, value) {
  await page.evaluate(([n, v]) => {
    const input = document.querySelector(`main [name="${n}"]`);
    const wrapper = input?.closest('[data-picker]');
    if (wrapper && window.MatUi?.picker?.set) {
      window.MatUi.picker.set(wrapper, v);
    } else if (input) {
      input.value = v;
      input.dispatchEvent(new Event('change', { bubbles: true }));
    }
  }, [name, value]);
}

/** A day as yyyy-mm-dd. */
function iso(day) {
  return `${day.getFullYear()}-${String(day.getMonth() + 1).padStart(2, '0')}-${String(day.getDate()).padStart(2, '0')}`;
}

/** The figure "taken" of an employee in the year overview of `year` (null when the row is missing). */
async function taken(page, base, year, name) {
  await page.goto(`${base}/staff/Absences?view=year&year=${year}`, { waitUntil: 'networkidle' });
  const row = page.locator('main #staff-years tr[data-employee]', { hasText: name });
  if ((await row.count()) === 0) {
    return null;
  }

  return Number((await row.locator('[data-fact="taken"]').textContent()).trim().replace(',', '.'));
}

export default async function staff({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of pages) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  await page.goto(base + '/staff/Employees', { waitUntil: 'networkidle' });
  check((await page.textContent('main #staff-employees'))?.includes('Petersen') === true, 'the demo employees of Klangwerk are listed');
  check(await page.locator('.mat-nav__item[href="/staff"]').count() > 0, 'the menu has "Meine Zeit"');

  // the administrator links Lena's account to a new employee (the second view finds her already)
  if (!(await page.textContent('main #staff-employees'))?.includes('Brandt')) {
    await go(page, 'main #staff-employee-new, #staff-employee-new');
    check(new URL(page.url()).pathname === '/staff/Employees/Edit', `"Anlegen" opens the form (${page.url()})`);
    await page.fill('main input[name="FirstName"]', 'Lena');
    await page.fill('main input[name="LastName"]', 'Brandt');
    await page.fill('main input[name="Position"]', 'Verkauf');
    const person = await page.evaluate(name => {
      // a native select or the options of a MatUi picker (data-value)
      const wrapper = document.querySelector('main [name="Person"]')?.closest('[data-picker]') ?? document.querySelector('main [name="Person"]')?.parentElement;
      const options = [...(wrapper?.querySelectorAll('option, [data-value]') ?? [])];
      const found = options.find(o => o.textContent.includes(name));
      return found ? (found.getAttribute('data-value') ?? found.value ?? null) : null;
    }, lena.name);
    check(person !== null, 'Lena\'s account can be chosen');
    await choose(page, 'Person', person);
    await shot('staff-employee-filled');
    await go(page, 'main #staff-employee-form button[type="submit"]:not([formaction])');
    check(new URL(page.url()).pathname === '/staff/Employees/Details', `saving opens the page of the employee (${page.url()})`);
    check((await page.textContent('main [data-fact="account"]'))?.includes('Lena') === true, 'the employee carries Lena\'s account');
    check(/M-\d{4}/.test(await page.textContent('main [data-fact="number"]')), 'the employee has a personnel number');
  }

  // Lena signs in in a browser of her own, at the width of the view
  const browser = page.context().browser();
  const her = await browser.newContext({
    viewport: { width: view.width, height: view.height }, locale: 'de-DE', timezoneId: 'Europe/Berlin', isMobile: view.isMobile, hasTouch: view.isMobile, colorScheme: view.colorScheme,
  });
  const lenaPage = await her.newPage();
  let absence = null;
  let first = null;
  let year = null;
  let days = 0;
  try {
    await lenaPage.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
    await lenaPage.fill('#login-form input[name="Email"]', lena.email);
    await lenaPage.fill('#login-form input[name="Password"]', lena.password);
    await Promise.all([lenaPage.waitForNavigation({ waitUntil: 'networkidle' }), lenaPage.click('#login-form button[type="submit"]')]);
    check(!new URL(lenaPage.url()).pathname.startsWith('/Account/Login'), `Lena signs in (${lenaPage.url()})`);

    await lenaPage.goto(base + '/staff', { waitUntil: 'networkidle' });
    check(await noOverflow(lenaPage), `"Meine Zeit" fits ${view.width} px`);
    if (await lenaPage.locator('main [data-clock="in"]').count() > 0) {
      await go(lenaPage, 'main #staff-clock-out button[type="submit"]');
    }

    await go(lenaPage, 'main #staff-clock-in button[type="submit"]');
    check(await lenaPage.locator('main [data-clock="in"]').count() === 1, 'Lena is clocked in');
    check(await noOverflow(lenaPage), `"Meine Zeit" clocked in fits ${view.width} px`);
    await go(lenaPage, 'main #staff-clock-out button[type="submit"]');
    check(await lenaPage.locator('main [data-clock="out"]').count() === 1, 'Lena is clocked out');
    check(await lenaPage.locator('main #staff-week tr[data-session]').count() > 0, 'the week shows her time');

    // three days of vacation, in a week of its own per view (another week when one is taken already)
    for (let attempt = 0; attempt < 6 && absence === null; attempt++) {
      const monday = new Date();
      monday.setDate(monday.getDate() + ((8 - monday.getDay()) % 7 || 7) + 7 * (view.isMobile ? 4 : 2) + 7 * attempt);
      const wednesday = new Date(monday);
      wednesday.setDate(monday.getDate() + 2);
      await lenaPage.goto(base + '/staff/Absences/Edit', { waitUntil: 'networkidle' });
      check(await noOverflow(lenaPage), `the request fits ${view.width} px`);
      await choose(lenaPage, 'Kind', 'Vacation');
      await lenaPage.fill('main input[name="FromDate"]', iso(monday));
      await lenaPage.fill('main input[name="ToDate"]', iso(wednesday));
      await go(lenaPage, 'main #staff-absence-form button[type="submit"]:not([formaction])');
      const url = new URL(lenaPage.url());
      if (url.pathname === '/staff/Absences/Edit' && url.searchParams.get('id')) {
        absence = url.searchParams.get('id');
        first = iso(monday);
        year = monday.getFullYear();
        days = Number((await lenaPage.textContent('main [data-fact="days"]')).trim().replace(',', '.'));
      }
    }

    check(absence !== null, 'Lena asks for vacation');
    check((await lenaPage.textContent('main [data-fact="status"]'))?.includes('Beantragt') === true, 'the request waits');
    check(await lenaPage.locator('main #staff-approve').count() === 0, 'Lena cannot approve her own request');
    check(await noOverflow(lenaPage), `the request fits ${view.width} px`);
    await lenaPage.goto(base + '/staff', { waitUntil: 'networkidle' });
    check(await noOverflow(lenaPage), `"Meine Zeit" with the request fits ${view.width} px`);
    const dates = await lenaPage.textContent(`main #staff-absences tr[data-absence="${absence}"]`);
    check(dates.includes(first.split('-').reverse().join('.')), `the days are written the German way (${dates.replace(/\s+/g, ' ').trim()})`);

    // the administrator approves it; the year overview counts it as taken
    const before = await taken(page, base, year, lena.name) ?? 0;
    await page.goto(base + '/staff/Absences', { waitUntil: 'networkidle' });
    check(await noOverflow(page), `the absences with a request fit ${view.width} px`);
    check(await page.locator(`main #staff-open [data-approve="${absence}"]`).count() === 1, 'the request waits under "Offene Anträge"');
    await shot('staff-absences-open');
    await go(page, `main #staff-open [data-approve="${absence}"]`);
    check(await page.locator(`main #staff-open [data-approve="${absence}"]`).count() === 0, 'the request is decided');
    const after = await taken(page, base, year, lena.name);
    check(after === before + days, `the year counts ${days} more days as taken (${before} -> ${after})`);
    check(await noOverflow(page), `the year overview fits ${view.width} px`);

    // Lena sees it approved
    await lenaPage.goto(base + '/staff', { waitUntil: 'networkidle' });
    check((await lenaPage.textContent(`main #staff-absences tr[data-absence="${absence}"]`))?.includes('Genehmigt') === true, 'Lena sees her vacation approved');
  } finally {
    await her.close();
  }

  // the calendar: turning from the month before loads the month of the vacation, and every day of it is on the screen
  const month = first.slice(0, 7);
  const [y, m] = month.split('-').map(Number);
  const before = iso(new Date(y, m - 2, 1)).slice(0, 7);
  await page.goto(`${base}/staff/Absences?view=calendar&month=${before}`, { waitUntil: 'networkidle' });
  await page.click('#staff-calendar .mat-schedule__next');
  await page.waitForFunction(shown => new URL(location.href).searchParams.get('month') === shown
    && document.querySelector('#staff-calendar .mat-schedule__busy')?.hidden !== false, month);
  await page.waitForLoadState('networkidle');

  // the new month slides in: the days are measured where they come to rest
  await page.evaluate(() => Promise.allSettled(document.getElementById('staff-calendar').getAnimations({ subtree: true }).map(a => a.finished)));
  const shown = await page.evaluate(prefix => [...document.querySelectorAll('#staff-calendar [data-sch-day]')].filter(day => {
    const box = day.getBoundingClientRect();
    return day.getAttribute('data-sch-day').startsWith(prefix) && box.width > 0 && box.left >= 0 && box.right <= window.innerWidth;
  }).length, month);
  check(shown === new Date(y, m, 0).getDate(), `every day of ${month} is on the screen (${shown})`);
  check(await noOverflow(page), `the calendar fits ${view.width} px`);

  // on the phone a day shows its absences below the month; at the desk they stand in the days
  if (view.isMobile) {
    await page.click(`#staff-calendar [data-sch-day="${first}"]`);
  }

  check(await page.locator('#staff-calendar', { hasText: lena.name }).count() === 1, 'the calendar names the one who is away');
  await shot('staff-calendar');
  await page.click(view.isMobile ? `#staff-calendar [data-sch-open="${first}"]` : `#staff-calendar .mat-schedule__daynum[data-sch-day="${first}"]`);
  const entry = page.locator(`#staff-calendar .mat-schedule__list a[href*="${absence}"]`).first();
  await entry.waitFor();
  check(await noOverflow(page), `the list of the calendar fits ${view.width} px`);
  await shot('staff-calendar-list');
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), entry.click()]);
  check(new URL(page.url()).searchParams.get('id') === absence, `an entry opens the absence (${page.url()})`);
}
