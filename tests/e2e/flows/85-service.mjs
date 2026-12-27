// Service (E-09): an installation that is due, its maintenance planned with one click, hours and material on pages of their own, the order done, its invoice draft, and the installation that
// starts over; the lists with their views and the tab of the contact. In 1360 px and in 390 px, side by side on one database: each run makes an installation of its own.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'service-orders', path: '/service/Orders', width: 1360 },
  { name: 'service-orders-phone', path: '/service/Orders', width: 390 },
  { name: 'service-assets', path: '/service/Assets', width: 1360 },
];

const orders = '/service/Orders';
const assets = '/service/Assets';

export default async function service({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => (await page.textContent(selector))?.replace(/\s+/g, ' ').trim() ?? '';
  const path = () => new URL(page.url()).pathname;
  const open = async address => {
    const response = await page.goto(base + address, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${address} answers 200 (${response?.status()})`);
    await sound(address);
  };
  const sound = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${name}: nothing is typed inside a table`);
  };
  const picture = async name => {
    await calm(page);
    await shot(name);
  };

  // the module is an extension: the demo switched it on beside the running app, which may not know it yet
  await page.goto(`${base}/Settings/Modules`, { waitUntil: 'networkidle' });
  const toggle = 'main form[data-module="service"] input[type="checkbox"]';
  if (!(await page.locator(toggle).isChecked())) {
    await go('main form[data-module="service"] .mat-switch');
  }

  check(await page.locator(toggle).isChecked(), 'the service is on');

  // the lists with the demo
  await open(orders);
  check((await look(page)) === 'airy', `${orders} has data-look="airy"`);
  check(await page.locator('[data-service-orders] tbody tr').count() >= 3, 'the demo has orders');
  await picture('service-orders');
  await open(assets);
  check(await page.locator('[data-service-assets] tbody tr').count() >= 3, 'the demo has installations');
  await picture('service-assets');

  // an installation that was put up seven months ago and is maintained every six
  const contacts = await (await page.request.get(`${base}/contacts?handler=Pick&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  const name = `Presse ${view.width}-${Date.now().toString(36)}`;
  const installed = new Date();
  installed.setUTCDate(1);
  installed.setUTCMonth(installed.getUTCMonth() - 7);
  await open(`${assets}/Edit?contact=${contact}`);
  await page.fill('[name="Name"]', name);
  await page.fill('[name="Location"]', 'Werkstatt');
  await page.locator('[name="InstalledOn"]').evaluate((field, day) => {
    field.value = day;
    field.dispatchEvent(new Event('change', { bubbles: true }));
  }, installed.toISOString().slice(0, 10));
  await page.fill('[name="IntervalMonths"]', '6');
  await picture('service-asset-new');
  await go('#asset-form button[type="submit"].mat-btn--primary');
  check(path() === `${assets}/Details`, `the installation opens (${page.url()})`);
  const asset = new URL(page.url()).searchParams.get('id');
  check(await page.locator('[data-asset-maintenance-facts] [data-due]').count() === 1, 'its maintenance is due');
  await sound('the installation');
  await picture('service-asset');

  // one click plans it, for the customer of the installation
  await go('[data-asset-plan]');
  check(path() === `${orders}/Details`, `the order opens (${page.url()})`);
  const order = new URL(page.url()).searchParams.get('id');
  const details = `${orders}/Details?id=${order}`;
  check((await text('[data-order-contact]')).startsWith('Hotel Hafenblick'), 'the order has the customer of the installation');
  await go('[data-order-start]');
  check(await page.locator('[data-status="InProgress"]').count() === 1, 'the order is in progress');
  await picture('service-order-new');

  // hours: a tenth is refused at its field, then "save and next" stays on the page for the same day
  await go('[data-hours-new]');
  check(path() === `${orders}/Item`, 'hours have a page of their own');
  await page.fill('[name="Quantity"]', '1.3');
  await page.fill('[name="UnitPrice"]', '80');
  await page.fill('[name="Description"]', 'Dichtungen getauscht');
  await go('[data-item-save]');
  check((await text('#Quantity-error')) !== '', 'a tenth of an hour is refused at its field');
  await page.fill('[name="Quantity"]', '2');
  await sound('the hours');
  await picture('service-hours');
  await go('[data-item-next]');
  check(path() === `${orders}/Item` && await page.inputValue('[name="Quantity"]') === '', 'the page is there for the next hours');
  await page.fill('[name="Quantity"]', '0.5');
  await page.fill('[name="UnitPrice"]', '80');
  await page.fill('[name="Description"]', 'Probelauf');
  await go('[data-item-save]');
  check(path() === `${orders}/Details` && await page.locator('[data-item="Labor"]').count() === 2, 'the order has both');

  // material without an article
  await go('[data-material-new]');
  await page.fill('[name="Quantity"]', '2');
  await page.fill('[name="Description"]', 'Hydrauliköl 5 l');
  await page.fill('[name="UnitPrice"]', '24.90');
  await sound('the material');
  await picture('service-material');
  await go('[data-item-save]');
  const sum = await text('[data-order-sums] [data-amount]');
  check(sum.startsWith('249,80') || sum.includes('249.80'), `the order comes to 249.80 (${sum})`);
  await sound('the order');
  check((await text('#history')).includes('Status'), 'the history has the steps of the order');
  await picture('service-order');

  // done: it asks what was done
  await go('[data-order-complete]');
  check(await page.inputValue('[name="DoneDate"]') !== '', 'the day of the last work is suggested');
  await page.fill('[name="Resolution"]', 'Öl gewechselt, Dichtungen getauscht, Probelauf ohne Befund.');
  await sound('the completion');
  await picture('service-complete');
  await go('#order-complete button[type="submit"].mat-btn--primary');
  check(await page.locator('[data-status="Done"]').count() === 1, 'the order is done');
  await picture('service-order-done');

  // the installation starts over
  await open(`${assets}/Details?id=${asset}`);
  check(await page.locator('[data-due]').count() === 0 && await page.locator('[data-asset-plan]').count() === 1, 'nothing is due any more');
  await picture('service-asset-after');

  // the invoice
  await open(details);
  await go('[data-order-bill]');
  check(path() === '/invoicing/Invoices/Details', `the draft opens (${page.url()})`);
  const invoice = new URL(page.url()).searchParams.get('id');
  check((await text('body')).includes('Hydrauliköl 5 l'), 'the draft has the material');
  await picture('service-invoice');
  await open(details);
  check(await page.locator('[data-order-invoice]').count() === 1 && await page.locator('[data-order-bill]').count() === 0, 'the order leads to its invoice and is billed once');
  await picture('service-order-billed');
  await open(`${orders}/Invoice?id=${invoice}`);
  await picture('service-invoice-tab');

  // the draft goes, and the order can be billed again
  await page.goto(`${base}/invoicing/Invoices/Edit?id=${invoice}`, { waitUntil: 'networkidle' });
  await page.click('main button[formaction*="handler=Delete"]');
  await page.waitForSelector('dialog[open] button[value="ok"]');
  await go('dialog[open] button[value="ok"]');
  await until(async () => {
    await page.goto(base + details, { waitUntil: 'networkidle' });
    return await page.locator('[data-order-bill]').count() === 1;
  });
  check(await page.locator('[data-order-bill]').count() === 1, 'a deleted draft opens the order again');

  // the contact, the views, the forms with something in them
  await open(`${orders}/Contact?id=${contact}`);
  check((await text('[data-service-contact-orders]')).includes(name), 'the contact shows the order');
  await picture('service-contact-orders');
  await open(`${assets}/Contact?id=${contact}`);
  check((await text('[data-service-contact-assets]')).includes(name), 'the contact shows the installation');
  await picture('service-contact-assets');
  await open(`${orders}?status=unbilled&view=none`);
  check((await text('[data-service-orders]')).includes(name), 'the order waits for its invoice');
  await open(`${assets}?maintenance=unplanned&view=none`);
  check(!(await text('[data-service-assets]')).includes(name), 'the installation waits for nothing');
  await open(`${orders}/Edit?id=${order}`);
  await picture('service-order-edit');
  await open(`${orders}/Edit?asset=${asset}`);
  await picture('service-order-form');
}

/** Tries for ten seconds: the news of a deleted draft comes with the outbox. */
async function until(done) {
  for (let i = 0; i < 20 && !(await done()); i++) {
    await new Promise(resolve => setTimeout(resolve, 500));
  }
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
