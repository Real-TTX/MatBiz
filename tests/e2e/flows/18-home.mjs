// "Heute" (K-18): the greeting with the date and the due points, the switch of the period, the tiles of the modules that are on (here those of the
// sample module) and the card "Zu erledigen". At 390 px two key figures share a row and a wide tile takes the whole width, every cell of a table
// carries its data-label and nothing runs out at the side. The period goes through the address and is remembered; the flow leaves it on "Monat". The rules of the tiles
// (rights, modules that are off, a failing tile, the layout of a company, the API) are checked by the server tests (MatBiz.Tests.Home).

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'today', path: '/?period=month', width: 1360 },
  { name: 'today-phone', path: '/?period=month', width: 390 },
];

/** The boxes of the tiles of the grid. */
async function tileBoxes(page) {
  const tiles = page.locator('main #home-tiles > [data-tile]');
  const boxes = [];
  for (let i = 0; i < await tiles.count(); i++) {
    boxes.push(await tiles.nth(i).boundingBox());
  }
  return boxes;
}

export default async function home({ page, base, view, check, shot, noOverflow, look }) {
  const response = await page.goto(base + '/?period=month', { waitUntil: 'networkidle' });
  check(response?.status() === 200, `/ answers 200 (${response?.status()})`);
  check((await page.title()).includes('Heute'), `the page is called "Heute" (${await page.title()})`);
  check((await look(page)) === 'airy', '/ has data-look="airy"');
  check(/^Guten (Morgen|Tag|Abend)/.test((await page.textContent('main #home-greeting')) ?? ''), 'the head greets after the time of day');
  check(await page.isVisible('main #home-due'), 'the head says how many things are due');
  check(await page.locator('main #home-period a.mat-seg__btn').count() === 4, 'the switch offers week, month, quarter and year');
  check(await page.isVisible('main #home-period a.is-active[data-period="month"]'), 'the month is chosen');

  // the tiles of the sample module and the card "Zu erledigen"
  check(await page.isVisible('main #home-tiles [data-tile="sample.notes"]'), 'the key figure of the sample module is there');
  check(await page.isVisible('main #home-tiles [data-tile="sample.latest"]'), 'the list of the sample module is there');
  check(await page.isVisible('main #home-tiles [data-tile="kernel.todos"]'), 'the card "Zu erledigen" is there');
  const cells = await page.locator('main #home-tiles td').count();
  const labelled = await page.locator('main #home-tiles td[data-label]').count();
  check(cells === labelled, `every cell of a table carries data-label (${labelled} of ${cells})`);
  check(await page.locator('main [style]').count() === 0, 'nothing on the page has an inline style');
  check(await noOverflow(page), `/ fits ${view.width} px`);

  const boxes = await tileBoxes(page);
  if (view.width <= 600) {
    const full = Math.max(...boxes.map(b => b.width));
    const figures = boxes.filter(b => b.width < full - 1);
    const rows = boxes.every((b, i) => i === 0 || b.y >= boxes[i - 1].y);
    check(figures.length > 1 && figures.every(b => Math.abs(b.width - figures[0].width) < 1) && Math.abs(figures[0].y - figures[1].y) < 1 && rows,
      `at ${view.width} px two key figures share a row (${figures.length} of ${boxes.length} tiles)`);
    const wide = await page.locator('main #home-tiles [data-tile="kernel.todos"]').boundingBox();
    check(!!wide && Math.abs(wide.width - full) < 1 && wide.width > view.width * 0.85, `a wide tile takes the whole width at ${view.width} px`);
  } else {
    const wide = await page.locator('main #home-tiles [data-tile="kernel.todos"]').boundingBox();
    const small = await page.locator('main #home-tiles [data-tile="sample.notes"]').boundingBox();
    check(!!wide && !!small && wide.width > small.width * 1.8, `a wide tile takes two columns at ${view.width} px`);
  }
  await shot('today');

  // the period goes through the address and is remembered
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click('main #home-period a[data-period="year"]')]);
  check(new URL(page.url()).searchParams.get('period') === 'year', `"Jahr" leads to ?period=year (${page.url()})`);
  check(await page.isVisible('main #home-period a.is-active[data-period="year"]'), 'the year is chosen');
  await page.goto(base + '/', { waitUntil: 'networkidle' });
  check(await page.isVisible('main #home-period a.is-active[data-period="year"]'), 'the page remembers the year');
  await page.goto(base + '/?period=month', { waitUntil: 'networkidle' });
  check(await page.isVisible('main #home-period a.is-active[data-period="month"]'), 'back on the month');
}
