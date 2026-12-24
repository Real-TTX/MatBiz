// A form belongs to the company it was drawn for (D-04): "Neuer Kontakt" is half filled in for Klangwerk when a click in the desktop client (the
// address /Company/Open) moves the browser to another company in a second tab. Saving is refused with one sentence and nothing is stored there; the button changes
// back and the contact is saved in Klangwerk, as typed. The same for an upload (its page asks for the file again), and for the script of a
// document, which says it as a message. The administrator ends in Klangwerk again, the company of the later flows.

import { shot as picture } from '../lib.mjs';

export default async function formCompany({ page, base, view, check, noOverflow }) {
  const context = page.context();
  const open = async (tab, id, path) => tab.goto(`${base}/Company/Open/${id}?returnUrl=${encodeURIComponent(path)}`, { waitUntil: 'networkidle' });
  const company = async tab => (await tab.textContent('.mat-switcher__name'))?.trim();
  const send = (tab, selector) => Promise.all([tab.waitForNavigation({ waitUntil: 'networkidle' }), tab.click(selector)]);

  await page.goto(base + '/', { waitUntil: 'networkidle' });
  const companies = await page.locator('#company-menu form').evaluateAll(forms => forms.map(f => ({
    id: f.elements.Id.value, name: f.querySelector('button span').textContent.trim(), current: f.querySelector('button').getAttribute('aria-checked') === 'true',
  })));
  const own = companies.find(c => c.current);
  const other = companies.find(c => !c.current);
  if (!check(!!own && !!other, `the administrator works in one of several companies (${companies.map(c => c.name).join(', ')})`)) {
    return;
  }

  const typing = await context.newPage();
  const client = await context.newPage();
  try {
    // a contact, half filled in; then the other tab opens a page in the other company
    const name = `Tabwechsel ${view.name}`;
    const remarks = 'Erste Zeile\n"Zweite" & <dritte>';
    await typing.goto(base + '/contacts/Edit', { waitUntil: 'networkidle' });
    await typing.fill('main input[name="Name"]', name);
    await typing.fill('main textarea[name="Remarks"]', remarks);
    await open(client, other.id, '/contacts');
    check(await company(client) === other.name, `the second tab works in ${other.name}`);

    await send(typing, 'main form button[type="submit"]:not([formaction])');
    check((await typing.textContent('#other-company'))?.includes(`Das Formular gehört zu ${own.name}.`) === true, 'the refusal names the company of the form');
    const button = await typing.locator('#resume-form button').boundingBox();
    check(await noOverflow(typing) && button.x >= 0 && button.x + button.width <= view.width, `the refusal and its button fit ${view.width} px`);
    await typing.bringToFront();
    await picture(typing, `${view.name}-form-company`);
    await client.goto(`${base}/contacts?q=${encodeURIComponent(name)}`, { waitUntil: 'networkidle' });
    check(!(await client.textContent('main'))?.includes(name), 'nothing was saved in the other company');

    // the button: back in the company of the form, saved as typed
    await send(typing, '#resume-form button[type="submit"]');
    const saved = new URL(typing.url());
    check(saved.pathname === '/contacts/Details' && await company(typing) === own.name, `the contact is saved in ${own.name} (${typing.url()})`);
    await typing.goto(`${base}/contacts/Edit?id=${saved.searchParams.get('id')}`, { waitUntil: 'networkidle' });
    check(await typing.inputValue('main input[name="Name"]') === name && await typing.inputValue('main textarea[name="Remarks"]') === remarks, 'with everything that was typed');

    // an upload, larger than what Kestrel takes unless the page allows more (30 MB)
    await typing.goto(base + '/documents/Upload', { waitUntil: 'networkidle' });
    await typing.fill('main input[name="Title"]', name);
    await typing.setInputFiles('main input[type="file"]', { name: 'notiz.txt', mimeType: 'text/plain', buffer: Buffer.alloc(31 * 1024 * 1024, 'a') });
    await open(client, other.id, '/documents');
    await send(typing, 'main form button[type="submit"]:not([formaction])');
    check(await typing.locator('#resume-form').count() === 1, 'an upload is refused too');
    await send(typing, '#resume-form button[type="submit"]');
    check(new URL(typing.url()).pathname === '/documents/Upload' && await typing.inputValue('main input[name="Title"]') === name && await company(typing) === own.name,
      'its page comes back with the title and asks for the file again');

    // the page of a document sends itself by script while somebody types
    await typing.goto(base + '/sales/Quotes/Edit', { waitUntil: 'networkidle' });
    await open(client, other.id, '/');
    await typing.fill('#doc-form [name="Input.Subject"]', name);
    const told = await typing.waitForSelector(`.mat-toast:has-text("gehört zu ${own.name}")`, { timeout: 10000 }).then(() => true, () => false);
    check(told, 'the page of a document says so when its script is refused');
  } finally {
    await open(client, own.id, '/');
    check(await company(client) === own.name, `the browser works in ${own.name} again`);
    await typing.close({ runBeforeUnload: false });
    await client.close();
  }
}
