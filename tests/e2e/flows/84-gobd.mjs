// Closing months and the tax audit (S-03): the check of the next month, a gap in the numbers that gets a reason, its closing, an invoice dated in it that can no longer be issued, the chain of the closed months, the procedure documentation with what the company
// adds, and the export for an auditor with its manifest. The view of 390 px closes: it is the last one, and
// a closed month takes no document of the other flows any more (76-tax writes into months before this one).
import crypto from 'node:crypto';
import fs from 'node:fs';
import zlib from 'node:zlib';

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'tax-locks', path: '/tax/Locks', width: 1360 },
  { name: 'tax-locks-phone', path: '/tax/Locks', width: 390 },
];

export default async function gobd({ page, base, view, check, shot, noOverflow, look }) {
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

  // the month is closed only in the view of the phone: its pages are looked at on a desktop too
  const both = async (name, selector) => {
    await picture(name, selector);
    await page.setViewportSize({ width: 1360, height: 900 });
    check(await noOverflow(page), `${name} fits 1360 px too`);
    await picture(`wide-${name}`, selector);
    await page.setViewportSize({ width: view.width, height: view.height });
  };

  await open('/tax/Locks');
  check((await look(page)) === 'airy', 'the page has the look of the app');
  let month = await page.getAttribute('#tax-lock-next', 'data-month');
  check(/^\d{4}-\d{2}$/.test(month ?? ''), `the next month to close is named (${month})`);
  await picture('locks-start');
  if (!phone) {
    check(await page.locator('#tax-lock-form').count() === 0, 'nothing is closed before the check');
    await go('#tax-lock-check button');
    await fits('the checked month');
    check(await page.locator('#tax-lock-form').count() === 1, 'a month without a finding can be closed');
    await picture('locks-checked');
  } else {
    // the numbers of this year can only jump in a month of this year: the months of last year are closed first, but not early in a year, when other flows still write into them
    const year = String(new Date().getFullYear());
    for (let i = 0; new Date().getMonth() >= 2 && month.slice(0, 4) < year && i < 24; i++) {
      await go('#tax-lock-check button');
      await page.click('#tax-lock-form button');
      await page.waitForSelector('dialog[open] button[value="ok"]');
      await go('dialog[open] button[value="ok"]');
      await page.goto(base + '/tax/Locks', { waitUntil: 'networkidle' });
      month = await page.getAttribute('#tax-lock-next', 'data-month');
    }

    // the draft is written before its month is closed
    const draft = await draftIn(page, base, go, `${month}-10`);
    check(!!draft, `a draft dated in ${month} is written`);

    let second = null;

    // the numbers jump: the page asks first, and the next invoice leaves a gap behind it
    const gap = month.slice(0, 4) === year;
    if (gap) {
      await open('/Settings/Numbers/Edit?key=invoicing.invoice');
      const save = 'form:has([name="Next"]) button[type="submit"]:not([formaction])';
      const now = Number((await page.locator('.mat-field:has([name="Next"])').textContent()).match(/\d+/)[0]);
      await page.fill('[name="Next"]', String(now + 2));
      await go(save);
      check(await page.locator('#number-skip').count() === 1, 'a jump over numbers asks first');
      await fits('the question about the gap');
      await both('numbers-skip');
      await page.check('#number-skip input');
      await go(save);
      await open(`/invoicing/Invoices/Details?id=${await draftIn(page, base, go, `${month}-11`)}`);
      await page.locator('form[data-action="issue"] button').first().click();
      await page.waitForSelector('dialog[open] button[value="ok"]');
      await go('dialog[open] button[value="ok"]');
      check(await page.locator('form[data-action="issue"]').count() === 0, 'the invoice after the gap is issued');
      second = (await page.textContent('main')).match(/RE-\d{4}-\d{4}/)[0];
      check(second.endsWith(String(now + 2).padStart(4, '0')), `it has the number after the gap (${second})`);

      await open('/tax/Locks');
      await go('#tax-lock-check button');
      check(await page.locator('#tax-lock-form').count() === 0, 'a month with a gap cannot be closed');
      await both('locks-gap');
      await go('[data-check="numbers"] [data-confirm-findings]');
      await fits('the form for a reason');
      await page.fill('[name="Reason"]', 'Nummern beim Umstieg \u00fcbersprungen.');
      await both('confirm');
      await go('#tax-confirm button[type="submit"]');
      check(await page.locator('[data-check="numbers"] [data-confirmation]').count() === 1, 'the gap has its reason');
    }

    await open('/tax/Locks');
    await go('#tax-lock-check button');
    await fits('the checked month');
    const points = await page.locator('#tax-lock-next [data-check]').evaluateAll(rows => rows.map(r => [r.dataset.check, r.dataset.passed]));
    check(JSON.stringify(points) === JSON.stringify([['numbers', 'true'], ['hashes', 'true'], ['papers', 'true'], ['cases', 'true'], ['drafts', 'false']]), `the check names every point, the draft too (${JSON.stringify(points)})`);
    await picture('locks-checked');
    await page.click('#tax-lock-form button');
    await page.waitForSelector('dialog[open] button[value="ok"]');
    check((await page.textContent('dialog[open] button[value="ok"]')).trim() === 'Festschreiben', 'the button of the question says what it does');
    await shot('locks-confirm');
    await go('dialog[open] button[value="ok"]');
    check(await page.getAttribute('#tax-locked-until', 'data-until') === month, `${month} is closed`);
    check(await page.locator(`[data-lock="${month}"]`).count() === 1, 'it stands in the list');

    // the invoice dated in it can no longer be issued
    await open(`/invoicing/Invoices/Details?id=${draft}`);
    const issue = page.locator('form[data-action="issue"] button').first();
    if (await issue.count() && await issue.isEnabled()) {
      await issue.click();
      await page.waitForSelector('dialog[open] button[value="ok"]');
      await go('dialog[open] button[value="ok"]');
    }
    check((await page.textContent('main')).includes('festgeschrieben') && await page.locator('form[data-action="issue"]').count() === 1, 'the invoice of the closed month cannot be issued, and the page says why');
    await both('locked-invoice');

    await open('/tax/Locks');
    await go('#tax-lock-verify-run');
    check(await page.getAttribute('#tax-lock-verify', 'data-passed') === 'true', 'the closed months are unchanged');
    check(await page.getAttribute('#tax-lock-verify', 'data-files') === 'true', 'and their files are there');
    await both('locks');

    // what the bank booked in it is assigned today, and the page says so
    if (second) {
      const booked = `20.${month.slice(5)}.${month.slice(0, 4)}`;
      const paid = 'Zahlung ohne Nummer';
      await open('/Settings/Modules');
      if (!await page.locator('main form[data-module="bank"] input[type="checkbox"]').isChecked()) {
        await go('main form[data-module="bank"] .mat-switch');
      }
      await open('/bank/Import');
      const statement = `Buchungstag;Beguenstigter/Zahlungspflichtiger;Kontonummer/IBAN;Verwendungszweck;Betrag;Waehrung\r\n${booked};Kasse Nord;;${paid};50,00;EUR\r\n`;
      await page.setInputFiles('input[type="file"][name="file"]', { name: 'umsaetze.csv', mimeType: 'text/csv', buffer: Buffer.from(statement, 'utf8') });
      await go('#bank-import button[type="submit"]');
      await go('#bank-import-do');
      await go(`[data-movements] tbody tr:has-text("${paid}") a`);
      await go('[data-movement-assign]');
      await page.locator(`[data-choice="${second}"] input`).check();
      await go('#bank-assign-choose .mat-btn--primary');
      check((await page.textContent('[data-assign-later]')).includes(booked), 'the page says that it is booked today and counts as paid then');
      await both('assign-later');
      await go('#bank-assign-do');
      await go(`main a:has-text("${second}")`);
      await go('main .mat-tab:has-text("Zahlungen")');
      check((await page.textContent('main')).includes(booked), 'the invoice shows the day it was paid');
      await both('paid-later');
    }
  }

  // the return says it too
  await open(`/tax?period=${month}&check=true`);
  check(await page.getAttribute('#tax-lock', 'data-closed') === String(phone), 'the return says whether its month is closed');
  check(await page.getAttribute('#tax-check [data-check="hashes"]', 'data-passed') === 'true', 'the check of the return knows the hashes');
  await picture('return', '#tax-check');

  await open('/tax/Retention');
  check(await page.locator('#retention-rules [data-rule]').count() === 3 && await page.locator('#retention-years [data-year]').count() > 0, 'the periods and the years are there');
  await picture('retention');

  // the procedure documentation
  await open('/tax/AuditExport');
  await go('#tax-procedure-open');
  await fits('the procedure documentation');
  if (!phone) {
    check(await page.getAttribute('#procedure-control', 'data-missing') === 'true', 'it says what the company has to add');
    await go('#procedure-control [data-section-edit]');
    await fits('the form of a section');
    await page.fill('[name="Text"]', 'Die Buchhaltung pr\u00fcft jede Rechnung.\nDie Gesch\u00e4ftsf\u00fchrung schreibt den Monat fest.');
    await picture('procedure-text');
    await go('#procedure-text button[type="submit"]');
    check(await page.getAttribute('#procedure-control', 'data-missing') === 'false', 'the addition is in it');
  }
  const before = Number(await page.getAttribute('#procedure-current', 'data-version'));
  await go('#procedure-generate button');
  check(Number(await page.getAttribute('#procedure-current', 'data-version')) === before + 1, 'a version is made');
  await picture('procedure');
  await picture('procedure-roles', '#procedure-roles');
  const pdf = await download(page, '[data-version-file] >> nth=0');
  check(pdf.subarray(0, 5).toString() === '%PDF-', 'the version is a PDF');
  check(crypto.createHash('sha256').update(pdf).digest('hex') === await page.locator('[data-sha256]').first().getAttribute('data-sha256'), 'its hash is the one that is noted');

  // the export for an auditor
  await open('/tax/AuditExport');
  if (!phone && await page.locator('#audit-role button').count() === 1) {
    await go('#audit-role button');
    check(await page.locator('#audit-role').count() === 0, 'the role for the auditor is made once');
  }
  const [year, number] = month.split('-').map(Number);
  await page.fill('[name="From"]', `${month}-01`);
  await page.fill('[name="To"]', new Date(Date.UTC(year, number, 0)).toISOString().slice(0, 10));
  await picture('audit-form');
  await go('#audit-export button[type="submit"]');
  await fits('the exports');
  for (let i = 0; i < 60 && await page.locator('[data-export]').first().getAttribute('data-state') !== 'Done'; i++) {
    await page.waitForTimeout(1000);
    await page.goto(base + '/tax/AuditExport', { waitUntil: 'networkidle' });
  }
  check(await page.locator('[data-export]').first().getAttribute('data-state') === 'Done', 'the export is written in the background');
  await picture('audit');
  const files = unzip(await download(page, '[data-export-file] >> nth=0'));
  const manifest = files.get('sha256.txt').toString('utf8').trim().split('\n').map(line => [line.slice(66), line.slice(0, 64)]);
  check(manifest.length === files.size - 1 && manifest.every(([name, hash]) => crypto.createHash('sha256').update(files.get(name)).digest('hex') === hash), `the list has the hash of every file (${files.size})`);
  check(files.has('README.txt') && files.has('data/documents.csv') && [...files.keys()].some(name => name.startsWith('documents/') && name.endsWith('.pdf')) && [...files.keys()].some(name => name.startsWith('procedure/')), 'tables, papers, description and documentation are in it');
}

