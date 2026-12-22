// The example of a number pattern while it is typed (/Settings/Numbers/Edit): the server computes it with the same rules that hand out the
// numbers (?handler=Example), this only asks and shows. Without JavaScript the page shows the example of the stored pattern.
(() => {
    const box = document.querySelector('[data-number-example]');
    const form = box && box.closest('form');
    if (!form) {
        return;
    }

    const pattern = form.querySelector('[name="Pattern"]');
    const next = form.querySelector('[name="Next"]');
    const out = box.querySelector('[data-example-out]');
    const problem = box.querySelector('[data-example-problem]');
    const period = box.querySelector('[data-example-period]');
    let timer = 0;
    let asked = 0;

    const update = async () => {
        const mine = ++asked;
        const url = new URL(box.dataset.numberExample, window.location.href);
        url.searchParams.set('pattern', pattern ? pattern.value : '');
        if (next && next.value) {
            url.searchParams.set('next', next.value);
        }

        try {
            const response = await fetch(url, { headers: { Accept: 'application/json' }, credentials: 'same-origin' });
            if (!response.ok || mine !== asked) {
                return;
            }

            const example = await response.json();
            if (mine !== asked) {
                return;
            }

            out.textContent = example.example || '\u2013';
            problem.textContent = example.problem || '';
            problem.hidden = !example.problem;
            period.hidden = !example.newPeriod;
        } catch {
            // offline or gone: the example stays as it was, saving still checks the pattern
        }
    };

    const later = () => {
        window.clearTimeout(timer);
        timer = window.setTimeout(update, 200);
    };

    if (pattern) {
        pattern.addEventListener('input', later);
    }

    if (next) {
        next.addEventListener('input', later);
    }
})();
