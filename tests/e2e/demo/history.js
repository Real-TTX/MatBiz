// SQL for the reporting history (Jan–Nov 2026 and 2025) in the throwaway demo database: facts as the events of invoices, orders and payments would leave them.
const custs = [[1, 'Nordlicht Logistik GmbH'], [3, 'Bergmann Maschinenbau AG'], [2, 'Greenfield Software GmbH'], [4, 'Klangraum Studio Köln'], [5, 'Brückner & Söhne Bau'],
  [7, 'Vinyl & Co. Plattenladen'], [10, 'HiFi-Treff Flensburg'], [11, 'Lindner Lagertechnik KG'], [6, 'Hotel Seeblick Plön'], [9, 'Stadtwerke Eckernförde']];
const y2026 = [5820, 9410, 11530, 12440, 5010, 4790, 5930, 9280, 10470, 9180, 7360];
const y2025 = [7100, 8800, 12900, 11200, 9300, 6100, 5200, 10100, 12300, 11900, 10400, 9800];
let n = 0, seed = 7;
const rnd = () => (seed = (seed * 9301 + 49297) % 233280) / 233280;
const rows = [];
function month(year, m, total) {
  const parts = 2 + Math.floor(rnd() * 3);
  let left = total;
  for (let i = 0; i < parts; i++) {
    const amount = i === parts - 1 ? left : Math.round(total / parts * (0.7 + rnd() * 0.6) * 100) / 100;
    left = Math.round((left - amount) * 100) / 100;
    const [cid, cname] = custs[Math.floor(rnd() * custs.length)];
    const day = String(3 + Math.floor(rnd() * 24)).padStart(2, '0');
    const date = `${year}-${String(m).padStart(2, '0')}-${day}`;
    n++;
    const ref = `RE-${String(year).slice(2)}${String(n).padStart(3, '0')}`;
    for (const [kind, f, shift] of [['Revenue', 1, 0], ['OrderIntake', 1.08, -5], ['Payment', 1.19, 12]]) {
      const d = new Date(date); d.setDate(d.getDate() + shift);
      if (d > new Date('2026-12-10')) continue;
      rows.push(`(1,'${kind}','${d.toISOString().slice(0, 10)}',${cid},'${cname}',${(amount * f).toFixed(2)},'${ref}',gen_random_uuid(),now(),now())`);
    }
  }
}
y2026.forEach((t, i) => month(2026, i + 1, t));
y2025.forEach((t, i) => month(2025, i + 1, t));
console.log(`INSERT INTO reporting."Fact" ("TenantId","Kind","FactDate","CustomerId","CustomerName","Amount","Reference","EventId","CreateDate","UpdateDate") VALUES\n${rows.join(',\n')};`);
