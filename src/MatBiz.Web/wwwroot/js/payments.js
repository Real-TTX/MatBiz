// The dunning run (/payments/Dunning, V-10): one tick for all invoices of a contact. Without this script every invoice has its own tick.
(() => {
  for (const group of document.querySelectorAll('[data-dunning-contact]')) {
    const label = group.querySelector('[data-check-all]');
    const all = label?.querySelector('input');
    const items = [...group.querySelectorAll('[data-check-item]')];
    if (!all) {
      continue;
    }

    const show = () => {
      const ticked = items.filter((item) => item.checked).length;
      all.checked = ticked === items.length;
      all.indeterminate = ticked > 0 && ticked < items.length;
    };

    all.addEventListener('change', () => {
      for (const item of items) {
        item.checked = all.checked;
      }

      show();
    });
    for (const item of items) {
      item.addEventListener('change', show);
    }

    label.hidden = false;
    show();
  }
})();
