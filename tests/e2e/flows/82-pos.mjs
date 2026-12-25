// The till (E-10): a till of its own with a quick key, the shift opened with counted cash, a sale of two items in cash with change, its receipt, a second sale whose answer gets lost and is
// sent again (one sale), a mixed payment, the cancellation by a counter receipt, a deposit, and the closing with a difference. In 1360 px and in 390 px, the till also in the width of a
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

  await total('45,50');
  await ready('[data-till-pay]');
  await picture('pos-basket');
  if (view.width > 720) {
    await page.setViewportSize({ width: 820, height: 1100 });
    await picture('pos-tablet');
    await page.setViewportSize({ width: view.width, height: view.height });
  }

  // loaded anew the basket is still there
  await page.reload({ waitUntil: 'networkidle' });
  await total('45,50');
  await ready('[data-till-pay]');
  await page.click('[data-till-pay]');
  await page.fill('[name="pay-amount"]', '20');
  await page.waitForSelector('[data-pay-part]:not([hidden])');
  await page.fill('[name="pay-amount"]', '50');
  await page.waitForSelector('[data-pay-change-row]:not([hidden])');
  await ready('[data-pay-finish]');
  check((await text('[data-pay-change]')).startsWith('4,50'), `the change is 4,50 (${await text('[data-pay-change]')})`);
  await shot('pos-pay');
  await page.click('[data-pay-finish]');
  await page.waitForSelector('[data-till-done][open]');
  const first = await text('[data-done-number]');
  const receipt = await page.getAttribute('[data-done-receipt]', 'href');
  check(/^KB-\d{4}-\d{6}$/.test(first), `the receipt has a number (${first})`);
  await shot('pos-done');
  const paper = await page.request.get(new URL(receipt, base).href);
  check(paper.status() === 200 && paper.headers()['content-type'] === 'application/pdf', 'the receipt is a PDF');
  await page.click('[data-done-next]');
  check(await page.locator('[data-till-line-open]').count() === 0, 'the basket is empty for the next one');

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
  await page.locator('.biz-till__kind', { hasText: 'Karte' }).click();
  await ready('[data-pay-finish]');
  await shot('pos-pay-mixed');
  // the server sells, then something on the way answers with a page of its own
  let sent = 0;
  const paying = url => url.searchParams.get('handler') === 'Pay';
  await page.route(paying, async route => {
    if (sent++ === 0) {
      await route.fetch();
      await route.fulfill({ status: 200, contentType: 'text/html', body: '<p>gateway</p>' });
    } else {
      await route.continue();
    }
  });
  await page.click('[data-pay-finish]');
  await page.waitForSelector('[data-till-lost][open]');
  await shot('pos-lost');
  await page.click('[data-lost-again]');
  await page.waitForSelector('[data-till-done][open]');
  const second = await text('[data-done-number]');
  await page.unroute(paying);
  check(sent === 2 && second !== first, `the same sale was sent twice (${sent}) and has a number of its own (${second})`);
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
