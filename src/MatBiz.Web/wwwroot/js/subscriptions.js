// The form of a subscription that goes on from an invoice (/subscriptions/Edit?from=): the first date the page proposed follows the interval while nobody
// touched it. The dates per interval come from the server (data-first-dates); without this script the server does the same when the form is sent.
(() => {
  const proposed = document.querySelector('[data-first-dates]');
  const interval = document.querySelector('[name="Form.Interval"]');
  const start = document.querySelector('[name="Form.StartDate"]');
  if (!proposed || !interval || !start) {
    return;
  }

  const dates = new Map(proposed.dataset.firstDates.split(' ').map((pair) => pair.split('=')));
  interval.addEventListener('change', () => {
    const date = dates.get(interval.value);
    if (!date || start.value !== proposed.value) {
      return;
    }

    proposed.value = date;
    start.value = date;
    start.dispatchEvent(new Event('change', { bubbles: true }));
  });
})();
