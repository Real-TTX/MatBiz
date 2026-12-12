const { base, launch, signIn } = require('./lib');
(async () => {
  const browser = await launch();
  const page = await (await browser.newContext({ viewport: { width: 1360, height: 900 } })).newPage();
  await signIn(page);
  for (const url of process.argv.slice(2)) {
    await page.goto(base + url, { waitUntil: 'networkidle' });
    console.log('=== ' + url + ' -> ' + page.url() + ' look=' + await page.evaluate(() => document.documentElement.dataset.look));
    console.log([...new Set(await page.$$eval('a[href]', as => as.map(a => (a.textContent.trim().replace(/\s+/g, ' ').slice(0, 40)) + ' -> ' + a.getAttribute('href'))))].join('\n'));
  }
  await browser.close();
})();
