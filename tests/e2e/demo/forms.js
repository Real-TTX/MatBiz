// Prints the forms (fields, buttons, links in main) of pages, to write the seed against them.
const { base, launch, signIn } = require('./lib');
(async () => {
  const browser = await launch();
  const page = await (await browser.newContext({ viewport: { width: 1360, height: 900 } })).newPage();
  await signIn(page);
  for (const url of process.argv.slice(2)) {
    await page.goto(base + url, { waitUntil: 'networkidle' });
    console.log('=== ' + url + ' -> ' + page.url());
    console.log(await page.evaluate(() => {
      const out = [];
      document.querySelectorAll('main form').forEach(f => {
        out.push('FORM ' + (f.getAttribute('action') || '') + ' ' + (f.method || ''));
        f.querySelectorAll('input,select,textarea,button').forEach(e => {
          if (e.type === 'hidden' && e.name === '__RequestVerificationToken') return;
          let extra = '';
          if (e.tagName === 'SELECT') extra = ' [' + [...e.options].map(o => o.value + '=' + o.text).slice(0, 12).join('; ') + ']';
          out.push('  ' + e.tagName.toLowerCase() + ' ' + (e.type || '') + ' name=' + (e.name || '') + ' id=' + (e.id || '') + ' value=' + (e.value || '').slice(0, 30) + ' ' + (e.tagName === 'BUTTON' ? '"' + e.textContent.trim() + '"' : '') + extra);
        });
      });
      const links = [...document.querySelectorAll('main a')].map(a => a.textContent.trim().replace(/\s+/g, ' ') + ' -> ' + a.getAttribute('href')).slice(0, 40);
      return out.join('\n') + '\nLINKS: ' + links.join(' | ');
    }));
  }
  await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
