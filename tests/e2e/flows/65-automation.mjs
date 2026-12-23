// Automation (E-14): switch the module on (an extension), make the rule "Neuer Kunde: Begrüßungsanruf" from its template, look at its dry run,
// save it, make a customer, and within seconds the app's own dispatcher has put the task under "Aufgaben" and the run in the protocol. Without
// the module "Kontakte" the flow takes a note of the sample module instead. Every page fits the view, the form at 390 px too. The rule and the
// record carry the view's name, so the desktop and the phone run side by side on one database. Conditions, retries, webhooks, the brake and
// the API are checked by the server tests (MatBiz.Tests.Rules).

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'automation', path: '/automation', width: 1360 },
  { name: 'automation-edit', path: '/automation/Edit?template=welcome', width: 1360 },
  { name: 'automation-edit-phone', path: '/automation/Edit?template=welcome', width: 390 },
];

/** Clicks and waits for the page it leads to. */
async function go(page, selector) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.locator(selector).first().click()]);
}

/** Sets a choice (a native select or a MatUi picker) and tells the page it changed. */
async function choose(page, name, value) {
  await page.evaluate(([n, v]) => {
    const input = document.querySelector(`main [name="${n}"]`);
    const wrapper = input?.closest('[data-picker]');
    if (wrapper && window.MatUi?.picker?.set) {
      window.MatUi.picker.set(wrapper, v);
    } else if (input) {
      input.value = v;
    }
    input?.dispatchEvent(new Event('change', { bubbles: true }));
  }, [name, value]);
}

