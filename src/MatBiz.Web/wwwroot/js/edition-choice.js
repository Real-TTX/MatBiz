// The industry of a new company (K-22, partial _EditionChoice): the cards are radios and need no script; this only shows the sentence of the
// card chosen since the page came (the server draws the sentence of the one chosen when it answered).
(() => {
  document.addEventListener('change', (event) => {
    const radio = event.target;
    if (!(radio instanceof HTMLInputElement) || radio.type !== 'radio') {
      return;
    }

    const group = radio.closest('[data-edition-choice]');
    if (!group) {
      return;
    }

    for (const sentence of group.querySelectorAll('[data-edition-preview]')) {
      sentence.hidden = sentence.getAttribute('data-edition-preview') !== radio.value;
    }
  });
})();
