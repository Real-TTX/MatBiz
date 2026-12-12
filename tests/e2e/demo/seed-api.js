// Demo data of the README screenshots through the REST API: Nordwind Handel GmbH, a trader of new and used hi-fi and of warehouse equipment.
// Everything invented (names, addresses, numbers).
const fs = require('fs');
const path = require('path');
const sharp = require('sharp');
const { base, api, stateDir } = require('./lib');

const ids = {};
async function upload(url, name, type, buf) {
  const fd = new FormData();
  fd.append('file', new Blob([buf], { type }), name);
  const r = await fetch(base + '/api/v1' + url, { method: 'POST', headers: { Authorization: 'Bearer ' + fs.readFileSync(path.join(stateDir, 'apikey.txt'), 'utf8').trim() }, body: fd });
  if (!r.ok) throw new Error(`upload ${url} -> ${r.status} ${(await r.text()).slice(0, 300)}`);
  return r.json();
}

// A product photo drawn as SVG: a turntable / receiver / speaker on a soft studio background.
function photo(kind, hue) {
  const bg = `<defs><radialGradient id="g" cx="50%" cy="40%" r="75%"><stop offset="0" stop-color="hsl(${hue},18%,92%)"/><stop offset="1" stop-color="hsl(${hue},14%,70%)"/></radialGradient>
    <linearGradient id="w" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8a5a32"/><stop offset="1" stop-color="#5b3a1f"/></linearGradient>
    <linearGradient id="m" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#e9e9ea"/><stop offset="1" stop-color="#a9abae"/></linearGradient></defs>
    <rect width="1200" height="900" fill="url(#g)"/><ellipse cx="600" cy="760" rx="470" ry="40" fill="rgba(0,0,0,.18)"/>`;
  let body = '';
  if (kind === 'turntable') {
    body = `<rect x="170" y="330" width="860" height="420" rx="26" fill="url(#w)"/><rect x="200" y="350" width="800" height="370" rx="14" fill="#2b2b2d"/>
      <circle cx="520" cy="535" r="165" fill="#111"/><circle cx="520" cy="535" r="150" fill="#1b1b1b" stroke="#2a2a2a" stroke-width="6"/>
      <circle cx="520" cy="535" r="55" fill="#b8322a"/><circle cx="520" cy="535" r="8" fill="#ddd"/>
      <circle cx="850" cy="420" r="34" fill="url(#m)"/><path d="M850 420 L880 640 L800 690" stroke="#cfd1d4" stroke-width="12" fill="none" stroke-linecap="round"/>
      <rect x="780" y="676" width="50" height="26" rx="4" fill="#cfd1d4"/><circle cx="260" cy="690" r="14" fill="url(#m)"/><circle cx="310" cy="690" r="14" fill="url(#m)"/>`;
  } else if (kind === 'receiver') {
    body = `<rect x="140" y="420" width="920" height="300" rx="16" fill="url(#w)"/><rect x="160" y="438" width="880" height="264" rx="8" fill="url(#m)"/>
      <rect x="200" y="470" width="560" height="110" rx="6" fill="#0d1a24"/><rect x="230" y="500" width="500" height="4" fill="#58b6d8"/>
      <g fill="#7fd0f0">${Array.from({ length: 20 }, (_, i) => `<rect x="${240 + i * 24}" y="520" width="3" height="${i % 4 ? 14 : 26}"/>`).join('')}</g>
      <circle cx="880" cy="525" r="62" fill="#c7c9cc" stroke="#888" stroke-width="4"/><circle cx="880" cy="525" r="40" fill="#b3b5b8"/>
      ${Array.from({ length: 8 }, (_, i) => `<circle cx="${220 + i * 70}" cy="640" r="18" fill="#a5a7aa" stroke="#777" stroke-width="3"/>`).join('')}`;
  } else {
    body = `${[330, 870].map(x => `<rect x="${x - 170}" y="190" width="340" height="560" rx="18" fill="url(#w)"/><rect x="${x - 150}" y="210" width="300" height="520" rx="10" fill="#26221f"/>
      <circle cx="${x}" cy="330" r="55" fill="#141414" stroke="#3a3a3a" stroke-width="8"/><circle cx="${x}" cy="330" r="20" fill="#5c5c5c"/>
      <circle cx="${x}" cy="555" r="115" fill="#141414" stroke="#3a3a3a" stroke-width="10"/><circle cx="${x}" cy="555" r="45" fill="#4a4a4a"/>`).join('')}`;
  }
  return sharp(Buffer.from(`<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="900">${bg}${body}</svg>`)).jpeg({ quality: 86 }).toBuffer();
}

