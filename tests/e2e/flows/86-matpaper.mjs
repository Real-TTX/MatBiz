// Filing in MatPaper (C-07) with a small MatPaper inside this process (127.0.0.1, a free port): connect with address and key, "Prüfen", issue an invoice, its file is filed
// ("Abgelegt") with title, contact, type and tag; receipts marked over there are fetched, opened, postponed, done and captured as an incoming invoice; "Bisherige Belege
// ablegen" over a period. In 1360 px and in 390 px; at the end MatPaper is disconnected again, so no other flow meets it.
import http from 'node:http';
import { createHash } from 'node:crypto';

const connection = '/Settings/Connections/MatPaper';
const key = 'mp_only-for-this-flow';
const invoices = '/invoicing/Invoices';

/** The API of MatPaper as far as MatBiz uses it (its docs/API.md). */
function startPaper() {
  const paper = { asked: [], uploads: [], documents: [], next: 912, canWrite: true };
  const pdf = title => Buffer.from(`%PDF-1.4\n% ${title}\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n`, 'latin1');
  paper.put = (title, correspondent, gross) => paper.documents.push({
    id: ++paper.next, title, correspondent, gross, tags: ['MatBiz'], reviewed: true, fileName: title.toLowerCase().replace(/[^a-z0-9]+/g, '-') + '.pdf', content: pdf(title),
  });
  const json = (response, body, status = 200) => {
    response.writeHead(status, { 'Content-Type': 'application/json' });
    response.end(JSON.stringify(body));
  };
  const server = http.createServer((request, response) => {
    const parts = [];
    request.on('data', part => parts.push(part));
    request.on('end', () => {
      const url = new URL(request.url, 'http://paper');
      const path = url.pathname.replace('/api/v1/', '');
      paper.asked.push({ path: `${request.method} ${path}`, key: request.headers.authorization });
      if (request.headers.authorization !== `Bearer ${key}`) {
        json(response, { errors: { '': 'A personal key is required.' } }, 401);
      } else if (path === 'me') {
        json(response, { id: 7, username: 'matbiz', displayName: 'MatBiz', role: 'user', isAdmin: false, canWrite: paper.canWrite, keyName: 'ERP', features: ['documents'], archiveNumbers: {} });
      } else if (path === 'storage-locations') {
        json(response, [{ id: 1, name: 'Lokal', isDefault: true, kind: 'local' }, { id: 3, name: 'NAS im Büro', isDefault: false, kind: 'smb' }]);
      } else if (path === 'document-types') {
        json(response, [{ id: 1, name: 'Rechnung', matchPattern: null, documentCount: 4 }]);
      } else if (path === 'documents' && request.method === 'POST') {
        const body = Buffer.concat(parts).toString('latin1');
        const boundary = '--' + request.headers['content-type'].match(/boundary="?([^";]+)/)[1];
        const fields = {};
        let file = null;
        for (const part of body.split(boundary).slice(1, -1)) {
          const cut = part.indexOf('\r\n\r\n');
          const name = part.slice(0, cut).match(/name="?([^";\r\n]+)/)[1];
          const value = part.slice(cut + 4, -2);
          if (name === 'file') {
            file = Buffer.from(value, 'latin1');
          } else {
            fields[name] = Buffer.from(value, 'latin1').toString('utf8');
          }
        }

        const hash = createHash('sha256').update(file).digest('hex');
        const twin = paper.uploads.find(u => u.hash === hash);
        if (!twin) {
          paper.uploads.push({ id: ++paper.next, hash, fields, isPdf: file.subarray(0, 4).toString() === '%PDF' });
        }

        json(response, { documents: [{ name: fields.title, status: twin ? 'duplicate' : 'created', id: (twin ?? paper.uploads.at(-1)).id }], failed: [] }, twin ? 200 : 201);
      } else if (path === 'documents') {
        const found = paper.documents.filter(d => d.tags.includes(url.searchParams.get('tag')));
        json(response, {
          items: found.map(d => ({
            id: d.id, title: d.title, date: '2026-12-18', added: '2026-12-19T09:00:00Z', modified: '2026-12-19T09:05:00Z', correspondent: { id: 4, name: d.correspondent }, documentType: { id: 1, name: 'Rechnung' },
            tags: d.tags.map(name => ({ id: 1, name, color: '#888888' })), review: 'reviewed', fileName: d.fileName, contentType: 'application/pdf', fileSize: d.content.length, pageCount: 1,
            contentHash: createHash('sha256').update(d.content).digest('hex'), processing: 'done',
            invoice: { number: 'RE-' + d.id, net: d.gross / 1.19, tax: d.gross - d.gross / 1.19, gross: d.gross, currency: 'EUR', dueDate: '2027-01-15', fromEInvoice: false, hasXml: false, sellerVatId: null, sellerIban: null },
          })),
          total: found.length, page: 1, pageSize: 500,
        });
      } else if (/^documents\/\d+\/file$/.test(path)) {
        const found = paper.documents.find(d => d.id === Number(path.split('/')[1]));
        response.writeHead(200, { 'Content-Type': 'application/pdf', 'Content-Disposition': `attachment; filename="${found.fileName}"`, 'Content-Length': found.content.length });
        response.end(found.content);
      } else {
        json(response, { errors: { '': 'There is no such address.' } }, 404);
      }
    });
  });
  return new Promise(resolve => server.listen(0, '127.0.0.1', () => {
    paper.address = `http://127.0.0.1:${server.address().port}`;
    paper.close = () => new Promise(done => { server.close(() => done()); server.closeAllConnections(); });
    resolve(paper);
  }));
}

