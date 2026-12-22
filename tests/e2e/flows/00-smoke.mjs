// The smoke run: the start page, the sample module and the health endpoint answer 200, fit 390 px and write no error to the console.
// Every page carries the MatUi look data-look="airy" (the layout of F-05).

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'home', path: '/', width: 1360 },
  { name: 'home-phone', path: '/', width: 390 },
];

const pages = ['/', '/sample'];

export default async function smoke({ page, base, view, check, shot, noOverflow, look }) {
  for (const path of pages) {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    check((await page.title()).trim().length > 0, `${path} has a title`);
    check(await noOverflow(page), `${path} fits ${view.width} px`);
    const l = await look(page);
    check(l === 'airy', `${path} has data-look="airy" (${l})`);
  }

  await page.goto(base + '/');
  await shot('home');

  const health = await page.goto(base + '/api/health');
  const answer = await health?.json().catch(() => null);
  check(health?.status() === 200 && answer?.status === 'ok', `/api/health answers 200 with status ok (${health?.status()} ${answer?.status})`);
}
