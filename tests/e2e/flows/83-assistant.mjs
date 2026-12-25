// The assistant (C-06) with a language model inside this process (127.0.0.1, a free port): without a connection there is no button; an administrator connects MatAi; in a quote
// "Text vorschlagen" writes a suggestion, "Übernehmen" puts it into the field, saving keeps it; a second one is turned down; both are in the history; the settings say what
// leaves the house. In 1360 px and in 390 px; at the end MatAi is disconnected again, so no other flow meets it.
import http from 'node:http';

const overview = '/Settings/Connections';
const connection = '/Settings/Connections/MatAi';
const key = 'sk-only-for-this-flow';

/** A service with the API of OpenAI that says what `says` holds. */
function startModel() {
  const model = { asked: [], says: '' };
  const server = http.createServer((request, response) => {
    let body = '';
    request.on('data', part => { body += part; });
    request.on('end', () => {
      model.asked.push({ url: request.url, key: request.headers.authorization, body });
      response.setHeader('Content-Type', 'application/json');
      response.end(JSON.stringify({
        model: 'haus-modell',
        choices: [{ message: { role: 'assistant', content: model.says }, finish_reason: 'stop' }],
        usage: { prompt_tokens: 80, completion_tokens: 20 },
      }));
    });
  });
  return new Promise(resolve => server.listen(0, '127.0.0.1', () => {
    model.address = `http://127.0.0.1:${server.address().port}/v1`;
    model.close = () => new Promise(done => { server.close(() => done()); server.closeAllConnections(); });
    resolve(model);
  }));
}