export default async function matpaper({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => ((await page.textContent(selector)) ?? '').replace(/\s+/g, ' ').trim();
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open]');
    await go('dialog[open] button[value="ok"]');
  };
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
  };
  const picture = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    const cut = await page.locator('main .mat-btn:visible, main .mat-card:visible, main table:visible').evaluateAll(
      (parts, width) => parts.filter(p => p.getBoundingClientRect().right > width + 1).map(p => p.textContent.trim().slice(0, 40)), view.width);
    check(cut.length === 0, `${name} shows everything${cut.length ? ` (${cut.join(', ')})` : ''}`);
    await page.evaluate(() => {
      window.scrollTo(0, 0);
      document.activeElement?.blur();
      document.querySelectorAll('.mat-toast').forEach(toast => toast.remove());
    });
    await page.waitForTimeout(250);
    await shot('matpaper-' + name);
  };

  const paper = await startPaper();
  try {
    // from the card to the page: two fields, then connected
    await open('/Settings/Connections');
    check(await page.locator('[data-connection="matpaper"][data-state="NotConnected"]').count() === 1, 'MatPaper is a card and not connected');
    check((await text('[data-connection="matpaper"]')).includes('Ersetzt das Modul Dokumente'), 'the card says what it replaces');
    check(await page.locator(`a[href="${connection}/Receipts"]`).count() === 0, 'no entry in the menu without a connection');
    await go('[data-connection="matpaper"] .mat-card__foot a');
    check((await look(page)) === 'airy', 'the page has data-look="airy"');
    await page.fill('#paper-form [name="Server"]', paper.address);
    await page.fill('#paper-form [name="Key"]', key);
    await picture('connect');
    await go('#paper-save');
    check((await text('#paper-status')).includes('MatBiz') && (await text('#paper-status')).includes('ERP'), 'the page says whose key it is');
    check(!(await page.content()).includes(key), 'the page does not have the key');
    check((await text('#paper-documents')).includes('Das Modul Dokumente kannst du ausschalten; seine Dateien bleiben.'), 'and that the module Dokumente may go');
    await go('#paper-check');
    await picture('connected');
    await open('/Settings/Connections');
    check(await page.locator('[data-connection="matpaper"][data-state="Connected"]').count() === 1, 'the card says connected');
    await page.locator('[data-connection="matpaper"]').evaluate(e => e.scrollIntoView({ block: 'center' }));
    await shot('matpaper-card');

    // a key that may only read files nothing, and the page says why
    paper.canWrite = false;
    await open(connection);
    await go('#paper-check');
    check((await text('#paper-readonly')).includes('nur lesen'), 'a key that only reads is said');
    check(await page.locator('#paper-backfill').count() === 0, 'and nothing can be filed');
    await picture('readonly');
    paper.canWrite = true;
    await go('#paper-check');
    check(await page.locator('#paper-readonly').count() === 0, 'with a key that writes it is gone');

    // an invoice is issued
    await open(`${invoices}/Edit`);
    const contacts = await (await page.request.get(`${base}${invoices}/Edit?handler=Contacts&q=Hafenblick`)).json();
    const hotel = contacts.items.find(i => i.name.startsWith('Hotel Hafenblick'));
    await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), pick(page, '#doc-form [name="Input.ContactId"]', hotel.value)]);
    await page.fill('#doc-form [name="Input.Subject"]', 'Lautsprecher');
    await go('#doc-form [data-doc-add]');
    const id = new URL(page.url()).searchParams.get('id');
    const item = (await (await page.request.get(`${base}${invoices}/Line?handler=Items&q=A-00142`)).json()).items[0];
    await pick(page, '#line-form [name="Line.ItemId"]', item.value);
    await page.waitForFunction(() => document.querySelector('#line-form [name="Line.ItemNumber"]')?.value === 'A-00142');
    await page.fill('#line-form [name="Line.Quantity"]', '2');
    await go('#line-form [data-line-save]');
    await open(`${invoices}/Details?id=${id}`);
    await confirmed('form[data-action="issue"] button[data-confirm]');
    const number = (await text('h1')).replace('Rechnung ', '');
    check(/^RE-\d{4}-\d{4}$/.test(number), `the invoice is issued (${number})`);

    // the worker comes once a minute
    const row = `#archive-jobs tbody tr:has-text("${number}")`;
    let filed = false;
    for (const until = Date.now() + 150_000; !filed && Date.now() < until;) {
      await page.goto(`${base}${connection}/Jobs`, { waitUntil: 'networkidle' });
      filed = await page.locator(`${row} [data-job="Done"]`).count() === 1;
      if (!filed) {
        await page.waitForTimeout(3000);
      }
    }

    check(filed && (await text(row)).includes('Abgelegt'), `its file is filed (${await text('#archive-jobs')})`);
    const upload = paper.uploads.find(u => u.fields.title.includes(number));
    check(upload?.isPdf && upload.fields.title === `Rechnung ${number} · ${upload.fields.correspondent}` && upload.fields.correspondent.startsWith('Hotel Hafenblick'), `with its title and its contact (${JSON.stringify(upload?.fields)})`);
    check(upload?.fields.type === 'Rechnung' && upload?.fields.tag === 'MatBiz', 'with type and tag');
    await picture('jobs');

    // the history of the invoice says it
    await open(`${invoices}/Details?id=${id}`);
    check((await page.locator('.audit-history').textContent()).includes('In MatPaper abgelegt'), 'the history says "In MatPaper abgelegt"');
    await page.locator('.audit-history').scrollIntoViewIfNeeded();
    await shot('matpaper-history');

    // receipts: none yet, then three
    await open(`${connection}/Receipts`);
    if (await page.locator('#paper-receipts tbody tr').count() === 0) {
      await picture('receipts-empty');
    }

    paper.put(`HiFi-Versand ${view.name}`, 'HiFi-Versand GmbH', 1190);
    paper.put(`Stadtwerke Dezember ${view.name}`, 'Stadtwerke Hamburg', 238.4);
    paper.put(`Reinigung ${view.name}`, 'Glanz und Klar', 89.25);
    await go('#receipts-pull');
    const receipt = name => `#paper-receipts tbody tr:has-text("${name} ${view.name}")`;
    check(await page.locator('#paper-receipts [data-receipt="New"]').count() === 3, 'three receipts are fetched');
    check((await text(receipt('HiFi-Versand'))).includes('1.190,00'), `with their amount (${await text(receipt('HiFi-Versand'))})`);
    const file = await page.request.get(new URL(await page.getAttribute(`${receipt('HiFi-Versand')} a[href*="handler=File"]`, 'href'), base).href);
    check(file.status() === 200 && (await file.body()).subarray(0, 4).toString() === '%PDF', 'the file opens');
    await go(`${receipt('Reinigung')} button[value="Done"]`);
    await go(`${receipt('Stadtwerke Dezember')} button[value="Postponed"]`);
    check((await text(receipt('Reinigung'))).includes('Erledigt') && (await text(receipt('Stadtwerke Dezember'))).includes('Zurückgestellt'), 'one is done, one postponed');
    await picture('receipts');
    await go('#receipts-pull');
    check(await page.locator(receipt('HiFi-Versand')).count() === 1, 'fetched again, nothing is there twice');

    // captured as an incoming invoice
    await go(`${receipt('HiFi-Versand')} form[action*="Take"] button`);
    const draft = page.url();
    check(draft.includes('/purchasing/'), `the draft opens (${draft})`);
    await shot('matpaper-draft');
    await open(`${connection}/Receipts`);
    check(await page.locator(`${receipt('HiFi-Versand')} [data-receipt="Taken"]`).count() === 1 && (await text(receipt('HiFi-Versand'))).includes('Erfasst'), 'the receipt is captured');
    await picture('receipts-captured');

    // opened again it can be captured again: the draft that is there
    await go(`${receipt('HiFi-Versand')} button[value="New"]`);
    await go(`${receipt('HiFi-Versand')} form[action*="Take"] button`);
    check(page.url() === draft, `captured again it is the same draft (${page.url()})`);

    // what was issued before
    await open(connection);
    await go('#paper-backfill');
    await picture('backfill');
    await page.fill('[name="From"]', '2026-12-31');
    await page.fill('[name="To"]', '2026-01-01');
    await go('#backfill-go');
    check((await text('#backfill-form')).includes('Das Ende liegt vor dem Anfang.'), 'a period that ends before it starts is said');
    check(paper.asked.every(a => a.key === `Bearer ${key}`), 'every question had the key');
  } finally {
    await page.goto(base + connection, { waitUntil: 'networkidle' });
    if (await page.locator('#paper-disconnect').count()) {
      await confirmed('#paper-disconnect');
    }

    await paper.close();
  }

  check(await page.locator('#paper-status').count() === 0, 'disconnected');
  check(await page.locator(`a[href="${connection}/Receipts"]`).count() === 0, 'and nothing of it is left in the menu');
}

/** Chooses `value` in a field as its picker does. */
async function pick(page, selector, value) {
  await page.evaluate(([sel, v]) => {
    const input = document.querySelector(sel);
    input.value = v;
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }, [selector, value]);
}
