// The tasks in MatDo (C-08) with a small MatDo inside this process (127.0.0.1, a free port): an address, the code, "Erlauben" in the fake, then "Verbunden"; a point of
// "Aufgaben" becomes a task with day and link, ticked off here it is ticked off there; another project; a key that is refused says "Neu verbinden". In 1360 px and in
// 390 px; at the end MatDo is disconnected again, so no other flow meets it. Lena Brandt gets the right for it for as long as the flow runs: she sees who connects, never the
// code, and no way to another project.
import http from 'node:http';
import { newContext, shot as shotOf } from '../lib.mjs';

const connection = '/Settings/Connections/MatDo';

/** Lena Brandt of the demo (RoleDemo): a member of Klangwerk with the role "Mitarbeit". */
const lena = { email: 'lena.brandt@klangwerk.example', password: process.env.MATBIZ_E2E_PASSWORD || 'Start12345' };

/** The API of MatDo as far as MatBiz uses it (its docs/APP-API.md). */
function startMatDo() {
  const matDo = { asked: [], tasks: [], projects: [{ id: '1', name: 'Eingang', isInbox: true }, { id: '9', name: 'Büro', teamId: '3', teamName: 'Klang' }], allowed: null, code: null, key: null, next: 40, keys: [] };
  const json = (response, body, status = 200) => {
    response.writeHead(status, { 'Content-Type': 'application/json' });
    response.end(JSON.stringify(body));
  };
  const error = (response, status, code, message, field) => json(response, { error: code, message, field }, status);
  const show = task => ({ completions: [], ...task, revision: 1, labels: [], comments: [] });
  const server = http.createServer((request, response) => {
    const parts = [];
    request.on('data', part => parts.push(part));
    request.on('end', () => {
      const path = new URL(request.url, 'http://do').pathname.replace('/api/apps/v1/', '');
      const call = `${request.method} ${path}`;
      const body = parts.length ? JSON.parse(Buffer.concat(parts).toString('utf8')) : {};
      matDo.asked.push({ call, body, key: request.headers.authorization });
      if (call === 'POST device/start') {
        matDo.code = `dc_${++matDo.next}`;
        matDo.allowed = null;
        matDo.device = body.deviceName;
        json(response, { deviceCode: matDo.code, userCode: 'WXYZ-1234', verificationUrl: `${matDo.address}/Account/Apps/Link?code=WXYZ-1234`, interval: 3, expiresIn: 600 });
      } else if (call === 'POST device/poll') {
        if (body.deviceCode !== matDo.code) {
          error(response, 400, 'expired_token', 'Der Code ist abgelaufen.');
        } else if (!matDo.allowed) {
          error(response, 428, 'authorization_pending', 'Warte auf die Bestätigung.');
        } else {
          matDo.code = null;
          matDo.key = `mdo_only-for-this-flow-${++matDo.next}`;
          matDo.keys.push(matDo.key);
          json(response, { token: matDo.key, accountName: 'Anna Beispiel' });
        }
      } else if (!matDo.key || request.headers.authorization !== `Bearer ${matDo.key}`) {
        error(response, 401, 'unauthorized', 'Bitte neu anmelden.');
      } else if (call === 'GET me') {
        json(response, { id: '7', name: 'Anna Beispiel', email: 'anna@example.com', timeZone: 'Europe/Berlin', language: 'de' });
      } else if (call === 'GET changes') {
        json(response, { full: true, projects: matDo.projects, labels: [], tasks: matDo.tasks.map(show), deleted: [], cursor: '1.a' });
      } else if (call === 'POST projects') {
        if (matDo.projects.some(p => !p.teamId && !p.isInbox && p.name.toLowerCase() === body.name.toLowerCase())) {
          error(response, 422, 'invalid', 'Diesen Namen gibt es schon.', 'name');
        } else {
          matDo.projects.push({ id: `${++matDo.next}`, name: body.name });
          json(response, matDo.projects.at(-1), 201);
        }
      } else if (/^GET projects\/\d+\/members$/.test(call)) {
        matDo.projects.some(p => p.id === path.split('/')[1]) ? json(response, []) : error(response, 404, 'not_found', 'Das gibt es nicht.');
      } else if (call === 'POST tasks') {
        const twin = matDo.tasks.find(t => t.clientId === body.clientId);
        if (!twin) {
          matDo.tasks.push({ id: `${++matDo.next}`, isCompleted: false, ...body });
        }

        json(response, show(twin ?? matDo.tasks.at(-1)), twin ? 200 : 201);
      } else if (/^(PATCH|POST) tasks\/\d+/.test(call)) {
        const task = matDo.tasks.find(t => t.id === path.split('/')[1]);
        if (!task) {
          error(response, 404, 'not_found', 'Das gibt es nicht.');
          return;
        }

        if (path.endsWith('/complete') && !task.isCompleted) {
          task.completions = [{ id: `${++matDo.next}`, at: new Date().toISOString(), by: 'Anna Beispiel', dueDate: task.dueDate ?? null, nextDue: null }, ...task.completions ?? []];
        }

        Object.assign(task, request.method === 'PATCH' ? body : { isCompleted: path.endsWith('/complete') });
        json(response, show(task));
      } else {
        error(response, 404, 'not_found', 'Das gibt es nicht.');
      }
    });
  });
  return new Promise(resolve => server.listen(0, '127.0.0.1', () => {
    matDo.address = `http://127.0.0.1:${server.address().port}`;
    matDo.close = () => new Promise(done => { server.close(() => done()); server.closeAllConnections(); });
    resolve(matDo);
  }));
}

