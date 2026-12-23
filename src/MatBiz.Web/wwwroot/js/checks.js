// One tick for every check of a group (data-check-group): the invoices of a contact in the dunning run (V-10), the items of the reorder proposal (W-03).
// Without this script every item has its own tick.
(() => {
  for (const group of document.querySelectorAll('[data-check-group]')) {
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
