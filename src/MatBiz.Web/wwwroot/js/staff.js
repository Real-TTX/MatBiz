// The calendar of the absences (/staff/Absences?view=calendar, E-13): MatUi's schedule draws the month. This loads the entries of a period the page
// did not bring, keeps the month in the address (so "back" from an absence finds it again) and opens a day as the list of its week: the schedule
// itself opens the hours of the day, which say nothing about whole days.
(() => {
  const calendar = document.getElementById('staff-calendar');
  if (!calendar) {
    return;
  }

  // MatUi reads the texts of a schedule from <html>; the page has them on the calendar (this runs before MatUi draws)
  for (const { name, value } of [...calendar.attributes]) {
    if (name.startsWith('data-sch-')) {
      document.documentElement.setAttribute(name, value);
    }
  }

  let loaded = { from: calendar.dataset.from, to: calendar.dataset.to };
  let asked = 0;

  calendar.addEventListener('mat:schedule-range', async (event) => {
    const { from, to, date } = event.detail;
    const address = `${calendar.dataset.url}?view=calendar&month=${date.slice(0, 7)}`;
    history.replaceState(history.state, '', address);
    const mine = ++asked;
    if (from >= loaded.from && to <= loaded.to) {
      window.MatUi.schedule.setLoading(calendar, false);
      return;
    }

    window.MatUi.schedule.setLoading(calendar, true);
    try {
      const response = await fetch(`${calendar.dataset.url}?handler=Entries&from=${from}&to=${to}`, { headers: { Accept: 'application/json' } });
      if (!response.ok) {
        throw new Error(String(response.status));
      }

      const entries = await response.json();
      if (mine === asked) {
        loaded = { from, to };
        window.MatUi.schedule.setEvents(calendar, entries);
      }
    } catch {
      // the page itself says what is wrong (signed out, no connection)
      if (mine === asked) {
        location.assign(address);
      }
    }
  });

  calendar.addEventListener('click', (event) => {
    const day = event.target.closest('[data-sch-open], .mat-schedule__daynum');
    if (day) {
      event.stopPropagation();
      window.MatUi.schedule.go(calendar, day.getAttribute('data-sch-open') ?? day.getAttribute('data-sch-day'), 'agenda');
    }
  }, true);
})();
