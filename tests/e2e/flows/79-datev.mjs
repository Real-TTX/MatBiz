// The export for the tax adviser (S-02): the numbers of the adviser are entered, the chart is only named there, the template SKR03 fills the accounts, a gap leads to the account it misses, a month is exported and its ZIP holds
// bookings and papers; what was exported is not taken again. The view of 1360 px sets up and exports the last month, the one
// of 390 px the month before.
import fs from 'node:fs';
import zlib from 'node:zlib';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'datev', path: '/tax/Datev', width: 1360 },
  { name: 'datev-phone', path: '/tax/Datev', width: 390 },
];

export default async function datev({ page, base, view, check, shot, noOverflow, look }) {
  const go = target => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), typeof target === 'string' ? page.click(target) : target.click()]);
  const fits = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"])').count() === 0, `${name}: nothing is typed inside a table`);
  };
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
    await fits(path);
  };
  const picture = async (name, selector) => {
    await page.evaluate(sel => {
      document.activeElement?.blur();
      document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
      if (sel) document.querySelector(sel).scrollIntoView({ block: 'start' });
      else window.scrollTo(0, 0);
    }, selector ?? null);
    await shot(name);
  };
  const phone = view.width < 720;
  const month = monthOf(phone ? 2 : 1);
  const address = `/tax/Datev?period=${month}`;

  // the way from the return, and the numbers of the adviser
  await open(`/tax?period=${month}`);
  await go('#tax-datev');
  check((await look(page)) === 'airy' && await page.getAttribute('#tax-period', 'data-period') === month, `the button leads to the export of ${month}`);
  if (!phone) {
    await go('#datev-settings-open');
    await fits('the settings');
    check(await page.getAttribute('#datev-chart', 'data-chart') === 'Skr03' && await page.locator('[name="Chart"]').count() === 0, 'the settings name the chart; only a template changes it');
    await picture('datev-settings');
    await page.fill('[name="Consultant"]', '1000');
    await go('#datev-settings button[type="submit"]:not([formaction])');
    check((await page.textContent('main')).includes('Gib eine Beraternummer von 1001'), 'a number DATEV does not know is refused');
    await page.fill('[name="Consultant"]', '29098');
    await page.fill('[name="Client"]', '55003');
    await go('#datev-settings button[type="submit"]:not([formaction])');
    check(new URL(page.url()).pathname === '/tax/Datev', 'saving goes back to the export');

    // the template replaces every account: those it cannot know are missing after it
    await open('/tax/Datev/Accounts');
    await page.click('[data-template="Skr03"]');
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
    check(await page.getAttribute('[data-slot="Revenue~taxable~19~~"]', 'data-account') === '8400', 'SKR03 brings the account of 19 %');
    await picture('datev-accounts');
    await go('[data-slot="Money~~~~card"] a');
    await fits('an account');
    await page.fill('[name="Account"]', '1360');
    await go('[data-save-next]');
    check(new URL(page.url()).searchParams.get('key') === 'Money~~~~direct-debit', `"save and next" goes on to the next one to check (${page.url()})`);
    await go('[data-save]');
    check(await page.getAttribute('[data-slot="Money~~~~direct-debit"]', 'data-confirmed') === 'true', 'saving confirms an account of the template');
    await open('/tax/Datev/Account?key=Revenue~export~~~');
    await picture('datev-account');
    for (const [key, account] of [['Money~~~~-', '1200'], ['Expense~~~-~', '3200'], ['Money~~~~transfer', '']]) {
      await open(`/tax/Datev/Account?key=${encodeURIComponent(key)}`);
      await page.fill('[name="Account"]', account);
      await go('[data-save]');
    }

    // without the account of the bank nothing is exported, and the gap leads to it
    await open(address);
    check(await page.locator('#datev-export').count() === 0, 'with a gap there is no export');
    await picture('datev-gaps');
    await go('[data-gap-key="Money~~~~transfer"] [data-gap-fix]');
    await page.fill('[name="Account"]', '1200');
    await go('[data-save]');
    check(new URL(page.url()).pathname === '/tax/Datev' && await page.getAttribute('#tax-period', 'data-period') === month, 'saving goes back to the export of the month');
  } else {
    await open('/tax/Datev/Settings');
    await picture('datev-settings');
    await open('/tax/Datev/Accounts');
    await picture('datev-accounts');
    await open('/tax/Datev/Account?key=Revenue~export~~~');
    await picture('datev-account');
  }

  await open(address);
  const gaps = await page.locator('[data-gap]').evaluateAll(rows => rows.map(r => `${r.dataset.gap} ${r.dataset.gapKey ?? ''}`.trim()));
  check(gaps.length === 0, `nothing is missing for ${month}${gaps.length ? ` (${gaps.join(', ')})` : ''}`);
  const bookings = Number(await page.getAttribute('#datev-preview', 'data-bookings'));
  check(bookings > 0, `${month} has ${bookings} bookings`);
  await fits('the preview');
  await picture('datev-preview');

  // exported, loaded, and not taken again
  await go('#datev-export button[type="submit"]');
  await fits('the exports');
  const row = page.locator(`[data-export][data-from="${month}-01"]`).first();
  check(Number(await row.getAttribute('data-bookings')) === bookings, 'the export is in the list with its bookings');
  check(await page.getAttribute('#datev-preview', 'data-bookings') === '0', 'the month has nothing left to export');
  await picture('datev-exported');
  await picture('datev-exports', '#datev-exports');
  const [download] = await Promise.all([page.waitForEvent('download'), row.locator('[data-export-file]').click()]);
  check(/^DATEV_\d{8}_\d{8}\.zip$/.test(download.suggestedFilename()), `the file is called ${download.suggestedFilename()}`);
  const files = unzip(fs.readFileSync(await download.path()));
  const batch = [...files].filter(([name]) => name.startsWith('EXTF_Buchungsstapel_'));
  const lines = batch.flatMap(([, content]) => content.toString('latin1').split('\r\n').filter(Boolean).slice(2));
  check(batch.length === 1 && batch[0][1].toString('latin1').startsWith('"EXTF";700;21;'), `the ZIP holds the batch (${batch.map(([name]) => name).join()})`);
  check(lines.length === bookings, `the batch has the ${bookings} bookings (${lines.length})`);
  check([...files.keys()].some(name => /^Belege\/.+\.pdf$/.test(name)), 'and the papers');
}

/** The month <paramref name="back"/> months before this one, as an address writes it. */
function monthOf(back) {
  const now = new Date();
  const day = new Date(now.getFullYear(), now.getMonth() - back, 1);
  return `${day.getFullYear()}-${String(day.getMonth() + 1).padStart(2, '0')}`;
}

/** The files of a ZIP by its directory: name and content. */
function unzip(zip) {
  const files = new Map();
  const end = zip.lastIndexOf(Buffer.from([0x50, 0x4b, 5, 6]));
  let at = zip.readUInt32LE(end + 16);
  for (let i = zip.readUInt16LE(end + 10); i > 0; i--) {
    const [method, size, nameLength, extra, comment, local] = [zip.readUInt16LE(at + 10), zip.readUInt32LE(at + 20), zip.readUInt16LE(at + 28), zip.readUInt16LE(at + 30), zip.readUInt16LE(at + 32), zip.readUInt32LE(at + 42)];
    const start = local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28);
    const content = zip.subarray(start, start + size);
    files.set(zip.toString('utf8', at + 46, at + 46 + nameLength), method === 8 ? zlib.inflateRawSync(content) : content);
    at += 46 + nameLength + extra + comment;
  }
  return files;
}
