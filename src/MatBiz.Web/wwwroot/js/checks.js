// One tick for every check of a group (data-check-group): the invoices of a contact in the dunning run (V-10), the items of the reorder proposal (W-03).
// Without this script every item has its own tick. A sum (data-check-sum) is the one of the ticks; without the script it stays that of all.
(() => {
  // the amounts of the ticks per currency (data-money is how the page writes nothing in it: "0,00 \u20ac"), and their suppliers
  const write = (sum, items) => {
    const ticked = items.filter((item) => item.checked);
    const amounts = new Map(items.slice(0, ticked.length ? 0 : 1).map((item) => [item.dataset.money, 0]));
    for (const { dataset } of ticked) {
      amounts.set(dataset.money, (amounts.get(dataset.money) ?? 0) + Number(dataset.amount));
    }

    const places = { minimumFractionDigits: 2, maximumFractionDigits: 2 };
    const text = [...amounts].map(([money, amount]) => money.replace(/0[.,]00/, () => amount.toLocaleString(document.documentElement.lang, places))).join(' + ');
    const suppliers = new Set(ticked.map((item) => item.dataset.supplier)).size;
    sum.querySelector('strong').textContent = sum.dataset.total.replace('{0}', () => text);
    sum.querySelector('span').textContent = suppliers === 1 ? sum.dataset.one : sum.dataset.many.replace('{0}', suppliers);
  };

  for (const group of document.querySelectorAll('[data-check-group]')) {
    const label = group.querySelector('[data-check-all]');
    const all = label?.querySelector('input');
    const items = [...group.querySelectorAll('[data-check-item]')];
    const sum = group.querySelector('[data-check-sum]');
    const show = () => {
      if (all) {
        const ticked = items.filter((item) => item.checked).length;
        all.checked = ticked === items.length;
        all.indeterminate = ticked > 0 && ticked < items.length;
      }

      if (sum) {
        write(sum, items);
      }
    };

    all?.addEventListener('change', () => {
      for (const item of items) {
        item.checked = all.checked;
      }

      show();
    });
    for (const item of items) {
      item.addEventListener('change', show);
    }

    if (label) {
      label.hidden = false;
    }

    show();
  }
})();
