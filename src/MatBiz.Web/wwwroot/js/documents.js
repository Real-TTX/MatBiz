// The pages of a document (V-05, without a build step): they work without this script; it only spares the round trips. Nothing is computed here:
// every cent comes from the server (IDocuments.CalculateAsync), so web and client show the same.
//
// The page of a document (form[data-doc-editor]): after a change of the head it sends the form to ?handler=Calculate (bundled for 150 ms) and writes
// what the server answers into the page: the totals, the tax lines, the notes, margin and due date, the problems at their fields, and the price and
// amount of each line in the table (prices of the editor follow contact, date and price mode; the note says how many). Choosing a contact, a
// person or an address posts the form to ?handler=Contact. Enter in a field moves on to the next one.
//
// The page of a line (form[data-doc-line-editor]): choosing an item asks ?handler=Item and fills text, description, number, unit, rate and price,
// only the answer to the last choice and only fields nobody changed since the question; a post waits for it. A cleared item takes its number and
// the source of its price with it. After a change it asks ?handler=Calculate for the amount and the price, when the price is still the editor's.
(() => {
    // the browser works in another company than the one this page was opened in: said once, sending the page says it again with the way back
    let told = false;
    const otherCompany = async response => {
        const problem = await response.json().catch(() => null);
        if (problem?.code === 'other_company' && !told) {
            told = true;
            window.MatUi?.toast?.(problem.detail, { tone: 'warning' });
        }
    };

    const post = async (form, url) => {
        const response = await fetch(url, {
            method: 'POST',
            body: new FormData(form),
            headers: { Accept: 'application/json' },
            credentials: 'same-origin',
        });
        if (response.status === 409) {
            await otherCompany(response);
        }

        if (!response.ok && response.status !== 422) {
            throw new Error('documents: ' + response.status);
        }

        return response.json();
    };

    // the id of a field is its name with "_" for "." (MatUi's FieldTagHelper keeps the brackets: Input_Fields[project])
    const idOf = name => name.replace(/\./g, '_');

    // what the script writes itself (an item's text, a cleared due date) is no change of the person
    let writing = 0;

    // a field of a toolkit picker (select, date) gets its value through the toolkit, so that the text on screen is what is posted
    const setValue = (el, value) => {
        writing++;
        try {
            if (el.closest('.mat-picker') && window.MatUi && window.MatUi.picker) {
                window.MatUi.picker.set(el, value);
            } else {
                el.value = value;
                el.dispatchEvent(new Event('change', { bubbles: true }));
            }
        } finally {
            writing--;
        }
    };

    // one rule for every way out of a page: a post saves (the title of a line, the buttons); a link with unsaved changes makes the browser ask.
    // Unsaved is every change after the page is ready (typed, or chosen in a picker), and a page drawn from a post that stored nothing
    // (data-doc-unsaved: net/gross, a contact, a refused save); never a value the script writes, never what the toolkit does while it starts.
    const guard = form => {
        let dirty = form.dataset.docUnsaved === 'true';
        let ready = false;
        const start = () => setTimeout(() => { ready = true; }, 0);
        if (document.readyState === 'loading') {
            document.addEventListener('DOMContentLoaded', start, { once: true });
        } else {
            start();
        }

        const mark = () => {
            if (ready && writing === 0) {
                dirty = true;
            }
        };
        form.addEventListener('input', mark);
        form.addEventListener('change', mark);
        form.addEventListener('submit', () => { dirty = false; });
        window.addEventListener('beforeunload', event => {
            if (dirty) {
                event.preventDefault();
                event.returnValue = '';
            }
        });
    };

    const showError = (form, span, text) => {
        span.textContent = text || '';
        const field = form.querySelector('#' + CSS.escape(span.id.slice(0, -'-error'.length)));
        if (field) {
            if (text) {
                field.setAttribute('aria-invalid', 'true');
            } else {
                field.removeAttribute('aria-invalid');
            }
        }
    };

    const showErrors = (form, errors) => {
        form.querySelectorAll('.mat-error[id$="-error"]').forEach(span => {
            const id = span.id.slice(0, -'-error'.length);
            showError(form, span, Object.entries(errors).find(([name]) => idOf(name) === id)?.[1] || '');
        });
    };

    const setText = (form, selector, text) => {
        const el = form.querySelector(selector);
        if (el) {
            el.textContent = text || '';
            el.hidden = !text;
        }
    };

    // Enter in a field moves on to the next field: it never presses a button of the page (net/gross, an action)
    const enterMovesOn = form => form.addEventListener('keydown', event => {
        const target = event.target;
        if (event.key !== 'Enter' || event.isComposing || !(target instanceof HTMLInputElement) || target.closest('.mat-picker') || target.type === 'submit') {
            return;
        }

        event.preventDefault();
        const fields = [...form.querySelectorAll('input:not([type="hidden"]):not([disabled]), select:not([disabled]), textarea:not([disabled])')]
            .filter(el => el.offsetParent !== null && el.tabIndex >= 0);
        const next = fields[fields.indexOf(target) + 1];
        if (next) {
            next.focus();
        }
    });

    // ---- the page of a document
    const head = form => {
        const calcUrl = form.dataset.calcUrl;
        let timer = 0;
        let asked = 0;
        form.querySelectorAll('[data-doc-noscript], [data-doc-calc-button]').forEach(el => { el.hidden = true; });

        const showTotals = (totals, lines) => {
            lines.forEach(line => {
                const row = form.querySelector(`[data-doc-line-id="${line.id}"]`);
                if (row) {
                    setText(row, '[data-doc-amount]', line.amount);
                    setText(row, '[data-doc-unit-price]', line.unitPrice);
                }
            });
            setText(form, '[data-doc-total="lines"]', totals.linesTotal);
            setText(form, '[data-doc-total="discount-label"]', totals.discount ? totals.discountLabel : '');
            setText(form, '[data-doc-total="discount"]', totals.discount);
            setText(form, '[data-doc-total="net"]', totals.net);
            setText(form, '[data-doc-total="gross"]', totals.gross);
            setText(form, '[data-doc-total="payable"]', totals.payable || totals.gross);
            setText(form, '[data-doc-total="cash"]', totals.cashDiscount);
            const taxes = form.querySelector('[data-doc-taxes]');
            if (taxes) {
                taxes.replaceChildren(...totals.taxes.flatMap(tax => {
                    const dt = document.createElement('dt');
                    dt.textContent = tax.label;
                    const dd = document.createElement('dd');
                    dd.className = 'mat-num mat-nowrap';
                    dd.textContent = tax.amount;
                    return [dt, dd];
                }));
            }

            const notes = form.querySelector('[data-doc-notes]');
            if (notes) {
                notes.replaceChildren(...totals.notes.map(note => {
                    const li = document.createElement('li');
                    li.textContent = note;
                    return li;
                }));
                notes.hidden = totals.notes.length === 0;
            }
        };

        const showSide = side => {
            if (!side) {
                return;
            }

            const due = form.querySelector('[data-doc-due]');
            if (due && side.due) {
                due.textContent = side.due;
            }

            const exemption = form.querySelector('[data-doc-exemption]');
            if (exemption) {
                const reason = exemption.querySelector('[name="Input.ExemptionReason"]');
                exemption.hidden = !side.needsExemptionReason && !(reason && reason.value);
            }

            if (form.querySelector('[data-doc-margin]') && side.margin) {
                setText(form, '[data-doc-margin-amount]', side.margin.amount);
                setText(form, '[data-doc-margin-percent]', side.margin.percent);
                setText(form, '[data-doc-margin-net]', side.margin.net);
                setText(form, '[data-doc-margin-cost]', side.margin.cost);
                setText(form, '[data-doc-margin-missing]', side.margin.missing);
                form.querySelector('[data-doc-margin-percent]')?.classList.toggle('mat-pill--plain', !!side.margin.missing);
            }
        };

        const calculate = async () => {
            const mine = ++asked;
            try {
                const answer = await post(form, calcUrl);
                if (mine !== asked) {
                    return;
                }

                const sums = form.querySelector('[data-doc-sums]');
                if (!answer.totals) {
                    // a value of the head the core refuses: at its field, and the totals are not up to date
                    const span = answer.field && form.querySelector('#' + CSS.escape(idOf(answer.field) + '-error'));
                    if (span) {
                        showError(form, span, answer.error);
                    }

                    sums?.classList.add('mat-text-muted');
                    return;
                }

                sums?.classList.remove('mat-text-muted');
                const shown = form.querySelector('[data-doc-shown-gross]');
                if (shown && answer.document && answer.document.totals) {
                    shown.value = String(answer.document.totals.gross);
                }

                showTotals(answer.totals, answer.lines || []);
                showErrors(form, answer.errors || {});
                showSide(answer.side);
                const notice = document.querySelector('[data-doc-notice]');
                if (notice && answer.notice) {
                    notice.textContent = answer.notice;
                    notice.hidden = false;
                }

                form.dispatchEvent(new CustomEvent('doc:calculated', { detail: answer }));
            } catch {
                // the button "Neu berechnen" is the way without an answer
                form.querySelectorAll('[data-doc-calc-button]').forEach(el => { el.hidden = false; });
            }
        };

        const later = () => {
            clearTimeout(timer);
            timer = setTimeout(calculate, 150);
        };

        enterMovesOn(form);
        guard(form);
        form.addEventListener('input', event => {
            if (!event.target.closest('.mat-picker')) {
                later();
            }
        });
        form.addEventListener('change', event => {
            const name = event.target.getAttribute('name') || '';
            if (['Input.ContactId', 'Input.PersonId', 'Input.BillingChoice', 'Input.ShippingChoice'].includes(name)) {
                // the contact (again): its snapshot anew; a person or an address: only that choice
                const button = form.querySelector(name === 'Input.ContactId' ? '[data-doc-apply-contact]' : '[data-doc-apply-choice]');
                if (button) {
                    form.requestSubmit(button);
                }

                return;
            }

            if (name === 'Input.Currency') {
                // another currency: the page comes back with the prices in it and what the lines say about it (W-03)
                form.requestSubmit(form.querySelector('[data-doc-enter]'));
                return;
            }

            if (name === 'Input.PaymentTerm') {
                // another term: the due date follows it again
                const due = form.querySelector('[name="Input.DueDate"]');
                if (due) {
                    setValue(due, '');
                }
            }

            later();
        });
    };

    // ---- the page of a line
    const line = form => {
        const calcUrl = form.dataset.calcUrl;
        const itemUrl = form.dataset.itemUrl;
        const field = name => form.querySelector(`[name="Line.${name}"]`);
        const hint = form.querySelector('[data-doc-price-hint]');
        const pending = new Set();
        let timer = 0;
        let asked = 0;
        let choice = 0;
        form.querySelectorAll('[data-doc-noscript]').forEach(el => { el.hidden = true; });

        const showHint = text => {
            if (hint) {
                hint.textContent = text || '';
                hint.hidden = !text;
            }
        };

        const calculate = async () => {
            const mine = ++asked;
            try {
                const answer = await post(form, calcUrl);
                if (mine !== asked) {
                    return;
                }

                setText(form, '[data-doc-line-amount]', answer.amount);

                // a price of the editor (the field still shows what the editor gave) follows the quantity; a typed one stays and says so
                const price = field('UnitPrice');
                const auto = field('AutoPrice');
                const automatic = price && auto && auto.value && auto.value === price.value;
                if (automatic && answer.unitPrice) {
                    price.value = answer.unitPrice;
                    auto.value = answer.autoPrice;
                    field('PriceSource').value = answer.priceSource || '';
                }

                // the server names where the price comes from (the item, a special price, the document before, typed): one rule for page and script
                showHint(answer.priceHint);

                showErrors(form, answer.errors || {});
            } catch {
                // without an answer the amount follows when the line is saved
            }
        };

        const later = () => {
            clearTimeout(timer);
            timer = setTimeout(calculate, 150);
        };

        // the answer for an item writes only what nobody changed since the question; the quantity comes back as it was typed, or as the least one of a
        // supplier, the discount is the person's
        const takeItem = async () => {
            const mine = ++choice;
            const names = ['Name', 'Description', 'Quantity', 'Unit', 'UnitPrice', 'RateClass', 'TaxCase'];
            const sent = Object.fromEntries(names.map(name => [name, field(name)?.value]));
            const sentFields = Object.fromEntries([...form.elements].filter(el => el.name?.startsWith('Line.Fields[')).map(el => [el.name, el.value]));
            const ask = post(form, itemUrl);
            pending.add(ask);
            try {
                const answer = await ask;
                if (mine !== choice) {
                    return; // an answer to an earlier choice
                }

                const span = form.querySelector('#Line_ItemId-error');
                if (answer.error) {
                    if (span) {
                        showError(form, span, answer.error);
                    }

                    return;
                }

                for (const name of ['ItemOf', 'FilledBy', 'ItemNumber', 'AutoPrice', 'PriceSource', ...names]) {
                    const el = field(name);
                    const key = name.charAt(0).toLowerCase() + name.slice(1);
                    if (el && (!(name in sent) || el.value === sent[name])) {
                        setValue(el, answer.line[key] ?? '');
                    }
                }

                // what is known for the fields of the type (the supplier's number of the item)
                for (const [key, value] of Object.entries(answer.line.fields || {})) {
                    const el = form.elements.namedItem('Line.Fields[' + key + ']');
                    if (el instanceof HTMLInputElement && el.value === sentFields[el.name]) {
                        setValue(el, value ?? '');
                    }
                }

                showHint(answer.priceHint);
                const priceError = form.querySelector('#Line_UnitPrice-error');
                if (priceError) {
                    showError(form, priceError, answer.priceMissing || '');
                }

                later();
            } catch {
                // without an answer the button of the line takes the item
                form.querySelectorAll('[data-doc-noscript]').forEach(el => { el.hidden = false; });
            } finally {
                pending.delete(ask);
            }
        };

        const clearItem = () => {
            choice++;
            for (const name of ['ItemNumber', 'AutoPrice', 'PriceSource']) {
                const el = field(name);
                if (el) {
                    el.value = '';
                }
            }

            field('ItemOf').value = '-';
            showHint('');
            later();
        };

        guard(form);

        // a post waits for an item that is still being taken
        form.addEventListener('submit', event => {
            if (pending.size === 0) {
                return;
            }

            event.preventDefault();
            const submitter = event.submitter;
            Promise.allSettled([...pending]).then(() => form.requestSubmit(submitter || undefined));
        });

        form.addEventListener('input', event => {
            if (!event.target.closest('.mat-picker')) {
                later();
            }
        });

        form.addEventListener('change', event => {
            if (event.target.getAttribute('name') === 'Line.ItemId') {
                if (event.target.value) {
                    takeItem();
                } else {
                    clearItem();
                }

                return;
            }

            if (event.isTrusted) {
                later();
            }
        });
    };

    document.querySelectorAll('form[data-doc-editor]').forEach(head);
    document.querySelectorAll('form[data-doc-line-editor]').forEach(line);
})();