function pdf(title) {
  const text = `BT /F1 24 Tf 72 760 Td (${title}) Tj ET`;
  const objs = ['<< /Type /Catalog /Pages 2 0 R >>', '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>',
    `<< /Length ${text.length} >>\nstream\n${text}\nendstream`, '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>'];
  let out = '%PDF-1.4\n'; const offs = [];
  objs.forEach((o, i) => { offs.push(out.length); out += `${i + 1} 0 obj\n${o}\nendobj\n`; });
  const x = out.length;
  out += `xref\n0 ${objs.length + 1}\n0000000000 65535 f \n` + offs.map(o => String(o).padStart(10, '0') + ' 00000 n \n').join('');
  out += `trailer\n<< /Size ${objs.length + 1} /Root 1 0 R >>\nstartxref\n${x}\n%%EOF\n`;
  return Buffer.from(out, 'latin1');
}

const iso = d => d.toISOString().slice(0, 10);
const daysFromNow = n => iso(new Date(Date.now() + n * 86400000));

(async () => {
  // ---- CRM -------------------------------------------------------------------------------------------------------------------------
  const companies = [
    ['Nordlicht Logistik GmbH', 'logistik', 'a', 'info@nordlicht.example', '040 123456', 'Am Sandtorkai 12', '20457', 'Hamburg'],
    ['Greenfield Software GmbH', 'it', 'b', 'info@greenfield.example', '089 445566', 'Leopoldstraße 88', '80802', 'München'],
    ['Bergmann Maschinenbau AG', 'industrie', 'a', 'kontakt@bergmann-mb.example', '0711 908070', 'Königstraße 5', '70173', 'Stuttgart'],
    ['Klangraum Studio Köln', 'dienstleistung', 'haendler', 'hallo@klangraum.example', '0221 552233', 'Venloer Straße 210', '50823', 'Köln'],
    ['Brückner & Söhne Bau', 'handwerk', 'b', 'buero@brueckner-bau.example', '0351 778899', 'Bautzner Straße 40', '01099', 'Dresden'],
    ['Hotel Seeblick Plön', 'gastronomie', 'c', 'rezeption@seeblick.example', '04522 5050', 'Strandweg 3', '24306', 'Plön'],
    ['Vinyl & Co. Plattenladen', 'handel', 'haendler', 'laden@vinylco.example', '0431 667788', 'Holtenauer Straße 120', '24105', 'Kiel'],
    ['Praxis Dr. Albers', 'gesundheit', 'c', 'praxis@albers.example', '0451 303030', 'Breite Straße 22', '23552', 'Lübeck'],
    ['Stadtwerke Eckernförde', 'oeffentlich', 'b', 'einkauf@sw-eck.example', '04351 9100', 'Gaswerkstraße 1', '24340', 'Eckernförde'],
    ['HiFi-Treff Flensburg', 'handel', 'haendler', 'info@hifitreff.example', '0461 141414', 'Große Straße 60', '24937', 'Flensburg'],
    ['Lindner Lagertechnik KG', 'industrie', 'b', 'service@lindner-lt.example', '0421 343434', 'Hafenstraße 8', '28217', 'Bremen'],
    ['Café Hafenkante', 'gastronomie', 'endkunde', 'moin@hafenkante.example', '0431 202020', 'Kiellinie 77', '24105', 'Kiel'],
  ];
  for (const [name, industry, group, email, phone, street, zip, city] of companies) {
    const c = await api('POST', '/crm/customers', { kind: 'Company', status: 'Active', name, email, phone, street, postalCode: zip, city, country: 'DE', industry, group });
    ids[name] = c.id;
  }
  for (const [name, city] of [['Jan Petersen', 'Kiel'], ['Miriam Hoffmann', 'Hamburg'], ['Tobias Wendt', 'Rendsburg']]) {
    const c = await api('POST', '/crm/customers', { kind: 'Person', status: 'Lead', name, city, country: 'DE', group: 'endkunde', email: name.toLowerCase().replace(' ', '.') + '@example.com' });
    ids[name] = c.id;
  }
  const nl = ids['Nordlicht Logistik GmbH'];
  await api('PUT', `/crm/customers/${nl}`, { kind: 'Company', status: 'Active', name: 'Nordlicht Logistik GmbH', email: 'info@nordlicht.example', phone: '040 123456',
    street: 'Am Sandtorkai 12', postalCode: '20457', city: 'Hamburg', country: 'DE', industry: 'logistik', group: 'a', tags: ['Großkunde'], parentId: null,
    customFields: { mitarbeiter: 240, vertriebspartner: { id: ids['Greenfield Software GmbH'], label: 'Greenfield Software GmbH' }, zertifikate: ['iso9001', 'tuev'] } });
  await api('POST', `/crm/customers/${nl}/addresses`, { kind: 'Shipping', name: 'Lager Billbrook', street: 'Liebigstraße 40', postalCode: '22113', city: 'Hamburg', country: 'DE', isDefault: true });

  const persons = [
    ['Frau', 'Sabine', 'Krüger', 'sabine.krueger@nordlicht.example', '040 123456-12', [[nl, 'Einkauf', 'Einkauf', true], [ids['Lindner Lagertechnik KG'], 'Beirat', null, false]]],
    ['Herr', 'Thomas', 'Lange', 'thomas.lange@nordlicht.example', '040 123456-0', [[nl, 'Geschäftsführung', null, false]]],
    ['Frau', 'Katrin', 'Vogel', 'k.vogel@example.com', null, [[nl, null, null, false]]],
    ['Herr', 'Markus', 'Bergmann', 'm.bergmann@bergmann-mb.example', '0711 908070-1', [[ids['Bergmann Maschinenbau AG'], 'Vorstand', null, true]]],
    ['Frau', 'Lea', 'Brückner', 'lea@brueckner-bau.example', '0351 778899-3', [[ids['Brückner & Söhne Bau'], 'Bauleitung', null, true]]],
    ['Herr', 'Ole', 'Jensen', 'ole@klangraum.example', '0221 552233', [[ids['Klangraum Studio Köln'], 'Inhaber', null, true]]],
  ];
  for (const [salutation, firstName, lastName, email, phone, links] of persons) {
    const p = await api('POST', '/crm/persons', { salutation: null, firstName, lastName, email, phone });
    ids[firstName + ' ' + lastName] = p.id;
    for (const [customerId, position, department, isPrimary] of links) {
      await api('POST', `/crm/persons/${p.id}/companies`, { customerId, position, department, email, phone, isPrimary });
    }
  }
  const ago = h => new Date(Date.now() - h * 3600000).toISOString();
  await api('POST', `/crm/customers/${nl}/notes`, { kind: 'Call', text: 'Rahmenvertrag für 2027 besprochen, Angebot folgt bis Freitag.', occurredUtc: ago(50) });
  await api('POST', `/crm/customers/${nl}/notes`, { kind: 'Meeting', text: 'Vor-Ort-Termin im Lager: neue Routenplanung vorgestellt.', occurredUtc: ago(28) });
  await api('POST', `/crm/customers/${nl}/notes`, { kind: 'Mail', text: 'Preisliste und Lieferbedingungen verschickt.', occurredUtc: ago(3) });

  // ---- Articles --------------------------------------------------------------------------------------------------------------------
  const cats = {};
  for (const [name, sortOrder] of [['Plattenspieler', 10], ['Verstärker & Receiver', 20], ['Lautsprecher', 30], ['Lagertechnik', 40], ['Verbrauchsmaterial', 50], ['Dienstleistungen', 60]]) {
    cats[name] = (await api('POST', '/products/categories', { name, sortOrder })).id;
  }
  async function product(p) {
    const r = await api('POST', '/products/products', Object.assign({ kind: 'Goods', status: 'Active', vatRate: 19, unit: 'Stück', isUnique: false, marginScheme: false }, p));
    ids[p.name] = r.id;
    return r;
  }
  await product({ name: 'Schwerlastregal SR-200', categoryId: cats['Lagertechnik'], salesPrice: 489, purchasePrice: 312, manufacturer: 'Regalwerk Süd', weightKg: 64, gtin: '4006381333931' });
  await product({ name: 'Palettenhubwagen PH-25', categoryId: cats['Lagertechnik'], salesPrice: 349, purchasePrice: 221, manufacturer: 'Lindner', weightKg: 72 });
  await product({ name: 'Scannerhalterung Pro', categoryId: cats['Lagertechnik'], salesPrice: 59.9, purchasePrice: 31.5 });
  const foil = await product({ name: 'Stretchfolie 500 mm', categoryId: cats['Verbrauchsmaterial'], salesPrice: 14.9, purchasePrice: 8.2, unit: 'Paket', shortDescription: 'Handstretchfolie, transparent, 300 m je Rolle.' });
  await product({ name: 'Etikettenrolle 100×50', categoryId: cats['Verbrauchsmaterial'], salesPrice: 9.5, purchasePrice: 4.1, unit: 'Paket' });
  await product({ name: 'Montage vor Ort', kind: 'Service', categoryId: cats['Dienstleistungen'], salesPrice: 85, unit: 'Stunde' });
  await product({ name: 'Schulung Lagersoftware', kind: 'Service', categoryId: cats['Dienstleistungen'], salesPrice: 890, unit: 'Tag' });
  await product({ name: 'Regalständer 2000 mm', categoryId: cats['Lagertechnik'], salesPrice: 69, purchasePrice: 41 });
  await product({ name: 'Fachboden 1000 mm', categoryId: cats['Lagertechnik'], salesPrice: 29, purchasePrice: 16.4 });
  await product({ name: 'Schraubenset M8', categoryId: cats['Verbrauchsmaterial'], salesPrice: 4.5, purchasePrice: 1.9 });
  await product({ name: 'Plattenbürste Carbon', categoryId: cats['Plattenspieler'], salesPrice: 19.9, purchasePrice: 8.9, manufacturer: 'AudioCare' });
  await product({ name: 'Tonabnehmer MM-95', categoryId: cats['Plattenspieler'], salesPrice: 129, purchasePrice: 74, manufacturer: 'Sonora' });

  const desc = '## Zustand\n\nVoll funktionsfähig, neuer Riemen, Tonarm justiert.\n\n- Original-Haube\n- Tonabnehmer MM-95\n- **Wartung 10/2026**';
  const td = await product({ name: 'TD 160 Super Plattenspieler', categoryId: cats['Plattenspieler'], salesPrice: 449, purchasePrice: 260, manufacturer: 'Thorens', manufacturerNumber: 'TD 160 Super',
    shortDescription: 'Der Klassiker mit Subchassis, frisch gewartet.', description: desc, condition: 'gebraucht', conditionNote: 'Leichte Gebrauchsspuren an der Zarge, Haube ohne Risse.',
    serialNumber: 'TD160S-48211', isUnique: true, marginScheme: true, handle: 'td-160-super-plattenspieler', seoTitle: 'Thorens TD 160 Super gebraucht', weightKg: 9.5,
    lengthCm: 44, widthCm: 36, heightCm: 15, countryOfOrigin: 'DE', customFields: { baujahr: 1982 } });
  await product({ name: '2270 Stereo-Receiver', categoryId: cats['Verstärker & Receiver'], salesPrice: 899, purchasePrice: 520, manufacturer: 'Marantz', condition: 'gebraucht',
    shortDescription: 'Der große Receiver der Siebziger, Lampen neu.', serialNumber: 'M2270-0193', isUnique: true, marginScheme: true, customFields: { baujahr: 1974 } });
  await product({ name: 'Emit 20 Kompaktlautsprecher (Paar)', categoryId: cats['Lautsprecher'], salesPrice: 839.5, compareAtPrice: 999, purchasePrice: 610, manufacturer: 'Dynaudio', condition: 'vorfuehr',
    shortDescription: 'Vorführpaar in Walnuss, volle Garantie.' });

  // pictures and a data sheet
  for (const [name, kind, hue] of [['TD 160 Super Plattenspieler', 'turntable', 30], ['2270 Stereo-Receiver', 'receiver', 210], ['Emit 20 Kompaktlautsprecher (Paar)', 'speaker', 160]]) {
    await upload(`/products/products/${ids[name]}/images`, kind + '.jpg', 'image/jpeg', await photo(kind, hue));
  }
  await upload(`/products/products/${td.id}/images`, 'turntable-2.jpg', 'image/jpeg', await photo('turntable', 200));
  await upload(`/products/products/${td.id}/attachments`, 'TD160-Bedienungsanleitung.pdf', 'application/pdf', pdf('TD 160 Super - Bedienungsanleitung'));
  await api('POST', `/products/products/${td.id}/relations`, { relatedId: ids['Plattenbürste Carbon'], kind: 'Accessory' });
  await api('POST', `/products/products/${td.id}/relations`, { relatedId: ids['Tonabnehmer MM-95'], kind: 'SparePart' });

  // variants of the foil
  await api('PUT', `/products/products/${foil.id}/variant-options`, { options: [{ name: 'Breite', values: ['450 mm', '500 mm'] }, { name: 'Stärke', values: ['17 µm', '23 µm'] }] });
  const variants = await api('POST', `/products/products/${foil.id}/variants`);
  console.log('variants', variants.length);
  await api('POST', `/products/products/${ids['Schwerlastregal SR-200']}/prices`, { minQuantity: 10, price: 459 });
  await api('POST', `/products/products/${ids['Schwerlastregal SR-200']}/prices`, { customerGroup: 'a', price: 449 });

  // ---- Channels --------------------------------------------------------------------------------------------------------------------
  const offers = [[td.id, 'Kleinanzeigen', 449, true], [td.id, 'AudioMarkt', 449, true], [td.id, 'HifiForum', 449, false],
    [ids['2270 Stereo-Receiver'], 'AudioMarkt', 899, true], [ids['2270 Stereo-Receiver'], 'Kleinanzeigen', 899, false],
    [ids['Emit 20 Kompaktlautsprecher (Paar)'], 'Kleinanzeigen', 839.5, false]];
  for (const [productId, channel, price, online] of offers) {
    const l = await api('POST', '/channels/listings', { productId, channel, price });
    if (online) await api('POST', `/channels/listings/${l.id}/published`, { externalId: String(2000000 + l.id), url: `https://example.com/${channel.toLowerCase()}/${l.id}` });
  }

  // ---- Stock -----------------------------------------------------------------------------------------------------------------------
  const wh = await api('GET', '/stock/warehouses');
  console.log('warehouses', JSON.stringify(wh).slice(0, 200));
  const stock = [['Schwerlastregal SR-200', 12], ['Palettenhubwagen PH-25', 3], ['Regalständer 2000 mm', 32], ['Fachboden 1000 mm', 60], ['Schraubenset M8', 26],
    ['Emit 20 Kompaktlautsprecher (Paar)', 2], ['TD 160 Super Plattenspieler', 1], ['2270 Stereo-Receiver', 1], ['Plattenbürste Carbon', 18], ['Tonabnehmer MM-95', 4], ['Scannerhalterung Pro', 5]];
  for (const [name, q] of stock) await api('POST', '/stock/bookings', { productId: ids[name], quantity: q, note: 'Anfangsbestand' });
  for (const v of variants) await api('POST', '/stock/bookings', { productId: v.id, quantity: 6, note: 'Anfangsbestand' });

  // ---- Suppliers and purchasing ----------------------------------------------------------------------------------------------------
  const sup = {};
  for (const [name, city, contactName] of [['Regalwerk Süd GmbH', 'Augsburg', 'Petra Huber'], ['PackPlus Verpackungen', 'Neumünster', 'Ralf Timm'], ['Analog Parts Europe', 'Hannover', 'Nils Ahrens']]) {
    sup[name] = (await api('POST', '/suppliers/suppliers', { status: 'Active', name, city, country: 'DE', contactName, email: 'einkauf@' + name.split(' ')[0].toLowerCase() + '.example', paymentTermDays: 30 })).id;
  }
  await api('POST', `/suppliers/suppliers/${sup['Regalwerk Süd GmbH']}/prices`, { productId: ids['Schwerlastregal SR-200'], supplierSku: 'SR200-V', price: 312, leadTimeDays: 10, isPreferred: true });
  await api('POST', `/suppliers/suppliers/${sup['PackPlus Verpackungen']}/prices`, { productId: ids['Etikettenrolle 100×50'], supplierSku: 'ET-10050', price: 4.1, leadTimeDays: 3, isPreferred: true });

  async function purchase(supplier, lines, opts) {
    const o = await api('POST', '/purchasing/orders', { supplierId: sup[supplier], orderDate: opts.orderDate, expectedDate: opts.expected, supplierReference: opts.ref });
    const made = [];
    for (const [name, quantity, unitPrice] of lines) made.push(await api('POST', `/purchasing/orders/${o.id}/lines`, { productId: ids[name], quantity, unitPrice }));
    if (opts.place) await api('POST', `/purchasing/orders/${o.id}/place`);
    return { o, made };
  }
  const p1 = await purchase('Regalwerk Süd GmbH', [['Schwerlastregal SR-200', 10, 312], ['Regalständer 2000 mm', 20, 41], ['Fachboden 1000 mm', 50, 16.4]], { place: true, expected: daysFromNow(-5), ref: 'AB-77120' });
  const lineIds = o => (o.lines || []).map(l => l.id);
  const full1 = await api('GET', `/purchasing/orders/${p1.o.id}`);
  await api('POST', `/purchasing/orders/${p1.o.id}/receipts`, { deliveryNote: 'LS-4410', lines: full1.lines.map(l => ({ lineId: l.id, quantity: l.quantity })) });
  const p2 = await purchase('PackPlus Verpackungen', [['Etikettenrolle 100×50', 120, 4.1], ['Stretchfolie 500 mm', 40, 8.2]], { place: true, expected: daysFromNow(-2), ref: 'PP-2026-881' });
  const full2 = await api('GET', `/purchasing/orders/${p2.o.id}`);
  await api('POST', `/purchasing/orders/${p2.o.id}/receipts`, { deliveryNote: 'LS-PP-19', lines: [{ lineId: full2.lines[1].id, quantity: 40 }] });
  await purchase('Analog Parts Europe', [['Tonabnehmer MM-95', 6, 74], ['Plattenbürste Carbon', 24, 8.9]], { place: false, expected: daysFromNow(12) });

  // ---- Sales: quotes, orders, invoices -----------------------------------------------------------------------------------------------
  async function quote(customer, lines, ref, extra = {}) {
    const q = await api('POST', '/sales/quotes', Object.assign({ customerId: ids[customer], customerReference: ref, validUntil: daysFromNow(30) }, extra));
    for (const [name, quantity, discountPercent] of lines) await api('POST', `/sales/documents/${q.id}/lines`, { productId: ids[name], quantity, discountPercent });
    return q;
  }
  const q1 = await quote('Nordlicht Logistik GmbH', [['Schwerlastregal SR-200', 8], ['Montage vor Ort', 12]], 'Anfrage Lager Billbrook', { contactName: 'Sabine Krüger' });
  const q2 = await quote('Bergmann Maschinenbau AG', [['Palettenhubwagen PH-25', 3], ['Schulung Lagersoftware', 2]], 'Anfrage Bergmann');
  const q3 = await quote('Klangraum Studio Köln', [['Emit 20 Kompaktlautsprecher (Paar)', 1]], 'Studio-Monitore');
  const q4 = await quote('Brückner & Söhne Bau', [['Schwerlastregal SR-200', 4], ['Montage vor Ort', 6]], 'Anfrage Brückner');
  const q5 = await quote('Greenfield Software GmbH', [['Scannerhalterung Pro', 10], ['Etikettenrolle 100×50', 20, 5]], 'Ausstattung Versand');
  const q6 = await quote('Hotel Seeblick Plön', [['2270 Stereo-Receiver', 1]], 'Lobby-Anlage');
  for (const q of [q1, q2, q3, q4, q5, q6]) await api('POST', `/sales/documents/${q.id}/status`, { status: 'Sent' });

  const orders = {};
  for (const [q, key] of [[q1, 'nl'], [q2, 'bm'], [q4, 'bb'], [q5, 'gf']]) {
    const o = await api('POST', `/sales/quotes/${q.id}/order`);
    orders[key] = o;
    await api('POST', `/sales/documents/${o.id}/status`, { status: 'Confirmed' });
  }
  await api('POST', `/sales/documents/${orders.nl.id}/status`, { status: 'Completed' });
  await api('POST', `/sales/documents/${orders.bm.id}/status`, { status: 'Completed' });
  await api('POST', `/sales/documents/${orders.gf.id}/status`, { status: 'Completed' });

  async function invoice(orderKey) {
    const inv = await api('POST', '/invoicing/invoices', { orderId: orders[orderKey].id });
    await api('POST', `/invoicing/invoices/${inv.id}/issue`);
    return api('GET', `/invoicing/invoices/${inv.id}`);
  }
  const i1 = await invoice('nl');
  await api('POST', `/invoicing/invoices/${i1.id}/payments`, { amount: i1.grossTotal, method: 'Überweisung', reference: i1.number });
  const i2 = await invoice('bm');
  await api('POST', `/invoicing/invoices/${i2.id}/payments`, { amount: 1000, method: 'Überweisung', reference: 'Anzahlung ' + i2.number });
  await invoice('gf');

  // ---- Tasks -----------------------------------------------------------------------------------------------------------------------
  await api('POST', '/tasks/tasks', { title: 'Rahmenangebot Nordlicht nachfassen', status: 'Open', priority: 'High', dueDate: daysFromNow(-1), referenceType: 'crm.customer', referenceId: nl, referenceLabel: 'Nordlicht Logistik GmbH', assigneeUserId: 1 });
  await api('POST', '/tasks/tasks', { title: 'TD 160 im HiFi-Forum einstellen', status: 'Open', priority: 'Normal', dueDate: daysFromNow(2), assigneeUserId: 1 });

  fs.writeFileSync(path.join(stateDir, 'ids.json'), JSON.stringify({ ids, orders: Object.fromEntries(Object.entries(orders).map(([k, v]) => [k, v.id])), i1: i1.id, i2: i2.id, td: td.id, foil: foil.id }, null, 1));
  console.log('seed ok');
})().catch(e => { console.error(e); process.exit(1); });
