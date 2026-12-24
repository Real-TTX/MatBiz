// Invoices of suppliers (W-04): an order is placed and its goods come in; the supplier's XRechnung is uploaded and finds supplier, order and a match without deviation; it is
// approved and paid in two parts; the chain shows order, goods receipt and invoice. A second invoice bills more than was ordered: it is approved only with a reason. A credit
// note of the supplier takes it back and is offset. The same file once more leads to the invoice that is there. In 1360 px and in 390 px; each run brings a supplier, an item and
// papers of its own.

/** The README pictures of this flow (shots.mjs). */
export const shots = [
  { name: 'supplier-invoices', path: '/purchasing/Invoices', width: 1360 },
  { name: 'payables', path: '/purchasing/Payables', width: 1360 },
  { name: 'supplier-invoices-phone', path: '/purchasing/Invoices', width: 390 },
];

const invoices = '/purchasing/Invoices';

export default async function supplierInvoices({ page, base, view, check, shot, noOverflow, look }) {
  const go = selector => Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), page.click(selector)]);
  const text = async selector => ((await page.textContent(selector)) ?? '').replace(/\s+/g, ' ').trim();
  const state = () => page.getAttribute('[data-doc-state]', 'data-doc-state');
  const id = () => new URL(page.url()).searchParams.get('id');
  const open = async path => {
    const response = await page.goto(base + path, { waitUntil: 'networkidle' });
    check(response?.status() === 200, `${path} answers 200 (${response?.status()})`);
  };
  const confirmed = async selector => {
    await page.click(selector);
    await page.waitForSelector('dialog[open] button[value="ok"]');
    await go('dialog[open] button[value="ok"]');
  };
  /** The page as it is now: nothing wider than the screen, no table cut off, nothing typed in a table; then its picture. */
  const picture = async name => {
    check(await noOverflow(page), `${name} fits ${view.width} px`);
    check(await page.locator('table input:not([type="hidden"]):not([type="checkbox"])').count() === 0, `${name}: nothing is typed inside a table`);
    await tableFits(page, 'main', view, check, name);
    await calm(page);
    await shot('supplier-invoices-' + name);
  };
  const upload = async (name, content, mimeType = 'text/xml') => {
    await open(invoices + '/Import');
    await page.setInputFiles('#invoice-import input[type="file"]', { name, mimeType, buffer: Buffer.from(content, 'utf8') });
    await go('#invoice-import button[type="submit"]');
    check(new URL(page.url()).pathname.endsWith('/Details'), `the draft of ${name} opens (${page.url()})`);
    return id();
  };

  // every page with the data of the demo
  await open(invoices);
  check((await look(page)) === 'airy', `${invoices} has data-look="airy"`);
  const list = await text('[data-supplier-invoices]');
  check(/ER-\d{4}-0041/.test(list) && list.includes('Stadtwerke Alsterbogen'), 'the list has the invoices of the demo');
  const waiting = await text('main a[href*="status=draft"]');
  check(/[1-9]/.test(waiting), `the list says how many wait for a look (${waiting})`);
  await picture('list');
  await go('[data-supplier-invoices] a:has-text("HVS-24263")');
  check(await page.locator('[data-check="match_not_received"]').count() > 0 && await page.locator('[data-check="match_price"]').count() > 0, 'goods that did not come and a price nobody agreed on are both said');
  await picture('demo-deviation');
  await open('/purchasing/Payables');
  await picture('payables');
  await open(invoices + '/Edit');
  await picture('new');
  await open(invoices + '/Import');
  await picture('import');

  // a supplier, an item, an order over three of it; the goods come
  const mark = `${view.width}-${Date.now().toString(36).slice(-5)}`.toUpperCase();
  const supplier = { name: `Studiotechnik Kern ${mark}`, vat: vatId() };
  await open('/contacts/Edit');
  for (const [field, value] of [['Name', supplier.name], ['Street', 'Werkstraße 8'], ['PostalCode', '24118'], ['City', 'Kiel'], ['VatId', supplier.vat], ['Iban', 'DE02120300000000202051']]) {
    await page.locator(`main input[name="${field}"]`).evaluate((input, v) => { input.value = v; }, value);
  }
  await page.evaluate(() => {
    for (const box of document.querySelectorAll('main input[type="checkbox"][name$="IsSupplier"]')) {
      box.checked = true;
      box.dispatchEvent(new Event('change', { bubbles: true }));
    }
  });
  await go('main form button[type="submit"]:not([formaction])');
  const item = `Mikrofonstativ ${mark}`;
  await open('/items/Edit');
  await page.fill('main input[name="Name"]', item);
  await page.fill('main input[name="SalesPrice"]', '79');
  await go('main form button[type="submit"]:not([formaction])');
  const itemId = (await (await page.request.get(`${base}/stock?handler=Items&q=${encodeURIComponent(item)}`)).json()).items[0].value;

  await open('/purchasing/Edit');
  const contacts = (await (await page.request.get(`${base}/purchasing/Edit?handler=Contacts&q=${encodeURIComponent(mark)}`)).json()).items;
  check(contacts.length === 1, `the picker finds the supplier (${JSON.stringify(contacts)})`);
  await Promise.all([page.waitForNavigation({ waitUntil: 'networkidle' }), set(page, '#doc-form [name="Input.ContactId"]', contacts[0].value)]);
  await go('#doc-form [data-doc-add]');
  const order = id();
  const answered = page.waitForResponse(r => r.url().includes('handler=Item'));
  await set(page, '#line-form [name="Line.ItemId"]', itemId);
  await answered;
  await page.waitForTimeout(200);
  await page.fill('#line-form [name="Line.Quantity"]', '3');
  await page.fill('#line-form [name="Line.UnitPrice"]', '40');
  await go('#line-form [data-line-save]');
  await open(`/purchasing/Details?id=${order}`);
  await confirmed('form[data-action="place"] button[data-confirm]');
  const orderNumber = (await text('h1')).replace('Bestellung ', '');
  await open(`/purchasing/Receive?id=${order}`);
  await go('[data-receive-all]');
  const receipt = (await text('h1')).match(/[A-Z]+-\d{4}-\d{4}/)?.[0];
  check(Boolean(receipt), `the goods are booked in (${receipt})`);

  // written from the order: what came is proposed
  await open(`${invoices}/FromOrder?order=${order}`);
  check((await text('#invoice-from-order')).includes(receipt), 'what came of the order can be billed');
  await picture('from-order');

  // the paper of the supplier: found, matched, nothing to say against it
  const number = `SK-${mark}`;
  const first = paper({ number, supplier, order: orderNumber, item, quantity: 3, price: 40 });
  const invoice = await upload(`${number}.xml`, first);
  check((await text('main')).includes(supplier.name), 'the supplier is found by its VAT id');
  check((await text('[data-doc-field="orderReference"]')).includes(orderNumber), 'the order is named');
  check(await page.locator('[data-checks-ok]').count() === 1, `nothing speaks against it (${await text('[data-invoice-checks]')})`);
  check((await text('[data-doc-mark]')).includes('Passt zur Bestellung'), `its line fits the order (${await text('[data-doc-mark]')})`);
  await picture('draft');
  await go('[data-doc-mark] a');
  check((await text('[data-match-result]')).length > 0, 'the page of a line says how it fits');
  await picture('match');
  await go('[data-match-save]');
  await open(`${invoices}/Edit?id=${invoice}`);
  await picture('editor');
  await go('#doc-form tbody tr[data-doc-line-id] [data-doc-line-link]');
  await picture('line');

  // the same file again is no second invoice
  check(await upload(`${number}-kopie.xml`, first) === invoice, 'the same file leads to the invoice that is there');

  // approved: it has our number, then a part is paid and the rest
  await confirmed('form[data-action="approve"] button[data-confirm]');
  check(await state() === 'approved', `the invoice is approved (${await state()})`);
  const ours = (await text('main')).match(/ER-\d{4}-\d{4}/)?.[0];
  check(Boolean(ours), `it has our number (${ours})`);
  await picture('approved');
  const original = await page.request.get(base + (await page.getAttribute('[data-doc-original]', 'href')));
  check((await original.body()).toString('utf8') === first && (original.headers()['content-disposition'] ?? '').startsWith('attachment'), 'the original is the file as it came, as a download');
  await go('a[href*="/purchasing/Pay?id="]');
  check(await page.inputValue('[name="Amount"]') === '142,80', `what is open is proposed (${await page.inputValue('[name="Amount"]')})`);
  await page.fill('[name="Amount"]', '1000');
  await go('#supplier-pay button[type="submit"]');
  check(await page.locator('#supplier-pay').count() === 1, 'more than is open cannot be paid');
  await page.fill('[name="Amount"]', '42,80');
  await picture('pay');
  await go('#supplier-pay button[type="submit"]');
  check(await state() === 'partiallyPaid', `a part is paid (${await state()})`);
  await go('a[href*="/purchasing/Pay?id="]');
  check(await page.inputValue('[name="Amount"]') === '100,00', `the rest is proposed (${await page.inputValue('[name="Amount"]')})`);
  await go('#supplier-pay button[type="submit"]');
  check(await state() === 'paid', `the invoice is paid (${await state()})`);
  await picture('paid');
  await go('[data-reverse]');
  await picture('reverse');

  // the chain: order, goods receipt, invoice of the supplier, from every side
  await open(`${invoices}/Details?id=${invoice}`);
  const chain = await text('main');
  check(chain.includes(orderNumber) && chain.includes(receipt), `the invoice knows the order and the goods receipt (${orderNumber}, ${receipt})`);
  await open(`/purchasing/Details?id=${order}`);
  check((await text('main')).includes(ours), 'the order knows the invoice');
  await open(`/purchasing/OrderInvoices?id=${order}`);
  check((await text('[data-billed]')).startsWith('3'), `three are billed (${await text('[data-billed]')})`);
  await picture('order-tab');

  // billed twice: a reason is asked for
  const more = await upload(`${number}-2.xml`, paper({ number: `${number}-2`, supplier, order: orderNumber, item, quantity: 1, price: 40 }));
  check(await page.locator('[data-check^="match_"]').count() > 0, `more is billed than was ordered (${await text('[data-invoice-checks]')})`);
  await picture('deviation');
  await page.fill('form[data-action="approve"] [name="reason"]', 'Nachlieferung telefonisch vereinbart');
  await confirmed('form[data-action="approve"] button[data-confirm]');
  check(await state() === 'approved' && (await text('[data-checks-reason]')).includes('Nachlieferung'), 'it is approved with its reason');

  // the supplier takes it back: a credit note, set off against the invoice
  await upload(`${number}-g.xml`, paper({ number: `${number}-G`, type: '381', preceding: `${number}-2`, supplier, item, quantity: 1, price: 40 }));
  check(new URL(page.url()).pathname === '/purchasing/CreditNotes/Details', 'a credit note is a document of its own');
  if (await page.locator('form[data-action="approve"] [name="reason"]').count() > 0) {
    await page.fill('form[data-action="approve"] [name="reason"]', 'Gutschrift zur Nachlieferung');
  }
  await picture('credit-note');
  await confirmed('form[data-action="approve"] button[data-confirm]');
  check(/EG-\d{4}-\d{4}/.test(await text('main')), 'the credit note has a number of its own');
  await go('a[href*="/purchasing/Offset?id="]');
  await picture('offset');
  await go('#supplier-offset button[type="submit"]');
  await open(`${invoices}/Details?id=${more}`);
  check(await state() === 'paid', `the credit settles the invoice (${await state()})`);

  // a PDF without data is read by a process of its own: its number and its total are proposed; one that cannot be read is a draft all the same
  const scan = `PDF-${mark}`;
  const started = Date.now();
  await upload(`${scan}.pdf`, pdf([`${supplier.name.replace('ß', 'ss')}, USt-IdNr. ${supplier.vat}`, `Rechnungsnummer: ${scan}`, 'Rechnungsdatum: 10.06.2026', 'Gesamtbetrag 119,00 EUR']), 'application/pdf');
  console.log(`  a PDF was taken in after ${Date.now() - started} ms`);
  check((await text('main')).includes(scan) && (await text('main')).includes(supplier.name), 'the number and the supplier are read from a PDF');
  await picture('pdf');
  await upload(`${scan}-kaputt.pdf`, `%PDF-1.7\n${scan}\nnothing`, 'application/pdf');
  check(await page.locator('[data-check="not_read"]').count() === 1, 'a PDF nobody can read is a draft that says so');

  // the supplier has its tab
  await open(`/purchasing/SupplierInvoices?id=${contacts[0].value}`);
  check((await text('main')).includes(number), 'the tab of the supplier has its invoices');
  await picture('supplier-tab');
}