export default async function assistant({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => ((await page.textContent(selector)) ?? '').replace(/\s+/g, ' ').trim();
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
  };
  const picture = async (name, selector) => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    const cut = await page.locator('main .mat-btn:visible, main .mat-card:visible, main table:visible').evaluateAll(
      (parts, width) => parts.filter(p => p.getBoundingClientRect().right > width).map(p => p.textContent.trim().slice(0, 40)), view.width);
    check(cut.length === 0, `${name} shows everything${cut.length ? ` (${cut.join(', ')})` : ''}`);
    if (selector) {
      await page.locator(selector).first().evaluate(e => e.scrollIntoView({ block: 'center' }));
    }

    await page.waitForTimeout(250);
    await shot('assistant-' + name);
  };
  const intro = '[data-suggest-field="Input_IntroText"]';
  const closing = '[data-suggest-field="Input_ClosingText"]';

  const model = await startModel();
  try {
    // the module is an extension; without a connection nothing of it is there
    await open('/Settings/Modules');
    if (!await page.locator('main form[data-module="assistant"] input[type="checkbox"]').isChecked()) {
      await go('main form[data-module="assistant"] .mat-switch');
    }

    await open('/sales/Quotes/Edit');
    check(await page.locator('[data-suggest]').count() === 0, 'no button without a connection');
    check(await page.locator('a[href="/assistant"]').count() === 0, 'no entry in the menu without a connection');

    // connected
    await open(overview);
    check(await page.locator('[data-connection="matai"][data-state="NotConnected"]').count() === 1, 'MatAi is a card and not connected');
    await go('[data-connection="matai"] .mat-card__foot a');
    await page.fill('#ai-form [name="Server"]', model.address);
    await page.fill('#ai-form [name="Key"]', key);
    await picture('connect');
    model.says = 'ok';
    await go('#ai-save');
    check(await page.locator('#ai-disconnect').count() === 1, 'MatAi is connected');
    check(model.asked.length === 1 && model.asked[0].key === `Bearer ${key}`, 'it was asked once, with the key');
    check(!(await page.content()).includes(key), 'the page does not have the key');
    await picture('connected');
    await open(overview);
    check(await page.locator('[data-connection="matai"][data-state="Connected"]').count() === 1, 'the card says connected');
    await picture('card', '[data-connection="matai"]');

    // a quote: subject and lines go along, no contact
    await open('/sales/Quotes/Edit');
    check((await look(page)) === 'airy', 'the page has data-look="airy"');
    const contacts = await (await page.request.get(`${base}/sales/Quotes/Edit?handler=Contacts&q=Elbblick`)).json();
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.evaluate(value => window.MatUi.picker.set(document.querySelector('#doc-form [name="Input.ContactId"]'), value), contacts.items[0].value)]);
    const subject = `Beschallung ${view.name} ${Date.now() % 100000}`;
    await page.fill('#doc-form [name="Input.Subject"]', subject);
    model.says = `<p>vielen Dank für Ihre Anfrage zu „${subject}“.</p>\n\n<p>Gern bieten wir Ihnen <b>folgende Leistungen</b> an.</p>`;
    await page.locator(`${intro} [data-suggest-button]`).click();
    await page.waitForSelector(`${intro} [data-suggest-box]:not([hidden])`);
    const wanted = `vielen Dank für Ihre Anfrage zu „${subject}“.\n\nGern bieten wir Ihnen folgende Leistungen an.`;
    check(await page.inputValue(`${intro} [data-suggest-text]`) === wanted, `the suggestion is plain text (${await page.inputValue(`${intro} [data-suggest-text]`)})`);
    check(await page.inputValue('#Input_IntroText') !== wanted, 'the field keeps what it had');
    const sent = model.asked.at(-1).body;
    check(sent.includes(subject) && !sent.includes('Elbblick'), 'the subject went along, the contact did not');
    await picture('suggestion', intro);
    await page.locator(`${intro} [data-suggest-accept]`).click();
    await page.waitForFunction(value => document.querySelector('#Input_IntroText').value === value, wanted);
    check(!await page.locator(`${intro} [data-suggest-box]`).isVisible(), 'the suggestion is gone from the page');

    // another one is turned down
    model.says = 'Wir freuen uns auf Ihren Auftrag.';
    const before = await page.inputValue('#Input_ClosingText');
    await page.locator(`${closing} [data-suggest-button]`).click();
    await page.waitForSelector(`${closing} [data-suggest-box]:not([hidden])`);
    await page.locator(`${closing} [data-suggest-discard]`).click();
    await page.waitForSelector(`${closing} [data-suggest-box]`, { state: 'hidden' });
    check(await page.inputValue('#Input_ClosingText') === before, 'a discarded text changes nothing');

    // saved by the person, not by the assistant
    await go('#doc-form .mat-btn-row--form button[type="submit"]:not([formaction])');
    const id = new URL(page.url()).searchParams.get('id');
    await open(`/sales/Quotes/Edit?id=${id}`);
    check(await page.inputValue('#Input_IntroText') === wanted, 'the quote has the text');

    // the model is gone: said in words, the form stays
    await model.close();
    await page.fill('#doc-form [name="Input.Subject"]', subject + ' neu');
    await page.locator(`${closing} [data-suggest-button]`).click();
    await page.waitForSelector(`${closing} [data-suggest-error]:not([hidden])`);
    check((await text(`${closing} [data-suggest-error]`)).startsWith('Der Assistent antwortet nicht.'), 'without an answer the page says so');
    check(await page.inputValue('#doc-form [name="Input.Subject"]') === subject + ' neu', 'what was typed is still there');
    await picture('silent', closing);

    // the history, and what leaves the house
    await open('/assistant');
    const accepted = await text('#proposals tr[data-status="Accepted"]');
    check(accepted.includes(subject) && accepted.includes('haus-modell') && accepted.includes('Übernommen'), `the history has the accepted text (${accepted})`);
    check((await text('#proposals tr[data-status="Discarded"]')).includes('Wir freuen uns'), 'and the discarded one');
    await picture('history');
    await go('#assistant-settings');
    check((await text('#assistant-leaves')).startsWith('An 127.0.0.1'), 'the settings say what goes where');
    await picture('settings');
  } finally {
    await model.close().catch(() => {});
    await page.goto(base + connection, { waitUntil: 'networkidle' });
    if (await page.locator('#ai-disconnect').count()) {
      await page.locator('#ai-disconnect').click();
      await page.waitForSelector('dialog[open]');
      await go('dialog[open] button[value="ok"]');
    }
  }

  await open('/sales/Quotes');
  check(await page.locator('a[href="/assistant"]').count() === 0, 'disconnected, nothing of it is left');
}