export default async function automation({ page, base, view, check, shot, noOverflow, look }) {
  // the module is an extension: switch it on (the other view may have done it already)
  await page.goto(base + '/Settings/Modules', { waitUntil: 'networkidle' });
  const toggle = page.locator('main form[data-module="automation"] input[type="checkbox"]');
  check(await toggle.count() === 1, '/Settings/Modules offers the automation');
  if (!(await toggle.isChecked())) {
    await go(page, 'main form[data-module="automation"] .mat-switch');
  }
  check(await page.locator('main form[data-module="automation"] input[type="checkbox"]').isChecked(), 'the automation is on');

  for (const path of ['/automation', '/automation/Edit', '/automation/Runs']) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check((await look(page)) === 'airy', `${path} has data-look="airy"`);
  }

  // the rule from its template (with the contacts), or by hand on the notes of the sample module
  await page.goto(base + '/automation/Edit', { waitUntil: 'networkidle' });
  const withContacts = await page.locator('main #rule-templates a[data-template="welcome"]').count() === 1;
  const name = `Begr\u00fc\u00dfungsanruf ${view.name}`;
  const record = `Klangfreund ${view.name} ${Date.now().toString(36)}`;
  if (withContacts) {
    check(await lines(page, 'main #rule-templates .mat-card__body > div') === 0, 'the templates have no line above their buttons');
    await go(page, 'main #rule-templates a[data-template="welcome"]');
    check(await page.inputValue('main input[name="Name"]') === 'Neuer Kunde: Begr\u00fc\u00dfungsanruf', 'the template fills the name');
    check(await page.inputValue('main input[name="A0.todo.title"]') === 'Begr\u00fc\u00dfungsanruf bei {name} ({number})', 'the template fills the point');
    // only the customers of this view: the other view's rule leaves them alone
    await choose(page, 'C1.Field@contacts.contact.created', 'name');
    await choose(page, 'C1.Operator', 'Contains');
    await page.fill('main input[name="C1.Value"]', view.name);
  } else {
    await choose(page, 'EventType', 'sample.note.saved');
    await choose(page, 'C0.Field@sample.note.saved', 'title');
    await choose(page, 'C0.Operator', 'Contains');
    await page.fill('main input[name="C0.Value"]', view.name);
    await choose(page, 'A0.Id', 'todo');
    await page.fill('main input[name="A0.todo.title"]', 'Begr\u00fc\u00dfungsanruf bei {title}');
  }
  await page.fill('main input[name="Name"]', name);
  check(await page.locator('main [data-action="todo"]:not([hidden])').count() === 1, 'the fields of the action "todo" show');
  check(await noOverflow(page), `the form fits ${view.width} px`);
  await shot('automation-edit-filled');

  // the dry run works it out against the sample and saves nothing
  await go(page, 'main #rule-dry-run');
  check(await page.locator('main #dry-run').count() === 1, 'the dry run shows its result');
  const result = await page.locator('main #dry-run').boundingBox();
  check(result !== null && result.y < (page.viewportSize()?.height ?? 0), 'the result of the dry run is in sight');
  check((await page.textContent('main #dry-steps'))?.includes('Begr\u00fc\u00dfungsanruf') === true, 'the dry run names the point it would make');
  check(await noOverflow(page), `the dry run fits ${view.width} px`);
  await shot('automation-dry-run');

  // save it
  await go(page, 'main #rule-form button[type="submit"]:not([formaction])');
  check(new URL(page.url()).pathname === '/automation', `saving leads to the list (${page.url()})`);
  check((await page.textContent('main #rules'))?.includes(name) === true, 'the list shows the rule');
  check(await noOverflow(page), `the list of rules fits ${view.width} px`);
  check(await lines(page, 'main #rules td form') === 0, 'the buttons of the rows have no line above them');
  await shot('automation-list');

  // the event: a new customer (or a note)
  if (withContacts) {
    await page.goto(base + '/contacts/Edit', { waitUntil: 'networkidle' });
    await page.fill('main input[name="Name"]', record);
    await go(page, 'main form button[type="submit"]:not([formaction])');
    check(new URL(page.url()).pathname === '/contacts/Details', `the customer is saved (${page.url()})`);
  } else {
    await page.goto(base + '/sample/Edit', { waitUntil: 'networkidle' });
    await page.fill('main input[name="Title"]', `${record} ${view.name}`);
    await go(page, 'main form.mat-form button[type="submit"]');
  }

  // within seconds the point is under "Aufgaben"
  let row = page.locator('main #todo-list tr', { hasText: record });
  for (let i = 0; i < 20 && (await row.count()) === 0; i++) {
    await page.waitForTimeout(1000);
    await page.goto(base + '/Todos', { waitUntil: 'networkidle' });
    row = page.locator('main #todo-list tr', { hasText: record });
  }
  check(await row.count() === 1, `the point about "${record}" is under "Aufgaben"`);
  check((await row.first().textContent())?.includes('Begr\u00fc\u00dfungsanruf bei') === true, 'its title comes from the template');

  // and the run is in the protocol
  await page.goto(base + '/automation/Runs', { waitUntil: 'networkidle' });
  check(await page.locator('main #runs tr[data-run-status="Done"]', { hasText: name }).count() >= 1, 'the protocol shows the run as done');
  check(await noOverflow(page), `the protocol fits ${view.width} px`);
  check((await page.textContent('main #runs'))?.includes('Kontakte: ') === withContacts, 'the protocol names the event in words');
  await shot('automation-runs');
  await go(page, 'main #runs tr[data-run-status="Done"] a');
  check(await page.locator('main #run #run-steps [data-step]').count() >= 1, 'a run shows its steps');
  check((await page.textContent('main #run'))?.includes('automation.rule:') === false, 'a run shows no key');
  check(await noOverflow(page), `a run fits ${view.width} px`);
  await shot('automation-run');

  await page.goto(base + '/automation', { waitUntil: 'networkidle' });
  const runs = await page.locator('main #rules tr', { hasText: name }).locator('[data-rule-runs]').getAttribute('data-rule-runs');
  check(runs === '1', `the rule ran once (${runs})`);
}

/** How many of the elements of `selector` draw a line above them (the bar of a form's buttons where it does not belong). */
function lines(page, selector) {
  return page.$$eval(selector, elements => elements.filter(e => getComputedStyle(e).borderTopWidth !== '0px').length);
}