/** A German VAT id of this run with its check digit (ISO 7064, MOD 11,10). */
function vatId() {
  const digits = String(10000000 + Math.floor(Math.random() * 89999999));
  let product = 10;
  for (const digit of digits) {
    const sum = (Number(digit) + product) % 10 || 10;
    product = (2 * sum) % 11;
  }

  const last = 11 - product;
  return `DE${digits}${last === 10 ? 0 : last}`;
}

/** The invoice of a supplier over one line as an XRechnung (CII), of today. */
function paper({ number, type = '380', preceding, supplier, order, item, quantity, price }) {
  const now = new Date();
  const today = [now.getFullYear(), now.getMonth() + 1, now.getDate()].map(n => String(n).padStart(2, '0')).join('');
  const day = `<udt:DateTimeString format="102">${today}</udt:DateTimeString>`;
  const net = quantity * price;
  const tax = Math.round(net * 19) / 100;
  const money = value => value.toFixed(2);
  return `<?xml version="1.0" encoding="UTF-8"?>
<rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100" xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:udt="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
<rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext>
<rsm:ExchangedDocument><ram:ID>${number}</ram:ID><ram:TypeCode>${type}</ram:TypeCode><ram:IssueDateTime>${day}</ram:IssueDateTime></rsm:ExchangedDocument>
<rsm:SupplyChainTradeTransaction>
<ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>1</ram:LineID></ram:AssociatedDocumentLineDocument><ram:SpecifiedTradeProduct><ram:Name>${item}</ram:Name></ram:SpecifiedTradeProduct><ram:SpecifiedLineTradeAgreement><ram:NetPriceProductTradePrice><ram:ChargeAmount>${money(price)}</ram:ChargeAmount></ram:NetPriceProductTradePrice></ram:SpecifiedLineTradeAgreement><ram:SpecifiedLineTradeDelivery><ram:BilledQuantity unitCode="H87">${quantity}</ram:BilledQuantity></ram:SpecifiedLineTradeDelivery><ram:SpecifiedLineTradeSettlement><ram:ApplicableTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>S</ram:CategoryCode><ram:RateApplicablePercent>19</ram:RateApplicablePercent></ram:ApplicableTradeTax><ram:SpecifiedTradeSettlementLineMonetarySummation><ram:LineTotalAmount>${money(net)}</ram:LineTotalAmount></ram:SpecifiedTradeSettlementLineMonetarySummation></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem>
<ram:ApplicableHeaderTradeAgreement><ram:SellerTradeParty><ram:Name>${supplier.name}</ram:Name><ram:PostalTradeAddress><ram:PostcodeCode>24118</ram:PostcodeCode><ram:LineOne>Werkstraße 8</ram:LineOne><ram:CityName>Kiel</ram:CityName><ram:CountryID>DE</ram:CountryID></ram:PostalTradeAddress><ram:SpecifiedTaxRegistration><ram:ID schemeID="VA">${supplier.vat}</ram:ID></ram:SpecifiedTaxRegistration></ram:SellerTradeParty><ram:BuyerTradeParty><ram:Name>Klangwerk HiFi GmbH</ram:Name></ram:BuyerTradeParty>${order ? `<ram:BuyerOrderReferencedDocument><ram:IssuerAssignedID>${order}</ram:IssuerAssignedID></ram:BuyerOrderReferencedDocument>` : ''}</ram:ApplicableHeaderTradeAgreement>
<ram:ApplicableHeaderTradeDelivery><ram:ActualDeliverySupplyChainEvent><ram:OccurrenceDateTime>${day}</ram:OccurrenceDateTime></ram:ActualDeliverySupplyChainEvent></ram:ApplicableHeaderTradeDelivery>
<ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode><ram:SpecifiedTradeSettlementPaymentMeans><ram:TypeCode>58</ram:TypeCode><ram:PayeePartyCreditorFinancialAccount><ram:IBANID>DE02120300000000202051</ram:IBANID></ram:PayeePartyCreditorFinancialAccount></ram:SpecifiedTradeSettlementPaymentMeans><ram:ApplicableTradeTax><ram:CalculatedAmount>${money(tax)}</ram:CalculatedAmount><ram:TypeCode>VAT</ram:TypeCode><ram:BasisAmount>${money(net)}</ram:BasisAmount><ram:CategoryCode>S</ram:CategoryCode><ram:RateApplicablePercent>19</ram:RateApplicablePercent></ram:ApplicableTradeTax><ram:SpecifiedTradeSettlementHeaderMonetarySummation><ram:LineTotalAmount>${money(net)}</ram:LineTotalAmount><ram:TaxBasisTotalAmount>${money(net)}</ram:TaxBasisTotalAmount><ram:TaxTotalAmount currencyID="EUR">${money(tax)}</ram:TaxTotalAmount><ram:GrandTotalAmount>${money(net + tax)}</ram:GrandTotalAmount><ram:DuePayableAmount>${money(net + tax)}</ram:DuePayableAmount></ram:SpecifiedTradeSettlementHeaderMonetarySummation>${preceding ? `<ram:InvoiceReferencedDocument><ram:IssuerAssignedID>${preceding}</ram:IssuerAssignedID></ram:InvoiceReferencedDocument>` : ''}</ram:ApplicableHeaderTradeSettlement>
</rsm:SupplyChainTradeTransaction>
</rsm:CrossIndustryInvoice>
`;
}

