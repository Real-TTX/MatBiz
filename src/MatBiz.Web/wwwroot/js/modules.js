// The switches of the page "Module" (/Settings/Modules, K-06): each switch sits in a form that sends the state its module should get; this
// sends the form when the switch changes. Without JavaScript the button under noscript sends it.
(() => {
  document.addEventListener('change', (event) => {
    const box = event.target;
    if (!(box instanceof HTMLInputElement) || !box.matches('[data-switch-submit]') || !box.form) {
      return;
    }

    box.form.requestSubmit();
  });
})();