export default async function matdo({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => ((await page.textContent(selector)) ?? '').replace(/\s+/g, ' ').trim();
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open]');
    await go('dialog[open] button[value="ok"]');
  };
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
  };
  const picture = async (name, page_ = page) => {
    check(await noOverflow(page_), `${name} fits ${view.width} px`);
    const cut = await page_.locator('main .mat-btn:visible, main .mat-card:visible').evaluateAll(
      (parts, width) => parts.filter(p => p.getBoundingClientRect().right > width + 1).map(p => p.textContent.trim().slice(0, 40)), view.width);
    check(cut.length === 0, `${name} shows everything${cut.length ? ` (${cut.join(', ')})` : ''}`);
    await page_.evaluate(() => {
      window.scrollTo(0, 0);
      document.activeElement?.blur();
      document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
    });
    await page_.waitForTimeout(250);
    await (page_ === page ? shot('matdo-' + name) : shotOf(page_, `${view.name}-matdo-${name}`));
  };
  // the worker comes once a minute
  const until = async (what, done) => {
    const end = Date.now() + 150_000;
    while (!done() && Date.now() < end) {
      await page.waitForTimeout(1000);
    }

    check(done(), what);
  };

  // the right of the page for "Mitarbeit", and back to the default at the end
  const rightsForm = '#rights-form';
  const manages = `${rightsForm} td[data-label="Mitarbeit"] input[name="Grant"][value$="|kernel.connections.manage"]`;
  await open('/Company/Rights');
  await page.locator(manages).scrollIntoViewIfNeeded();
  await page.check(manages);
  await go(`${rightsForm} > .mat-btn-row button[type="submit"]:not([formaction])`);
  const hers = await newContext(page.context().browser(), view);
  const other = await hers.newPage();
  await other.goto(base + '/Account/Login', { waitUntil: 'networkidle' });
  await other.fill('#login-form input[name="Email"]', lena.email);
  await other.fill('#login-form input[name="Password"]', lena.password);
  await Promise.all([other.waitForNavigation({ waitUntil: 'networkidle' }), other.click('#login-form button[type="submit"]')]);

  const matDo = await startMatDo();
  try {
    await open('/Settings/Connections');
    check(await page.locator('[data-connection="matdo"][data-state="NotConnected"]').count() === 1, 'MatDo is a card and not connected');
    await go('[data-connection="matdo"] .mat-card__foot a');
    check((await look(page)) === 'airy', 'the page has data-look="airy"');
    check((await text('#tasks-connect-button')) === 'Verbinden', 'the button says "Verbinden"');
    await page.fill('[name="Server"]', matDo.address);
    await picture('connect');
    await go('#tasks-connect-button');
    check((await text('#tasks-code')) === 'WXYZ-1234', 'the code is shown');
    check((await page.getAttribute('#tasks-open', 'href')) === `${matDo.address}/Account/Apps/Link?code=WXYZ-1234`, 'with the way to MatDo');
    await go('#tasks-poll');
    check((await text('#tasks-notice')) === 'Der Code ist noch nicht bestätigt.', 'it waits for the confirmation');
    await picture('code');

    // somebody else sees who connects, not the code, and the page stays as it is until something changes
    await other.goto(base + connection, { waitUntil: 'networkidle' });
    check(/ verbindet gerade\.$/.test((await other.textContent('#tasks-starter')).trim()), 'Lena sees who connects');
    check(!(await other.content()).includes('WXYZ-1234') && await other.locator('#tasks-open, #tasks-poll').count() === 0, 'but not the code');
    let opened = 0;
    other.on('framenavigated', () => opened++);
    await other.waitForTimeout(7000);
    check(opened === 0, `her page does not open anew by itself (${opened})`);
    await picture('other', other);

    // "Erlauben" over there: the page goes on by itself
    matDo.allowed = true;
    await page.waitForSelector('#tasks-status', { timeout: 20_000 });
    check((await text('#tasks-state')) === 'Verbunden' && (await text('#tasks-account')) === 'Anna Beispiel', 'the page says "Verbunden" and with whom');
    check((await text('#tasks-project')) === 'MatBiz', 'the project is made');
    check(!(await page.content()).includes(matDo.key), 'the page does not have the key');
    check((await text('#tasks-check')) === 'Prüfen' && (await text('#tasks-disconnect')) === 'Trennen', 'with "Prüfen" and "Trennen"');
    await go('#tasks-check');

    // a point of one's own becomes a task
    const title = `Steuerberater anrufen ${view.name}`;
    await open('/Todos/Edit');
    await page.fill('#todo-form [name="Title"]', title);
    await page.fill('#todo-form [name="DueDate"]', '2026-12-30');
    await go('#todo-form button[type="submit"]');
    await until('the point is a task in MatDo', () => matDo.tasks.some(t => t.content === title));
    const task = matDo.tasks.find(t => t.content === title);
    check(task?.dueDate === '2026-12-30' && task?.priority === 4, `with its day (${JSON.stringify(task)})`);
    await open(connection);
    await picture('connected');
    await other.waitForSelector('#tasks-status', { timeout: 20_000 });
    check((await other.textContent('#tasks-by')).trim() === await text('#tasks-by') && await other.locator('#tasks-other-project').count() === 0, 'Lena sees who connected, without another project');
    await picture('other-connected', other);
    check(Number(await text('#tasks-count')) >= 1, 'the page counts it');

    // another project: the open tasks move
    await go('#tasks-other-project');
    await picture('project');
    await page.click('#tasks-choose .mat-picker__trigger');
    const panel = page.locator('.mat-picker__panel:not([hidden])');
    const names = (await panel.locator('.mat-picker__option:not([hidden]) .mat-picker__name').allTextContents()).map(t => t.trim()).join();
    check(names === 'Büro (Team Klang),MatBiz,Neues Projekt', `the projects to choose from (${names})`);
    await panel.locator('.mat-picker__option:not([hidden])', { hasText: 'Büro' }).click();
    await go('#tasks-project-save');
    check((await text('#tasks-project')) === 'Büro (Team Klang)', 'the project is another one');
    await until('the task moved', () => task.projectId === '9');

    // done here, ticked off there
    await open('/Todos');
    await go(`#todo-list a:has-text("${title}")`);
    await go('#todo-close');
    await until('the task is ticked off', () => task.isCompleted);
    check(matDo.tasks.filter(t => t.content === title).length === 1, 'and there is only one');

    await open('/Settings/Connections');
    check(await page.locator('[data-connection="matdo"][data-state="Connected"]').count() === 1, 'the card says connected');
    await page.locator('[data-connection="matdo"]').evaluate(e => e.scrollIntoView({ block: 'center' }));
    await shot('matdo-card');

    // "Trennen" in MatDo: the page and the card say "Neu verbinden"
    matDo.key = null;
    await open(connection);
    await go('#tasks-check');
    check((await text('#tasks-reconnect')) === 'Neu verbinden' && (await text('#tasks-problem')).includes('Verbinde neu'), 'a key that is refused says "Neu verbinden"');
    await picture('refused');
    await open('/Settings/Connections');
    check(await page.locator('[data-connection="matdo"][data-state="Problem"]').count() === 1, 'the card too');
    await open(connection);
    await go('#tasks-reconnect');
    matDo.allowed = true;
    await page.waitForSelector('#tasks-status', { timeout: 20_000 });
    check((await text('#tasks-state')) === 'Verbunden', 'one press and a confirmation later it is connected again');
    check(matDo.asked.every(a => a.call.startsWith('POST device/') ? !a.key : matDo.keys.includes(a.key?.replace('Bearer ', ''))), 'every other question had a key of MatDo');
  } finally {
    await page.goto(base + connection, { waitUntil: 'networkidle' });
    if (await page.locator('#tasks-cancel').count()) {
      await go('#tasks-cancel');
    }

    if (await page.locator('#tasks-disconnect').count()) {
      await confirmed('#tasks-disconnect');
    }

    await matDo.close();
    await hers.close();
    await open('/Company/Rights');
    const reset = `${rightsForm} button[formaction*="handler=Reset"]:has-text("Mitarbeit")`;
    await confirmed(reset);
    check(!(await page.isChecked(manages)), 'Lena has her usual rights again');
    await open(connection);
  }

  check(await page.locator('#tasks-status').count() === 0 && await page.locator('#tasks-connect').count() === 1, 'disconnected');
}