/** A PDF of one page with `lines` of plain letters. */
function pdf(lines) {
  const content = `BT /F1 11 Tf 14 TL 50 800 Td\n${lines.map(line => `(${line}) Tj T*\n`).join('')}ET`;
  const objects = [
    '<</Type /Catalog /Pages 2 0 R>>',
    '<</Type /Pages /Kids [3 0 R] /Count 1>>',
    '<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources <</Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>>> /Contents 4 0 R>>',
    `<</Length ${content.length}>>\nstream\n${content}\nendstream`,
  ];
  let file = '%PDF-1.7\n';
  const offsets = objects.map((object, i) => {
    const at = file.length;
    file += `${i + 1} 0 obj\n${object}\nendobj\n`;
    return at;
  });
  const xref = file.length;
  return `${file}xref\n0 5\n0000000000 65535 f \n${offsets.map(o => `${String(o).padStart(10, '0')} 00000 n \n`).join('')}trailer\n<</Size 5 /Root 1 0 R>>\nstartxref\n${xref}\n%%EOF`;
}

/** Sets `value` in a field as a person or its picker does. */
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

/** At 1360 px no table of `scope` is wider than its card, and no amount breaks into two lines; at 390 px nothing of a table is cut off. */
async function tableFits(page, scope, view, check, name) {
  if (view.width < 720) {
    const cut = await page.evaluate(sel => [...document.querySelectorAll(`${sel} table`)].flatMap(table => {
      const right = (table.closest('.mat-table-wrap') ?? table.parentElement).getBoundingClientRect().right;
      return [...table.querySelectorAll('td *')].filter(e => e.getBoundingClientRect().width > 1 && e.getBoundingClientRect().right > right + 1).map(e => e.textContent.trim());
    }), scope);
    check(cut.length === 0, `${name}: nothing is cut off${cut.length ? ` (${cut.join(', ')})` : ''}`);
    return;
  }

  const wrong = await page.evaluate(sel => [...document.querySelectorAll(`${sel} table`)].flatMap(table => {
    const box = (table.closest('.mat-table-wrap') ?? table.parentElement);
    const broken = [...table.querySelectorAll('tbody td.mat-num')].filter(td => {
      const range = document.createRange();
      range.selectNodeContents(td);
      return new Set([...range.getClientRects()].filter(r => r.width > 0).map(r => Math.round(r.top / 8))).size > 1;
    });
    return [...(box.scrollWidth > box.clientWidth + 1 ? [`${box.scrollWidth} of ${box.clientWidth} px`] : []), ...broken.map(td => td.textContent.trim())];
  }), scope);
  check(wrong.length === 0, `${name}: no table is wider than its card, no amount breaks${wrong.length ? ` (${wrong.join(', ')})` : ''}`);
}
