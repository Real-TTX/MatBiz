// The till (E-10, without a build step). The basket lives in the browser (sessionStorage, one per till), every figure comes from the server: after each change
// the basket goes to ?handler=Quote, and what comes back is written into the page.
//
// Selling: the basket gets a key when it starts. What is sent to ?handler=Pay is kept word for word until the server gave a definite answer. When the answer is
// lost (network, a restart, a session that ended), the same words go out again with the same key, also after the page was loaded anew: the server then answers
// with the sale it made, never with a second one.
(() => {
    const root = document.querySelector('[data-till]');
    if (!root) {
        return;
    }

    const $ = (selector, at = document) => at.querySelector(selector);
    const text = root.dataset;
    const store = 'matbiz.pos.' + text.till;
    const form = $('[data-till-form]');
    const search = $('[data-till-search] input');
    const found = $('[data-till-found]');
    const none = $('[data-till-none]');
    const lineDialog = $('[data-till-line]');
    const payDialog = $('[data-till-paying]');
    const lostDialog = $('[data-till-lost]');
    const doneDialog = $('[data-till-done]');
    const payButton = $('[data-till-pay]');
    const contact = $('[name="till-contact"]');

    const id = () => {
        if (window.crypto?.randomUUID) {
            return window.crypto.randomUUID();
        }

        // without https there is no randomUUID
        const bytes = window.crypto.getRandomValues(new Uint8Array(16));
        return [...bytes].map(b => b.toString(16).padStart(2, '0')).join('');
    };
    const empty = () => ({ key: id(), startedAt: null, contactId: null, contactName: null, lines: [], payments: [], pending: null });
    const load = () => {
        try {
            const kept = JSON.parse(window.sessionStorage.getItem(store) || 'null');
            return kept && Array.isArray(kept.lines) && kept.key ? kept : empty();
        } catch {
            return empty();
        }
    };
    let cart = load();
    let quote = null;
    const save = () => {
        try {
            window.sessionStorage.setItem(store, JSON.stringify(cart));
        } catch {
            // a full or forbidden store: the basket lives as long as the page
        }
    };

    const toast = (message, tone = 'warning') => window.MatUi?.toast?.(message, { tone });
    const show = (el, message) => {
        el.textContent = message || '';
        el.hidden = !message;
    };
    const make = (tag, css, content) => {
        const el = document.createElement(tag);
        if (css) {
            el.className = css;
        }

        if (content !== undefined) {
            el.textContent = content;
        }

        return el;
    };

    // ---------------------------------------------------------------- talking to the server

    // the answer of a handler: { ok, data }; it throws when there is none one can trust
    const post = async (handler, fields) => {
        const data = new FormData(form);
        Object.entries(fields).forEach(([name, value]) => data.set(name, value));
        const url = new URL(form.action, window.location.href);
        url.searchParams.set('handler', handler);
        const response = await fetch(url, { method: 'POST', body: data, headers: { Accept: 'application/json' }, credentials: 'same-origin' });
        if (!(response.headers.get('content-type') || '').includes('json')) {
            const problem = new Error(text.textSession);
            problem.session = response.redirected || response.status === 401 || response.status === 400;
            throw problem;
        }

        const answer = await response.json();
        if (response.status >= 500) {
            throw new Error(text.textLost);
        }

        if (response.status === 409) {
            // the browser works in another company by now: whether an earlier try went through is not known here
            const problem = new Error(answer.detail || text.textProblem);
            problem.said = problem.message;
            throw problem;
        }

        return { ok: response.ok, data: answer };
    };

    const body = payments => ({
        registerId: text.till,
        contactId: cart.contactId,
        startedAt: cart.startedAt,
        lines: cart.lines.map(l => ({ itemId: l.itemId, quantity: l.quantity, price: l.price, discount: l.discount, fields: l.fields })),
        payments,
    });

    // ---------------------------------------------------------------- the basket

    let asked = 0;
    let asking = null;
    const ask = payments => {
        const mine = ++asked;
        const run = async () => {
            if (cart.lines.length === 0) {
                quote = null;
                draw();
                return null;
            }

            try {
                const { ok, data } = await post('Quote', { Cart: JSON.stringify(body(payments || cart.payments)) });
                if (mine !== asked) {
                    return null;
                }

                if (ok) {
                    quote = data;
                    draw();
                    return data;
                }

                quote = null;
                draw(data.detail || text.textProblem);
            } catch (problem) {
                if (mine === asked) {
                    quote = null;
                    draw(problem.said || (problem.session ? text.textSession : text.textProblem));
                }
            }

            return null;
        };
        asking = run();
        return asking;
    };

    const draw = problem => {
        const list = $('[data-till-lines]');
        list.replaceChildren(...cart.lines.map((line, index) => {
            const row = quote?.lines[index];
            const item = make('li');
            const button = make('button', 'biz-till__line');
            button.type = 'button';
            button.dataset.tillLineOpen = String(index);
            const name = make('span', null, row?.name || line.name);
            name.append(make('span', 'biz-till__how', row?.how || line.quantity));
            (row?.problems || []).forEach(p => name.append(make('span', 'mat-error', p)));
            button.append(name, make('strong', 'mat-nowrap', row?.amountText || ''));
            button.addEventListener('click', () => openLine(index));
            item.append(button);
            return item;
        }));
        const some = cart.lines.length > 0;
        $('[data-till-empty]').hidden = some;
        $('[data-till-clear]').hidden = !some;
        $('[data-till-total]').textContent = quote?.totalText || '';
        $('[data-till-sums]').hidden = !quote;
        $('[data-till-taxes]').replaceChildren(...(quote?.taxes || []).map(t => {
            const row = make('div', 'biz-till__row');
            row.append(make('dt', null, t.label), make('dd', null, t.text));
            return row;
        }));
        $('[data-till-rounding-row]').hidden = !quote?.roundingText;
        $('[data-till-rounding]').textContent = quote?.roundingText || '';
        show($('[data-till-problem]'), problem || (quote?.problems || []).join(' '));
        payButton.disabled = !quote?.canPay;
    };

    const changed = () => {
        save();
        return ask();
    };

    const add = async (itemId, name) => {
        cart.startedAt ??= new Date().toISOString();
        const same = cart.lines.findIndex(l => l.itemId === itemId && !l.price && !l.discount && /^\d+$/.test(l.quantity));
        let index = same;
        if (same >= 0) {
            cart.lines[same].quantity = String(Number(cart.lines[same].quantity) + 1);
        } else {
            index = cart.lines.push({ itemId, name, quantity: '1', price: null, discount: null, fields: [] }) - 1;
        }

        draw();
        const answer = await changed();
        const line = answer?.lines[index];

        // what has to be said is asked at once: a serial number, a price nobody knows
        if (line && cart.lines[index]?.itemId === itemId && (line.fields.some(f => f.required) || (line.problems.length > 0 && same < 0))) {
            openLine(index);
        }
    };

    // ---------------------------------------------------------------- finding

    let looked = 0;
    const hide = () => {
        found.hidden = true;
        none.hidden = true;
        found.replaceChildren();
    };
    const look = async q => {
        const url = new URL(window.location.pathname, window.location.href);
        url.searchParams.set('handler', 'Search');
        url.searchParams.set('q', q);
        const response = await fetch(url, { headers: { Accept: 'application/json' }, credentials: 'same-origin' });
        if (!response.ok || !(response.headers.get('content-type') || '').includes('json')) {
            throw new Error(text.textProblem);
        }

        return response.json();
    };
    const offer = items => {
        found.replaceChildren(...items.map(i => {
            const item = make('li');
            const button = make('button', 'mat-item biz-till__line');
            button.type = 'button';
            button.dataset.tillFoundItem = i.id;
            button.append(make('span', null, i.name), make('span', 'mat-mono mat-muted', i.number));
            button.addEventListener('click', () => {
                search.value = '';
                hide();
                add(i.id, i.name);
                search.focus();
            });
            item.append(button);
            return item;
        }));
        found.hidden = items.length === 0;
        none.hidden = items.length > 0;
    };

    let timer = 0;
    search.addEventListener('input', () => {
        window.clearTimeout(timer);
        const q = search.value.trim();
        const mine = ++looked;
        if (q.length < 2) {
            hide();
            return;
        }

        timer = window.setTimeout(async () => {
            try {
                const answer = await look(q);
                if (mine === looked) {
                    offer(answer.items);
                }
            } catch {
                // the next key asks again
            }
        }, 200);
    });

    // a scanner types the number and Enter: one after the other, however fast it is
    let scans = Promise.resolve();
    $('[data-till-search]').addEventListener('submit', event => {
        event.preventDefault();
        window.clearTimeout(timer);
        looked++;
        const q = search.value.trim();
        if (!q) {
            return;
        }

        search.value = '';
        hide();
        scans = scans.then(async () => {
            try {
                const answer = await look(q);
                if (answer.exact || answer.items.length === 1) {
                    await add(answer.items[0].id, answer.items[0].name);
                } else if (answer.items.length > 0) {
                    offer(answer.items);
                } else {
                    toast(text.textNotfound.replace('{0}', q));
                }
            } catch {
                search.value = q;
                toast(text.textProblem);
            }
        });
    });

    document.querySelectorAll('[data-till-key]').forEach(key => key.addEventListener('click', () => add(key.dataset.tillKey, $('.biz-till__label', key).textContent)));

    if (contact) {
        if (cart.contactId && window.MatUi?.picker) {
            window.MatUi.picker.addOption(contact, { value: cart.contactId, name: cart.contactName || '' });
            window.MatUi.picker.set(contact, cart.contactId);
        }

        contact.addEventListener('change', () => {
            const chosen = contact.value || null;
            if (chosen === cart.contactId) {
                return;
            }

            cart.contactId = chosen;
            cart.contactName = chosen && $('.mat-picker__option[data-value="' + CSS.escape(chosen) + '"] .mat-picker__name', contact.closest('.mat-picker'))?.textContent;
            changed();
        });
    }

    // ---------------------------------------------------------------- a line

    let open = -1;
    const field = name => $('[name="' + name + '"]');
    const openLine = index => {
        const line = cart.lines[index];
        const row = quote?.lines[index];
        if (!line || lineDialog.open) {
            return;
        }

        open = index;
        $('[data-line-title]').textContent = row?.name || line.name;
        field('line-quantity').value = line.quantity;
        field('line-price').value = line.price ?? row?.price ?? '';
        field('line-price').dataset.shown = field('line-price').value;
        field('line-discount').value = line.discount || '';
        show($('[data-line-problem]'), (row?.problems || []).join(' '));
        $('[data-line-fields]').replaceChildren(...(row?.fields || []).filter(f => f.type !== 'Info').map((f, i) => {
            const wrap = make('div', 'mat-field');
            const label = make('label', 'mat-label', f.title);
            label.htmlFor = 'line-extra-' + i;
            let input;
            if (f.type === 'Select') {
                input = make('select', 'mat-select');
                input.append(new Option('', ''), ...f.options.map(o => new Option(o.label, o.value)));
            } else if (f.type === 'Lines') {
                input = make('textarea', 'mat-textarea');
                input.rows = 3;
            } else {
                input = make('input', 'mat-input');
                input.type = f.type === 'Date' ? 'date' : 'text';
            }

            input.id = label.htmlFor;
            input.value = f.value || '';
            input.dataset.lineField = f.key;
            input.dataset.type = f.type;
            input.required = f.required;
            wrap.append(label, input);
            if (f.hint) {
                wrap.append(make('p', 'mat-hint', f.hint));
            }

            return wrap;
        }));
        lineDialog.showModal();
        const extra = $('[data-line-field]', lineDialog);
        (extra && !extra.value ? extra : field('line-quantity')).focus();
        if (!extra) {
            field('line-quantity').select();
        }
    };

    $('form', lineDialog).addEventListener('submit', event => {
        event.preventDefault();
        const line = cart.lines[open];
        if (line) {
            const price = field('line-price');
            line.quantity = field('line-quantity').value.trim() || '1';
            line.price = price.value.trim() === price.dataset.shown ? line.price : price.value.trim() || null;
            line.discount = field('line-discount').value.trim() || null;
            line.fields = [...lineDialog.querySelectorAll('[data-line-field]')].map(i => ({ key: i.dataset.lineField, type: i.dataset.type, value: i.value }));
        }

        lineDialog.close();
        changed();
    });
    $('[data-line-remove]').addEventListener('click', () => {
        cart.lines.splice(open, 1);
        lineDialog.close();
        changed();
    });
    $('[data-till-clear]').addEventListener('click', () => {
        cart = empty();
        if (contact) {
            window.MatUi?.picker?.set(contact, '');
        }

        changed();
        search.focus();
    });

    // ---------------------------------------------------------------- paying

    const amount = field('pay-amount');
    const reference = field('pay-reference');
    const kind = () => $('[name="pay-kind"]:checked').value;

    // the money so far and the one in the field; an empty field means: exactly what is missing
    const money = () => [...cart.payments, ...(amount.value.trim() ? [{ kind: kind(), amount: amount.value.trim(), reference: reference.value.trim() || null }] : [])];

    const drawPay = answer => {
        if (!answer) {
            show($('[data-pay-problem]'), $('[data-till-problem]').textContent || text.textProblem);
            return;
        }

        const cash = kind() === 'Cash';
        $('[data-pay-parts]').replaceChildren(...cart.payments.map((p, index) => {
            const row = make('li', 'biz-till__part');
            const remove = make('button', 'mat-btn mat-btn--ghost mat-btn--sm', text.textRemove);
            remove.type = 'button';
            remove.addEventListener('click', () => {
                cart.payments.splice(index, 1);
                begin();
            });
            row.append(make('span', null, p.label + ' ' + p.amount), remove);
            return row;
        }));
        $('[data-pay-suggestions]').replaceChildren(...(cash ? answer.suggestions : []).map(s => {
            const button = make('button', 'mat-btn mat-btn--secondary', s.text);
            button.type = 'button';
            button.dataset.paySuggestion = s.value;
            button.addEventListener('click', () => {
                amount.value = s.value;
                payQuote();
            });
            return button;
        }));
        const typed = amount.value.trim() !== '';
        reference.closest('.mat-field').hidden = cash;
        $('[data-pay-change-row]').hidden = !answer.hasChange;
        $('[data-pay-change]').textContent = answer.changeText;

        // a part is only offered for less than the rest: the rest itself ends the sale
        const part = typed && answer.isMissing;
        $('[data-pay-part]').hidden = !part;
        $('[data-pay-finish]').hidden = part;
        show($('[data-pay-problem]'), typed && !part ? answer.paymentProblem : '');
        $('[data-pay-finish]').disabled = !answer.canPay || (typed && !!answer.paymentProblem);
    };

    let payAsked = 0;
    const payQuote = async () => {
        const mine = ++payAsked;
        const answer = await ask(money());
        if (mine === payAsked && payDialog.open) {
            drawPay(answer);
        }

        return answer;
    };

    // the parts that stand and what is left; the field is empty again
    const begin = async () => {
        save();
        amount.value = '';
        reference.value = '';
        const answer = await payQuote();
        if (answer) {
            $('[data-pay-due]').textContent = cart.payments.length > 0 ? answer.missingText : answer.totalText;
        }

        if (kind() === 'Cash') {
            amount.focus();
        }
    };

    payButton.addEventListener('click', async () => {
        await asking;
        if (!quote?.canPay) {
            return;
        }

        cart.payments = [];
        $('[name="pay-kind"][value="Cash"]').checked = true;
        $('[data-pay-due]').textContent = quote.totalText;
        payDialog.showModal();
        begin();
    });
    document.querySelectorAll('[name="pay-kind"]').forEach(k => k.addEventListener('change', payQuote));
    let typing = 0;
    amount.addEventListener('input', () => {
        window.clearTimeout(typing);
        payAsked++;
        $('[data-pay-finish]').disabled = true;
        typing = window.setTimeout(payQuote, 150);
    });
    $('[data-pay-part]').addEventListener('click', () => {
        cart.payments = money().map(p => ({ ...p, label: p.label || $('[name="pay-kind"][value="' + p.kind + '"]').closest('label').textContent.trim() }));
        begin();
    });
    payDialog.addEventListener('close', () => {
        if (!cart.pending) {
            cart.payments = [];
            save();
            ask();
        }
    });

    $('form', payDialog).addEventListener('submit', async event => {
        event.preventDefault();
        const finish = $('[data-pay-finish]');
        if (finish.disabled || finish.hidden || cart.pending) {
            return;
        }

        finish.disabled = true;
        window.clearTimeout(typing);
        const answer = await payQuote();
        if (!answer?.canPay || (amount.value.trim() && answer.paymentProblem)) {
            return;
        }

        // nothing typed: exactly the rest, in the chosen way (nothing at all for a sale that costs nothing)
        finish.disabled = true;
        const parts = money().map(p => ({ kind: p.kind, amount: p.amount, reference: p.reference }));
        if (!amount.value.trim() && answer.isMissing) {
            parts.push({ kind: kind(), amount: answer.missing, reference: reference.value.trim() || null });
        }

        cart.pending = JSON.stringify({ ...body(parts), total: answer.total });
        save();
        await send();
    });

    let sending = false;
    const send = async () => {
        if (sending) {
            return;
        }

        sending = true;
        try {
            const { ok, data } = await post('Pay', { Cart: cart.pending, Key: cart.key });
            lostDialog.close();
            if (ok) {
                cart = empty();
                quote = null;
                save();
                payDialog.close();
                draw();
                done(data);
                return;
            }

            // a clear no: nothing was sold, the basket is open again
            cart.pending = null;
            save();
            const answer = await ask(cart.payments);
            if (payDialog.open) {
                drawPay(answer);
                show($('[data-pay-problem]'), data.detail || text.textProblem);
            } else {
                toast(data.detail || text.textProblem);
            }
        } catch (problem) {
            show($('[data-lost-text]'), problem.said || (problem.session ? text.textSession : text.textLost));
            if (!lostDialog.open) {
                lostDialog.showModal();
            }
        } finally {
            sending = false;
        }
    };
    $('[data-lost-again]').addEventListener('click', () => send());

    // whether the sale is there is not known yet: this question does not go away
    lostDialog.addEventListener('cancel', event => event.preventDefault());

    const done = sale => {
        $('[data-done-change-row]').hidden = !sale.hasChange;
        $('[data-done-change]').textContent = sale.changeText;
        $('[data-done-number]').textContent = sale.number;
        $('[data-done-total]').textContent = sale.totalText;
        $('[data-done-receipt]').href = sale.receipt;
        doneDialog.showModal();
        $('[data-done-next]').focus();
    };
    $('[data-done-next]').addEventListener('click', () => doneDialog.close());
    doneDialog.addEventListener('close', () => {
        if (contact) {
            window.MatUi?.picker?.set(contact, '');
        }

        search.focus();
    });

    // ---------------------------------------------------------------- start

    save();
    draw();
    if (cart.pending) {
        send();
    } else {
        ask();
    }
})();
