// Items and services (V-02): a category, an item through its form, a price from ten pieces, a picture, two variants, the list filtered by the
// category. Every page of the module is checked to fit the view (1360 px light, 390 px dark). Names carry the view's name, so the desktop and the
// phone run side by side on one database.

/** The README pictures of this flow (shots.mjs); the demo data brings the items of the mockups. */
export const shots = [
  { name: 'items-list', path: '/items', width: 1360 },
  { name: 'items-list-phone', path: '/items', width: 390 },
  { name: 'items-categories', path: '/items/Categories', width: 1360 },
];

// the smallest PNG: one pixel
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64');

export default async function items({ page, base, view, check, shot, noOverflow, look }) {
  const suffix = `${view.name} ${Date.now().toString(36)}`;
  const category = `Kabel ${suffix}`;
  const name = `Lautsprecherkabel ${suffix}`;

  async function open(path, what) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${what} answers 200 (${response?.status()})`);
    check(await noOverflow(page), `${what} fits ${view.width} px`);
  }

  async function submit(selector = 'main form button[type="submit"]:not([formaction])') {
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  }

  // a category through its form
  await open('/items/Categories', 'the categories');
  await open('/items/Categories/Edit', 'the form of a category');
  await page.fill('main input[name="Name"]', category);
  await submit();
  check(new URL(page.url()).pathname === '/items/Categories', `saving a category opens the categories (${page.url()})`);
  check((await page.textContent('main'))?.includes(category), 'the new category is in the list');
  const categoryHref = await page.locator('main a[href^="/items?category="]', { hasText: category }).getAttribute('href');
  const categoryValue = new URL(categoryHref, base).searchParams.get('category');

  // an item through its form: number from the range, the category chosen
  await open('/items/Edit', 'the form of an item');
  check((await look(page)) === 'airy', '/items/Edit has data-look="airy"');
  await page.fill('main input[name="Name"]', name);
  await page.fill('main input[name="SalesPrice"]', '68');
  // the toolkit's picker posts its input, the panel only fills it
  await page.evaluate(([value]) => {
    const input = document.querySelector('main [name="CategoryId"]');
    input.value = value;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [categoryValue]);
  await shot('items-edit');
  await submit();
  const details = new URL(page.url());
  check(details.pathname === '/items/Details', `saving opens the item (${page.url()})`);
  const id = details.searchParams.get('id');
  check((await page.textContent('main'))?.includes(name) || (await page.title()).includes(name), 'the page of the item names it');
  check(await noOverflow(page), `the page of the item fits ${view.width} px`);

  // a price from ten pieces
  await open(`/items/Price?id=${id}`, 'the form of a price');
  await page.fill('main input[name="MinQuantity"]', '10');
  await page.fill('main input[name="Price"]', '62');
  await submit();
  check(new URL(page.url()).searchParams.get('tab') === 'prices', `adding a price opens the tab of the prices (${page.url()})`);
  check(await page.locator('#item-prices tbody tr').count() === 1, 'the item has one further price');
  await shot('items-prices');
  check(await noOverflow(page), `the tab of the prices fits ${view.width} px`);

  // a picture
  await open(`/items/Details?id=${id}&tab=images`, 'the tab of the pictures');
  await page.setInputFiles('main form[data-image-upload] input[type="file"]', { name: 'kabel.png', mimeType: 'image/png', buffer: png });
  await submit('main form[data-image-upload] button[type="submit"]:not([formaction])');
  check(await page.locator('main [data-item-images] .mat-tile').count() === 1, 'the item has one picture');
  check(await page.isVisible('main [data-item-images] [data-main]'), 'the first picture is the main one');
  check(await page.evaluate(() => {
    const img = document.querySelector('main [data-item-images] img');
    return img && img.complete && img.naturalWidth === 1;
  }), 'the picture is shown');
  check(await noOverflow(page), `the tab of the pictures fits ${view.width} px`);
  await shot('items-images');

  // variants: one attribute with two values, then make them
  await open(`/items/Details?id=${id}&tab=variants`, 'the tab of the variants');
  await page.fill('main #OptionName0', 'Farbe');
  await page.fill('main #OptionValues0', 'Schwarz, Weiss');
  await submit('main form[data-variant-options] button[type="submit"]:not([formaction])');
  await submit('main form[data-generate] button[type="submit"]');
  check(await page.locator('#item-variants tbody tr').count() === 2, 'two variants are made');
  await shot('items-variants');
  check(await noOverflow(page), `the variants fit ${view.width} px`);

  // the list filtered by the category: the item and its two variants
  await open(`/items?category=${categoryValue}`, 'the list of a category');
  const rows = await page.locator('main .mat-table tbody tr').count();
  check(rows === 3, `the category holds the item and its variants (${rows})`);
  if (view.width < 720) {
    const display = await page.evaluate(() => getComputedStyle(document.querySelector('main .mat-table tbody tr')).display);
    check(display !== 'table-row', `at 390 px the rows are cards (${display})`);
  }
}
