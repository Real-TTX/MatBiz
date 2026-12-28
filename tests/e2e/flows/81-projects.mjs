// Projects and hours (E-05): a project with a budget, a milestone that is reached, hours by hand with a refusal first, the stopwatch, the hours changed on their own page, the preview and
// the draft of the invoice, the second click that finds it, the draft that goes and gives the hours free; the list with its views, the hours of everybody, the tab of the contact.
// In 1360 px and in 390 px, side by side on one database: each run makes a project of its own. A person has one stopwatch, so only the wide run uses it.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'projects', path: '/projects', width: 1360 },
  { name: 'projects-phone', path: '/projects', width: 390 },
  { name: 'project-times', path: '/projects/Times', width: 1360 },
];

const list = '/projects';

export default async function projects({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${path}: nothing is typed inside a table`);
  };
  const pick = async (name, value) => {
    await page.locator('.mat-field', { has: page.locator(`[name="${name}"]`) }).locator('.mat-picker__trigger').click();
    await page.locator(`.mat-picker__option[data-value="${value}"]:visible`).first().click();
  };
  const picture = async name => {
    await calm(page);
    await shot(name);
  };
  const confirm = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  };

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="projects"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="projects"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'the projects are on');

  // the list with the demo
  await open(list);
  check((await look(page)) === 'airy', `${list} has data-look="airy"`);
  check(await page.locator('[data-projects] tbody tr').count() >= 3, 'the demo has projects');
  check(await page.locator('[data-budget="hours"]').count() >= 1, 'a budget is a meter');
  await picture('projects');

  // a new one for a customer
  const contacts = await (await page.request.get(`${base}/contacts?handler=Pick&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  const name = `Dachterrasse ${view.width}-${Date.now().toString(36)}`;
  await open(`${list}/Edit?contact=${contact}`);
  await page.fill('[name="Name"]', name);
  await page.fill('[name="BudgetHours"]', '4');
  await page.fill('[name="HourlyRate"]', '90');
  await picture('projects-new');
  await go('#project-form button[type="submit"].mat-btn--primary');
  check(new URL(page.url()).pathname === `${list}/Details`, `the project opens (${page.url()})`);
  const id = new URL(page.url()).searchParams.get('id');
  const details = `${list}/Details?id=${id}`;

  // a milestone, reached
  await open(`${details}&tab=milestones`);
  await page.fill('#milestone-form [name="Name"]', 'Abnahme');
  await go('#milestone-form button[type="submit"]');
  check(await page.locator('[data-milestone="open"]').count() === 1, 'the milestone is open');
  await go('[data-milestone-toggle]');
  check(await page.locator('[data-milestone="done"]').count() === 1, 'the milestone is reached');
  check(await noOverflow(page), `the milestones fit ${view.width} px`);
  await picture('projects-milestones');

  // hours by hand: the page refuses a tenth at its field and posts nothing (what the server says to it is in ProjectPagesTests), then 1.5
  await open(`${list}/Times`);
  await pick('ProjectId', id);
  await page.fill('#time-form [name="Hours"]', '1.3');
  await page.fill('#time-form [name="Description"]', 'Lautsprecher ausgerichtet');
  await page.click('[data-time-book]');
  check((await text('#Hours-error')) !== '', 'a tenth of an hour is refused at its field');
  await page.fill('#time-form [name="Hours"]', '1.5');
  await go('[data-time-book]');
  check((await text('[data-week]')).includes(name), 'the week shows the hours');
  check(await noOverflow(page), `the week fits ${view.width} px`);
  await picture('projects-times');

  // the sum of a day stands over its hours, and the buttons stand under the fields
  const box = async selector => page.locator(selector).first().boundingBox();
  const right = b => b.x + b.width;
  const [sum, own] = [await box('[data-day-hours]'), await box('[data-week] [data-time] .mat-item__end')];
  check(Math.abs(right(sum) - right(own)) < 2, `the sum of a day is in line with its hours (${right(sum)}, ${right(own)})`);
  check(Math.abs((await box('[data-time-book]')).x - (await box('#time-form [name="Description"]')).x) < 2, 'the button stands at the left under the fields');
  const corner = await page.locator('[data-week] .mat-itemlist').evaluate(list => Number.parseFloat(getComputedStyle(list).borderBottomLeftRadius));
  check(corner > 0, `the list ends with the round corners of its card (${corner})`);
  await calm(page);
  await page.locator('[data-week]').evaluate(card => card.scrollIntoView({ block: 'center' }));
  await shot('projects-week');
  if (await page.locator('[data-timer-start]').count() === 1) {
    const [book, start] = [await box('[data-time-book]'), await box('[data-timer-start]')];
    check(start.x - right(book) >= 6 || start.y - book.y - book.height >= 6, 'the two buttons do not touch');
  }

  // the stopwatch starts without hours; a click is a quarter of an hour
  let hours = 1.5;
  if (view.width > 700) {
    await pick('ProjectId', id);
    await page.fill('#time-form [name="Description"]', 'Abstimmung vor Ort');
    await go('[data-timer-start]');
    check(await page.locator('[data-timer="running"]').count() === 1, 'the stopwatch runs');
    check(await page.locator('[data-timer-start]').count() === 0, 'a second one cannot start');
    await picture('projects-timer');
    const size = page.viewportSize();
    await page.setViewportSize({ width: 390, height: 844 });
    check(await noOverflow(page), 'the stopwatch fits 390 px');
    await picture('projects-timer-narrow');
    await page.setViewportSize(size);
    await go('[data-timer-stop]');
    check(await page.locator('[data-timer]').count() === 0, 'the stopwatch stopped');
    hours += 0.25;
  }

  // the budget: hours booked on the page of the project
  await open(details);
  await go('[data-time-new]');
  await page.fill('#time-form [name="Hours"]', '3');
  await page.fill('#time-form [name="Description"]', 'Kabel gezogen');
  check(await noOverflow(page), `the form of hours fits ${view.width} px`);
  await picture('projects-time-new');
  await go('#time-form button[type="submit"].mat-btn--primary');
  hours += 3;
  check(new URL(page.url()).searchParams.get('tab') === 'times', `back to the hours of the project (${page.url()})`);
  check(await page.locator('[data-time="Open"]').count() === (view.width > 700 ? 3 : 2), 'the hours are open');
  await picture('projects-details-times');
  await open(details);
  check(Number(await page.getAttribute('[data-budget="hours"]', 'data-percent')) === Math.floor(hours * 25), 'the budget counts them');
  check((await text('[data-fact="value"]')).startsWith(`${(hours * 90).toFixed(2).replace('.', ',')}`), `they are worth ${hours * 90} (${await text('[data-fact="value"]')})`);
  await picture('projects-details');

  // an entry changes on its own page
  await open(`${details}&tab=times`);
  await go('[data-project-times] tbody a');
  await page.fill('#time-form [name="Description"]', 'Kabel gezogen und beschriftet');
  await go('#time-form button[type="submit"].mat-btn--primary');
  check((await text('[data-project-times]')).includes('beschriftet'), 'the entry is changed');

  // the billing: a look first, then the draft
  await open(`${details}&tab=billing`);
  await picture('projects-billing');
  await go('[data-project-bill]');
  check(await noOverflow(page), `the preview fits ${view.width} px`);
  check((await text('[data-fact="bill-amount"]')).startsWith(`${(hours * 90).toFixed(2).replace('.', ',')}`), 'the preview has the amount');
  await picture('projects-bill');

  // days typed and no new preview: the page shows it first and makes nothing
  await page.fill('#bill-form [name="To"]', '2020-01-31');
  await go('#bill-form button.mat-btn--primary');
  check(new URL(page.url()).pathname === `${list}/Bill` && await page.locator('[data-bill-lines="0"]').count() === 1, 'other days are shown before they are billed');
  await page.fill('#bill-form [name="To"]', '');
  await pick('Grouping', 'PerEntry');
  await go('#bill-form [data-bill-preview]');
  check(new URL(page.url()).searchParams.get('grouping') === 'PerEntry' && !page.url().includes('Token'), `the preview is an address (${page.url()})`);
  check(await page.locator('[data-bill-lines]').getAttribute('data-bill-lines') === (view.width > 700 ? '3' : '2'), 'a line per entry');
  await pick('Grouping', 'PerPerson');
  await go('#bill-form button.mat-btn--primary');
  check(await page.locator('[data-bill-changed]').count() === 1, 'the page says that the lines are others now');
  await picture('projects-bill-changed');
  await go('#bill-form button.mat-btn--primary');
  check(new URL(page.url()).pathname === '/invoicing/Invoices/Details', `the draft opens (${page.url()})`);
  check((await text('body')).includes('Arbeitszeit'), 'the draft names the work');
  const invoice = page.url();
  await picture('projects-invoice');

  // asked again: the same draft
  await open(`${list}/Bill?id=${id}`);
  check(await page.locator('[data-bill-draft]').count() === 1 && await page.locator('#bill-form button.mat-btn--primary').count() === 0, 'there is one draft at a time');
  await picture('projects-bill-again');
  await open(`${details}&tab=billing`);
  check(await page.locator('[data-run="Drafted"]').count() === 1, 'the run stands beside its invoice');
  await picture('projects-billing-draft');

  // the draft goes, and the hours are free: the next bill says so even before the news of it arrived
  const draft = new URL(invoice).searchParams.get('id');
  await page.goto(`${base}/invoicing/Invoices/Edit?id=${draft}`, { waitUntil: 'networkidle' });
  await confirm('main button[formaction*="handler=Delete"]');
  await open(`${list}/Bill?id=${id}`);
  check(await page.locator('[data-bill-draft]').count() === 0 && await page.locator('#bill-form button.mat-btn--primary').count() === 1, 'a deleted draft holds nothing');
  await go('#bill-form button.mat-btn--primary');
  check(new URL(page.url()).pathname === '/invoicing/Invoices/Details' && page.url() !== invoice, 'a new draft has the hours');

  // its invoice is cancelled and written anew by hand: the project asks before it bills the same hours once more
  await confirm('form[data-action="issue"] button[data-confirm]');
  const issued = new URL(page.url()).searchParams.get('id');
  await page.fill('#reason-cancel', 'Falscher Monat');
  await confirm('form[data-action="cancel"] button[data-confirm]');
  await open(`${list}/Bill?id=${id}`);
  check(await page.locator('[data-bill-other]').count() === 0, 'a cancelled invoice alone asks nothing');
  await page.goto(`${base}/invoicing/Invoices/Edit?copyOf=${issued}`, { waitUntil: 'networkidle' });
  await go('#doc-form button[type="submit"].mat-btn--primary');
  const copy = new URL(page.url()).searchParams.get('id');
  await open(`${list}/Bill?id=${id}`);
  check((await text('[data-bill-other]')).includes('nennt dieses Projekt schon'), 'the page names the copy');
  check(await page.locator('[data-bill-again][data-confirm]').count() === 1, 'billing all the same is asked about');
  await picture('projects-bill-other');
  await page.goto(`${base}/invoicing/Invoices/Edit?id=${copy}`, { waitUntil: 'networkidle' });
  await confirm('main button[formaction*="handler=Delete"]');
  await open(`${list}/Bill?id=${id}`);
  check(await page.locator('[data-bill-other]').count() === 0 && await page.locator('#bill-form button.mat-btn--primary').count() === 1, 'without the copy nobody is asked');

  // the hours of everybody, the views of the list, the tab of the contact
  await open(`${list}/Times/All?project=${id}`);
  check(await page.locator('[data-times] tbody tr').count() === (view.width > 700 ? 3 : 2), 'the hours of the project');
  await picture('projects-times-all');
  await open(`${list}?budget=over`);
  check((await text('[data-projects]')).includes(name), 'the project is over its budget');
  await open(`${list}/Contact?id=${contact}`);
  check((await text('[data-projects-contact]')).includes(name), 'the contact shows it');
  await picture('projects-contact');
  await open(`${list}/Edit?id=${id}`);
  await picture('projects-edit');
}

/** Top of the page and of every box around it, no caret, no toast over it (for a picture). */
async function calm(page) {
  await page.evaluate(() => {
    for (let box = document.querySelector('h1'); box; box = box.parentElement) {
      box.scrollTop = 0;
    }

    window.scrollTo(0, 0);
    document.activeElement?.blur();
    document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
  });
}
