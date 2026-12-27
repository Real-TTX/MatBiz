// The till (E-10): a till of its own with a quick key, the shift opened with counted cash, a sale of two items in cash with change (a price that changes meanwhile is shown before it is
// sold), its receipt, a sale the server never takes and that is dropped, a second sale whose answer gets lost, also over a reload and a closed tab (one sale, and no way around the
// question), a mixed payment, the cancellation by a counter receipt, a deposit, and the closing with a difference. In 1360 px and in 390 px, the till also in the width of a
// tablet; each run has a till of its own, so both views run side by side on one database.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'pos', path: '/pos', width: 1360 },
  { name: 'pos-phone', path: '/pos', width: 390 },
];

export default async function pos({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.locator(selector).first().textContent({ timeout: 10000 }).catch(() => ''))?.replace(/\s+/g, ' ').trim() ?? '';
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${path}: nothing is typed inside a table`);
  };
  const picture = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    await calm(page);
    await shot(name);
  };
  const total = async wanted => {
    await page.waitForFunction(w => document.querySelector('[data-till-total]').textContent.replace(/\s/g, ' ').startsWith(w), wanted, { timeout: 10000 }).catch(() => {});
    check((await text('[data-till-total]')).startsWith(wanted), `the basket costs ${wanted} (${await text('[data-till-total]')})`);
  };
  // the figures of a line are drawn anew with every answer of the server: only then the next one is opened
  const amount = async (index, wanted) => {
    const cell = `[data-till-line-open="${index}"] strong`;
    await page.waitForFunction(([sel, w]) => document.querySelector(sel)?.textContent.startsWith(w), [cell, wanted], { timeout: 10000 }).catch(() => {});
    check((await text(cell)).startsWith(wanted), `line ${index + 1} costs ${wanted} (${await text(cell)})`);
  };
  const lines = () => page.locator('[data-till-line-open]').count();
  const quoting = url => url.searchParams.get('handler') === 'Quote';
  const paying = url => url.searchParams.get('handler') === 'Pay';
  // the page of something on the way instead of an answer
  const gateway = route => route.fulfill({ status: 200, contentType: 'text/html', body: '<p>gateway</p>' });
  // what somebody could still press while a dialog lies over the page
  const press = selector => page.evaluate(sel => document.querySelector(sel).click(), selector);
  // the next answers to a sale, made up in the page: the console and the network stay clean. `hang` never answers
  const pretend = answers => page.evaluate(queue => {
    const real = window.fetch;
    window.fetch = (address, options) => {
      if (!String(address).includes('handler=Pay') || queue.length === 0) {
        return real(address, options);
      }

      const { hang, status, type, body } = queue.shift();
      return hang
        ? new Promise((_, no) => options.signal.addEventListener('abort', () => no(options.signal.reason)))
        : Promise.resolve(new Response(body, { status, headers: { 'content-type': type } }));
    };
  }, answers);
  const broken = { status: 500, type: 'application/json', body: '{}' };
  const reused = { status: 422, type: 'application/json', body: JSON.stringify({ code: 'key_reused', detail: 'x' }) };
  const noRight = { status: 403, type: 'text/html', body: '<p>403</p>' };
  const stored = () => page.evaluate(() => Object.keys(localStorage).filter(k => k.startsWith('matbiz.pos.open.')).length);
  // the question whether a sale arrived, with something to press
  const question = selector => page.waitForSelector(`[data-till-lost][open] ${selector}:visible`, { timeout: 10000 }).then(() => true, () => false);
  const ready = selector => page.waitForSelector(`${selector}:not([disabled])`, { timeout: 10000 });

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="pos"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="pos"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'the till is on');

  // the till of the demo is open, with its keys
  await open('/pos');
  check((await look(page)) === 'airy', '/pos has data-look="airy"');
  check(await page.locator('[data-till-practice]').count() === 1, 'the till says that it is for practice');
  check(await page.locator('[data-till-key]').count() >= 5, 'the demo has quick keys');
  await picture('pos-empty');

  // a till of its own
  const tag = `${view.width}-${Date.now() % 1000000}`;
  await open('/pos/Registers');
  await picture('pos-registers');
  await go('[data-register-new]');
  await page.fill('[name="Name"]', `Theke ${tag}`);
  await page.fill('[name="Code"]', tag);
  await picture('pos-register-new');
  await go('#register-form button[type="submit"]');
  const till = new URL(page.url()).searchParams.get('id');
  check(!!till, 'the till is there');
  await go('[data-key-new]');
  const item = (await (await page.request.get(`${base}/pos/Registers/Key?handler=Pick&q=A-00045`)).json()).items[0];
  await set(page, '#key-form [name="ItemId"]', item.value);
  await page.fill('[name="Label"]', 'Schnellwahl');
  await page.fill('[name="Group"]', 'Theke');
  await picture('pos-key');
  await go('#key-form button[type="submit"]');
  check((await text('[data-register-keys]')).includes('Schnellwahl'), 'the key is on the till');
  await picture('pos-register');

  // opened with what was counted
  await open('/pos?register=' + till);
  await page.fill('[name="OpeningCash"]', '100,00');
  await picture('pos-open');
  await go('#till-open button[type="submit"]');

  // two items: one by its key, one as a scanner types it
  await page.click('[data-till-key]');
  await ready('[data-till-pay]');
  await page.fill('#till-q', 'L-00004');
  await page.press('#till-q', 'Enter');
  await page.waitForFunction(() => document.querySelectorAll('[data-till-line-open]').length === 2, null, { timeout: 10000 });
  await page.waitForSelector('[data-till-line-open="1"] strong:not(:empty)');
  await ready('[data-till-pay]');

  // the price of a line by hand: the figures of the flow do not hang on the demo
  for (const [index, price] of [[0, '10,00'], [1, '25,50']]) {
    await page.click(`[data-till-line-open="${index}"]`);
    await page.fill('[name="line-price"]', price);
    if (index === 0) {
      await page.fill('[name="line-quantity"]', '2');
      await calm(page);
      await shot('pos-line');
    }

    await page.click('[data-line-apply]');
    await amount(index, ['20,00', '25,50'][index]);
  }

  // what a module asks for at a line stays there when the next quote fails and the line is corrected
  let quotes = 0;
  let last = null;
  await page.route(quoting, async route => {
    last = JSON.parse(/name="Cart"\s+(\{.*\})/.exec(route.request().postData() ?? '')?.[1] ?? 'null') ?? last;
    if (++quotes === 2) {
      await gateway(route);
      return;
    }

    const answer = await route.fetch();
    const quote = await answer.json();
    quote.lines[0].fields = [{ key: 'flow.note', title: 'Seriennummer', type: 'Text', value: null, options: [], required: false, hint: null }];
    await route.fulfill({ response: answer, json: quote });
  });
  await page.reload({ waitUntil: 'networkidle' });
  await ready('[data-till-pay]');
  await page.click('[data-till-line-open="0"]');
  await page.fill('[data-line-field="flow.note"]', 'SN-1');
  await page.click('[data-line-apply]');
  await page.waitForSelector('[data-till-problem]:not([hidden])');
  await page.click('[data-till-line-open="0"]');
  const kept = await page.locator('[data-line-field="flow.note"]').inputValue({ timeout: 3000 }).catch(() => 'no field');
  check(kept === 'SN-1', `the number typed before is still at the line (${kept})`);
  await page.click('[data-line-apply]');
  await page.waitForSelector('[data-till-problem]', { state: 'hidden' });
  await ready('[data-till-pay]');
  check(last?.lines[0].fields[0]?.value === 'SN-1', 'and it is sent with the corrected line');
  await page.unroute(quoting);
  await page.evaluate(() => {
    const key = Object.keys(sessionStorage).find(k => k.startsWith('matbiz.pos.'));
    const cart = JSON.parse(sessionStorage.getItem(key));
    cart.lines.forEach(l => { l.fields = []; });
    sessionStorage.setItem(key, JSON.stringify(cart));
  });

  // loaded anew the basket is still there
  await page.reload({ waitUntil: 'networkidle' });
  await total('45,50');
  await ready('[data-till-pay]');
  await picture('pos-basket');
  if (view.width > 720) {
    await page.setViewportSize({ width: 820, height: 1100 });
    await picture('pos-tablet');
    await page.setViewportSize({ width: view.width, height: view.height });
  }

  await page.click('[data-till-pay]');
  await page.fill('[name="pay-amount"]', '20');
  await page.waitForSelector('[data-pay-part]:not([hidden])');
  await page.fill('[name="pay-amount"]', '50');
  await page.waitForSelector('[data-pay-change-row]:not([hidden])');
  await ready('[data-pay-finish]');
  check((await text('[data-pay-change]')).startsWith('4,50'), `the change is 4,50 (${await text('[data-pay-change]')})`);
  await shot('pos-pay');

  // a price changes while the dialog is open: the new amount is shown, and only the next press sells
  const payDue = async wanted => {
    await page.waitForFunction(w => document.querySelector('[data-pay-due]').textContent.startsWith(w), wanted, { timeout: 10000 }).catch(() => {});
    check((await text('[data-pay-due]')).startsWith(wanted), `${wanted} is to be paid (${await text('[data-pay-due]')})`);
  };
  let pays = 0;
  await page.route(quoting, async route => {
    const answer = await route.fetch();
    const quote = await answer.json();
    await route.fulfill({ response: answer, json: { ...quote, total: 46.5, totalText: '46,50 €', dueText: '46,50 €' } });
  });
  await page.route(paying, async route => {
    // while the sale is on its way nothing changes the basket, and closing the dialog brings up the word that it is being sent
    pays++;
    await press('[data-till-key]');
    await press('[data-till-clear]');
    await page.evaluate(() => document.querySelector('[data-till-paying]').close());
    await page.waitForSelector('[data-till-lost][open]', { timeout: 5000 }).catch(() => {});
    check(await page.locator('[data-till-lost][open]').count() === 1 && !(await page.isVisible('[data-lost-again]')), 'a sale on its way says so and has nothing to press');
    check(await lines() === 2, `the basket stays as it was sent (${await lines()} lines)`);
    await route.continue();
  });
  await page.click('[data-pay-finish]');
  await payDue('46,50');
  await ready('[data-pay-finish]');
  check((await text('[data-pay-problem]')).includes('46,50') && pays === 0, `the new amount is said, nothing is sold (${await text('[data-pay-problem]')}, ${pays})`);
  await shot('pos-pay-changed');
  await page.unroute(quoting);
  await page.click('[data-pay-finish]');
  await payDue('45,50');
  await ready('[data-pay-finish]');
  check(pays === 0, 'back to the first amount it asks for a press again');

  // a copy of this tab sold with the key of this basket: only a person knows whether this is another customer
  const keyOf = () => page.evaluate(() => JSON.parse(sessionStorage.getItem(Object.keys(sessionStorage).find(k => k.startsWith('matbiz.pos.')))).key);
  const before = await keyOf();
  await pretend([reused]);
  await page.click('[data-pay-finish]');
  await page.waitForFunction(() => document.querySelector('[data-pay-problem]').textContent.includes('schon verkauft'), null, { timeout: 10000 }).catch(() => {});
  await ready('[data-pay-finish]');
  check((await text('[data-pay-problem]')).includes('schon verkauft') && pays === 0 && await stored() === 0, `a basket that is sold already is not sold again by itself (${pays})`);
  check(await keyOf() !== before, 'it has a key of its own for another customer');
  await shot('pos-pay-reused');
  await page.click('[data-pay-finish]');
  await page.waitForSelector('[data-till-done][open]');
  await page.unroute(paying);
  check(pays === 1, `the sale went to the server once (${pays})`);
  const first = await text('[data-done-number]');
  const receipt = await page.getAttribute('[data-done-receipt]', 'href');
  check(/^KB-\d{4}-\d{6}$/.test(first), `the receipt has a number (${first})`);
  await shot('pos-done');
  const paper = await page.request.get(new URL(receipt, base).href);
  check(paper.status() === 200 && paper.headers()['content-type'] === 'application/pdf', 'the receipt is a PDF');
  await page.click('[data-done-next]');
  check(await page.locator('[data-till-line-open]').count() === 0, 'the basket is empty for the next one');

  // a basket somebody else left in this tab is not taken over
  await page.evaluate(() => {
    const key = Object.keys(sessionStorage).find(k => k.startsWith('matbiz.pos.'));
    const line = { itemId: document.querySelector('[data-till-key]').dataset.tillKey, name: 'x', quantity: '1', price: null, discount: null, fields: [] };
    sessionStorage.setItem(key, JSON.stringify({ ...JSON.parse(sessionStorage.getItem(key)), person: '-1', key: 'left', contactId: 'x', lines: [line] }));
  });
  await page.reload({ waitUntil: 'networkidle' });
  check(await lines() === 0, 'the basket of somebody else is gone');

  // a price that does not come: said after its time, and "Bezahlen" asks again
  await page.evaluate(() => {
    const real = AbortSignal.timeout.bind(AbortSignal);
    window.limits = [];
    AbortSignal.timeout = ms => {
      window.limits.push(ms);
      return real(ms / 50);
    };
  });
  await page.route(quoting, () => {});
  await page.click('[data-till-key]');
  await page.waitForSelector('[data-till-problem]:not([hidden])', { timeout: 5000 }).catch(() => {});
  check((await text('[data-till-problem]')) !== '' && await page.isEnabled('[data-till-pay]'), `a price that does not come is said (${await text('[data-till-problem]')})`);
  await page.unroute(quoting);
  await page.evaluate(() => {
    AbortSignal.timeout = ms => {
      window.limits.push(ms);
      const stop = new AbortController();
      window.setTimeout(() => stop.abort(new DOMException('late', 'TimeoutError')), ms / 100);
      return ms > 10000 ? stop.signal : new AbortController().signal;
    };
  });
  await page.click('[data-till-pay]');
  await page.waitForSelector('[data-till-paying][open]', { timeout: 10000 });
  await ready('[data-pay-finish]');

  // a server that never answers, then breaks each time: after the second time again there is a way out that says to check first
  await pretend([{ hang: true }, broken, broken]);
  await page.click('[data-pay-finish]');
  check(await question('[data-lost-again]'), 'a sale without an answer ends in the question');
  const limits = await page.evaluate(() => window.limits);
  check(limits[0] === 10000 && limits.at(-1) === 30000, `a price waits 10 s, a sale 30 s (${limits})`);
  const extras = () => page.locator('[data-lost-receipts]:visible, [data-lost-drop]:visible').count();
  const again = async tries => {
    await page.click('[data-lost-again]');
    await page.waitForFunction(n => JSON.parse(sessionStorage.getItem(Object.keys(sessionStorage).find(k => k.startsWith('matbiz.pos.')))).tries === n, tries, { timeout: 10000 });
    await question('[data-lost-again]');
  };
  check(await extras() === 0, 'at first it can only be sent again');
  await again(2);
  check(await extras() === 0, 'and once more');
  await again(3);
  check(await extras() === 2, `then the receipts and dropping it are offered (${await extras()})`);
  check(await noOverflow(page), `the question fits ${view.width} px`);
  await shot('pos-lost-drop');
  await page.click('[data-lost-drop]');
  const sure = page.locator('dialog[open][role="alertdialog"]');
  check((await sure.textContent()).includes('schon gebucht'), 'it says to check first');
  await shot('pos-lost-sure');
  await sure.locator('[data-dialog-close]').last().click();
  check(await question('[data-lost-drop]') && await lines() === 1, 'who does not want to keeps the question');
  await page.click('[data-lost-drop]');
  await page.locator('dialog[open][role="alertdialog"] button[type="submit"]').click();
  await page.waitForSelector('[data-till-lost]', { state: 'hidden' });
  check(await lines() === 0 && await stored() === 0 && await page.locator('dialog[open]').count() === 0, 'dropped, the till is free');
  await page.reload({ waitUntil: 'networkidle' });
  check(await lines() === 0 && await page.locator('dialog[open]').count() === 0, 'also when it is loaded anew');

  // the answer of a sale gets lost on its way: asked again, it is one sale
  await page.click('[data-till-key]');
  await ready('[data-till-pay]');
  await page.click('[data-till-line-open="0"]');
  await page.fill('[name="line-price"]', '30,00');
  await page.click('[data-line-apply]');
  await total('30,00');
  await ready('[data-till-pay]');
  await page.click('[data-till-pay]');
  await page.fill('[name="pay-amount"]', '10');
  await page.waitForSelector('[data-pay-part]:not([hidden])');
  await page.click('[data-pay-part]');
  await page.waitForSelector('[data-pay-parts] li');
  await payDue('20,00');
  const rest = await page.locator('[data-pay-suggestion]').first().getAttribute('data-pay-suggestion');
  check(Number(rest.replace(',', '.')) === 20, `what is left is suggested, not the whole amount (${rest})`);
  await page.locator('.biz-till__kind', { hasText: 'Karte' }).click();
  await ready('[data-pay-finish]');
  await shot('pos-pay-mixed');
  // the server sells, then something on the way answers with a page of its own
  let sent = 0;
  await page.route(paying, async route => {
    if (sent++ === 0) {
      await route.fetch();
    }

    await (sent < 3 ? gateway(route) : route.continue());
  });
  await page.click('[data-pay-finish]');
  await page.waitForSelector('[data-till-lost][open]');
  await shot('pos-lost');

  // the question does not go away: not by a click beside it, not by Escape, not by closing it, not by a reload; and nothing is sold beside it
  await page.mouse.click(4, 4);
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
  await page.evaluate(() => document.querySelector('[data-till-lost]').close());
  await page.waitForSelector('[data-till-lost][open]', { timeout: 5000 }).catch(() => {});
  check(await page.isVisible('[data-till-lost][open]'), 'the question stays');

  // another tab of the same till is not held up while this one looks after the sale
  const other = await page.context().newPage();
  await other.goto(`${base}/pos?register=${till}`, { waitUntil: 'networkidle' });
  check(await other.locator('dialog[open]').count() === 0, 'another tab sells on');
  await other.close();

  const asked = [];
  const leaving = dialog => { asked.push(dialog.type()); dialog.accept(); };
  page.on('dialog', leaving);
  await page.reload({ waitUntil: 'networkidle' });
  check(asked[0] === 'beforeunload', `leaving the page is asked about (${asked})`);
  check(await question('[data-lost-again]'), 'loaded anew the question is back');
  check(sent === 2, `loaded anew the page asks at once (${sent})`);
  await press('[data-till-key]');
  await press('[data-till-clear]');
  check(await lines() === 1 && await page.isVisible('[data-till-lost][open]'), 'until there is an answer the basket stays');
  await shot('pos-lost-reload');

  // the tab is closed and the till opened anew: the question is there, and nothing goes out by itself
  await page.goto(`${base}/pos/Shifts`, { waitUntil: 'networkidle' });
  await page.evaluate(() => sessionStorage.clear());
  await page.goto(`${base}/pos?register=${till}`, { waitUntil: 'networkidle' });
  check(await question('[data-lost-again]') && await lines() === 1 && sent === 2, `the till opened anew asks and sends nothing (${sent})`);
  check(await extras() === 2, 'and it can be dropped');

  // a right or a module that is gone answers with a page: only loading anew helps, and that button is not asked about
  await pretend([noRight]);
  await page.click('[data-lost-again]');
  check(await question('[data-lost-reload]') && !(await page.isVisible('[data-lost-again]')), 'a page of an error offers to load anew');
  await shot('pos-lost-session');
  asked.length = 0;
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('[data-lost-reload]')]);
  check(asked.length === 0, `the button of the page is not asked about (${asked})`);
  check(await question('[data-lost-again]'), 'and the question is back');
  await page.click('[data-lost-again]');
  await page.waitForSelector('[data-till-done][open]');
  page.off('dialog', leaving);
  const second = await text('[data-done-number]');
  await page.unroute(paying);
  check(sent === 3 && second !== first, `the same sale was sent three times (${sent}) and has a number of its own (${second})`);
  check(await stored() === 0, 'a clear answer leaves nothing behind');
  await page.click('[data-done-next]');

  // the list: two sales of this till
  await open('/pos/Sales?register=' + till);
  check(await page.locator('[data-sales] tbody tr').count() === 2, `the till has two sales (${await page.locator('[data-sales] tbody tr').count()})`);
  await picture('pos-sales');
  await go(`[data-sales] tbody a:has-text("${second}")`);
  check((await text('[data-sale]')).includes('Karte'), 'the sale shows how it was paid');
  await picture('pos-sale');

  // taken back by a counter receipt
  await go('[data-sale-cancel]');
  await page.click('#sale-cancel button[type="submit"]');
  check((await text('#Reason-error')) !== '' && new URL(page.url()).pathname === '/pos/Sales/Cancel', 'without a reason nothing is taken back');
  await page.fill('[name="Reason"]', 'Falscher Artikel');
  await picture('pos-cancel');
  await go('#sale-cancel button[type="submit"]');
  check((await text('[data-sale-total]')).includes('30,00') && (await text('[data-sale]')).includes(second), 'the counter receipt names the first one');
  await picture('pos-cancelled');

  // cash without a sale, then the closing with a difference
  await open('/pos?register=' + till);
  await go('[data-till-cash]');
  await page.fill('[name="Amount"]', '50');
  await page.fill('[name="Reason"]', 'Wechselgeld');
  await picture('pos-cash');
  await go('#till-cash button[type="submit"]');
  check((await text('[data-shift-expected]')).startsWith('195,50'), `195,50 should be there (${await text('[data-shift-expected]')})`);
  await picture('pos-shift-open');
  await go('[data-shift-close]');
  check(!(await text('#till-close')).includes('195,50'), 'who counts is not told what should be there');
  await page.fill('[name="CountedCash"]', '195,00');
  await picture('pos-close');
  await go('#till-close button[type="submit"]');
  check((await text('h1')).includes('Abschluss 1'), `the first closing of the till has the number 1 (${await text('h1')})`);
  check((await text('[data-shift-difference]')).includes('0,50'), 'the difference is written down');
  await picture('pos-report');
  await open('/pos/Shifts?register=' + till);
  check(await page.locator('[data-shifts] tbody tr').count() === 1, 'the shift is in the list');
  await open('/pos/Shifts');
  await picture('pos-shifts');
  await open('/pos?register=' + till);
  check(await page.locator('#till-open').count() === 1, 'the till is closed');
  check(await page.inputValue('[name="OpeningCash"]') === '195,00', 'the next shift begins with what was counted');
}

/** Sets `value` in a field as its picker does. */
async function set(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

/** Top of the page, no caret, no toast over it (for a picture). */
async function calm(page) {
  await page.evaluate(() => {
    window.scrollTo(0, 0);
    document.activeElement?.blur();
    document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
  });
}
