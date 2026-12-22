// The smoke run: the start page, the sample module and the health endpoint answer 200, fit 390 px and write no error to the console.
// data-look="airy" (MatUi) is checked as soon as one page has a data-look at all; until the layout of F-05 is there the check is
// skipped and says so. Once the layout is in, every page must have it.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'home', path: '/', width: 1360 },
  { name: 'home-phone', path: '/', width: 390 },
];

const pages = ['/', '/sample'];

export default async function smoke({ page, base, view, check, shot, noOverflow, look }) {
  const looks = [];
  for (const path of pages) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check((await page.title()).trim().length > 0, `${path} has a title`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    looks.push([path, await look(page)]);
  }

  if (looks.every(([, l]) => l === null)) {
    console.log('  skip  data-look: no page has one yet (the layout comes with F-05)');
  } else {
    for (const [path, l] of looks) {
      check(l === 'airy', `${path} has data-look="airy" (${l})`);
    }
  }

  await page.goto(base + '/');
  await shot('home');

  const health = await page.goto(base + '/api/health');
  const answer = await health?.json().catch(() => null);
  check(health?.status() === 200 && answer?.status === 'ok', `/api/health answers 200 with status ok (${health?.status()} ${answer?.status})`);
}