/** A draft of an invoice of the day, through the pages; answers with its id. */
async function draftIn(page, base, go, day) {
  const invoices = '/invoicing/Invoices';
  await page.goto(`${base}${invoices}/Edit`, { waitUntil: 'networkidle' });
  const contacts = await (await page.request.get(`${base}${invoices}/Edit?handler=Contacts&q=Hafenblick`)).json();
  const contact = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick')).value;
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contact)]);
  await set(page, '#doc-form [name="Input.DocumentDate"]', day);
  await set(page, '#doc-form [name="Input.SupplyDate"]', day);
  await go('#doc-form [data-doc-add]');
  const id = new URL(page.url()).searchParams.get('id');
  await page.fill('#line-form [name="Line.Name"]', 'Beratung');
  await page.fill('#line-form [name="Line.Quantity"]', '1');
  await page.fill('#line-form [name="Line.UnitPrice"]', '90');
  await go('#line-form [data-line-save]');
  return id;
}

/** Sets a field and says so to the page: also one a picker or a calendar hides. */
async function set(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}

async function download(page, selector) {
  const [file] = await Promise.all([page.waitForEvent('download'), page.click(selector)]);
  return fs.readFileSync(await file.path());
}

/** The files of a ZIP, from its directory at the end. */
function unzip(bytes) {
  const files = new Map();
  const end = bytes.lastIndexOf(Buffer.from([0x50, 0x4b, 5, 6]));
  let at = bytes.readUInt32LE(end + 16);
  for (let i = bytes.readUInt16LE(end + 10); i > 0; i--) {
    const [method, size, name, extra, comment, local] = [bytes.readUInt16LE(at + 10), bytes.readUInt32LE(at + 20), bytes.readUInt16LE(at + 28), bytes.readUInt16LE(at + 30), bytes.readUInt16LE(at + 32), bytes.readUInt32LE(at + 42)];
    const start = local + 30 + bytes.readUInt16LE(local + 26) + bytes.readUInt16LE(local + 28);
    const content = bytes.subarray(start, start + size);
    files.set(bytes.subarray(at + 46, at + 46 + name).toString('utf8'), method === 0 ? content : zlib.inflateRawSync(content));
    at += 46 + name + extra + comment;
  }
  return files;
}
