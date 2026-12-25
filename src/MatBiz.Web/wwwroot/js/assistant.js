// "Text vorschlagen" at a field (_TextSuggestion.cshtml, C-06), without a build step: the page works without this script, it only spares the round trips. The form is
// posted as it stands and answered as JSON; the suggestion goes into a field, never into HTML. Taking it fills the field, saving stays with the person.
(() => {
    const ask = async (box, url, button) => {
        if (box.dataset.suggestBusy) {
            return null;
        }

        box.dataset.suggestBusy = 'true';
        button.classList.add('is-loading');
        button.setAttribute('aria-busy', 'true');
        const error = box.querySelector('[data-suggest-error]');
        error.hidden = true;
        let answer = null;
        try {
            const response = await fetch(url, {
                method: 'POST',
                body: new FormData(button.form),
                headers: { Accept: 'application/json' },
                credentials: 'same-origin',
            });
            const body = await response.json();
            answer = response.ok ? body : { error: body.error || body.detail };
        } catch {
            answer = { error: box.dataset.suggestFailed };
        } finally {
            delete box.dataset.suggestBusy;
            button.classList.remove('is-loading');
            button.removeAttribute('aria-busy');
        }

        if (answer.error) {
            error.textContent = answer.error;
            error.hidden = false;
        }

        return answer;
    };

    document.addEventListener('click', async e => {
        const button = e.target.closest('[data-suggest-button], [data-suggest-accept], [data-suggest-discard]');
        const box = button?.closest('[data-suggest]');
        if (!box || !button.form) {
            return;
        }

        e.preventDefault();
        const card = box.querySelector('[data-suggest-box]');
        const first = box.querySelector('[data-suggest-button]');
        if (button === first) {
            const answer = await ask(box, box.dataset.suggestAsk, button);
            if (answer?.id) {
                const text = box.querySelector('[data-suggest-text]');
                text.value = answer.text;
                for (const [name, target] of [['accept', box.dataset.suggestTake], ['discard', box.dataset.suggestDrop]]) {
                    box.querySelector('[data-suggest-' + name + ']').setAttribute('formaction', target + '&proposal=' + answer.id);
                }

                card.hidden = false;
                text.focus();
            }

            return;
        }

        const answer = await ask(box, button.getAttribute('formaction'), button);
        if (!answer || answer.error) {
            return;
        }

        card.hidden = true;
        const field = document.getElementById(box.dataset.suggestField);
        if (answer.text && field) {
            field.value = answer.text;
            field.dispatchEvent(new Event('input', { bubbles: true }));
            field.dispatchEvent(new Event('change', { bubbles: true }));
            field.focus();
        } else {
            first.focus();
        }
    });
})();
