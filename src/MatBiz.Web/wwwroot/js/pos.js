// The till (E-10, without a build step). The basket lives in the browser (sessionStorage, one per till), every figure comes from the server: after each change
// the basket goes to ?handler=Quote, and what comes back is written into the page.
//
// Selling: the basket gets a key with its first line. What is sent to ?handler=Pay is kept word for word (cart.pending) until the server gave a definite answer.
// When the answer is lost (network, a restart, a session that ended), the same words go out again with the same key, also after the page was loaded anew: the
// server then answers with the sale it made, never with a second one. Until then nothing in the basket changes and the question cannot be closed. A copy of
// such a sale lies in localStorage: when its tab is gone (closed, crashed), the next page of this till asks the question. A tab that is still there keeps its
// copy fresh (until), so that no other one takes it.
//
// The amount in the dialog to pay (shown) is the amount that is sent. When a new quote has another one, the dialog shows it and waits for another press.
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
    // lost: an answer to these words did not come, so a sale with this key may be there
    const empty = () => ({ person: text.person, key: null, startedAt: null, contactId: null, contactName: null, lines: [], payments: [], pending: null, lost: false });

    // every request has an end: a sale may take its time, a price or a search may not
    const payLimit = 30000;
    const askLimit = 10000;

    // the sales without an answer of this till, each under its key; one is free when its tab said goodbye or was silent for longer than a sale may take
    const openStore = 'matbiz.pos.open.' + text.company + '.' + text.till + '.';
    const fresh = payLimit + 5000;
    const openSales = () => {
        try {
            return Object.keys(window.localStorage).filter(k => k.startsWith(openStore)).map(k => JSON.parse(window.localStorage.getItem(k)))
                .filter(o => o?.cart?.pending && o.cart.key && Array.isArray(o.cart.lines)).map(o => ({ ...o, free: !(o.until > Date.now() && o.until <= Date.now() + fresh) }));
        } catch {
            return [];
        }
    };
    const keepOpen = until => {
        if (cart.pending) {
            try {
                window.localStorage.setItem(openStore + cart.key, JSON.stringify({ until: until ?? Date.now() + fresh, cart }));
            } catch {
                // a full or forbidden store: the question lives as long as the tab
            }
        }
    };
    const answered = key => {
        try {
            window.localStorage.removeItem(openStore + key);
        } catch {
            // nothing was kept
        }
    };
    const load = () => {
        try {
            const kept = JSON.parse(window.sessionStorage.getItem(store) || 'null');
            if (kept?.pending && openSales().some(o => o.cart.key === kept.key && !o.free)) {
                // a copy of a tab that is still at it
                return empty();
            }

            // a basket somebody else left is not taken over, a sale without an answer is a question for everybody
            if (!kept || !Array.isArray(kept.lines) || (kept.person !== text.person && !kept.pending)) {
                return empty();
            }

            kept.lines.forEach(l => { l.id ??= id(); });
            kept.payments = [];
            kept.lost = kept.lost || !!kept.pending;
            if (!contact) {
                // nobody sees the customer here, so none is sent
                kept.contactId = kept.contactName = null;
            }

            return kept;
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

        keepOpen();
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
        const signal = AbortSignal.timeout(handler === 'Pay' ? payLimit : askLimit);
        const response = await fetch(url, { method: 'POST', body: data, headers: { Accept: 'application/json' }, credentials: 'same-origin', signal });
        const isJson = (response.headers.get('content-type') || '').includes('json');
        if (!isJson || response.status === 401 || response.status === 400) {
            // a page instead of an answer: of the sign-in, of a right or a module that is gone, or of something on the way
            const problem = new Error(text.textSession);
            problem.session = response.redirected || [400, 401, 403, 404].includes(response.status);
            throw problem;
        }

        const answer = await response.json();
        if (response.status >= 500 || response.status === 429 || response.status === 408) {
            throw new Error(text.textLost);
        }

        if (!response.ok && response.status !== 422 && response.status !== 403) {
            // not the till that answers (the browser works in another company by now, the module is off): whether an earlier try went through is not known here
            const problem = new Error(answer.detail || text.textProblem);
            problem.said = problem.message;
            throw problem;
        }

        return { ok: response.ok, data: answer };
    };

    // payments stand; typed is the one still in the field
    const body = (payments, typed) => ({
        registerId: text.till,
        contactId: cart.contactId,
        startedAt: cart.startedAt,
        lines: cart.lines.map(l => ({ itemId: l.itemId, quantity: l.quantity, price: l.price, discount: l.discount, fields: l.fields })),
        payments,
        typed: typed || undefined,
    });

    // ---------------------------------------------------------------- the basket

    let asked = 0;
    let asking = null;

    // the last quote got no answer at all: the next press asks again
    let failed = false;
    const ask = typed => {
        const mine = ++asked;
        const lines = cart.lines.map(l => l.id);
        const run = async () => {
            if (cart.lines.length === 0) {
                failed = false;
                quote = null;
                draw();
                return null;
            }

            try {
                const { ok, data } = await post('Quote', { Cart: JSON.stringify(body(cart.payments, typed)) });
                if (mine !== asked) {
                    return null;
                }

                failed = false;
                if (ok) {
                    quote = { ...data, of: lines };

                    // what modules ask for at a line is kept: the line can be corrected while there is no quote
                    cart.lines.forEach(l => { l.known = rowOf(l)?.fields.map(f => ({ ...f, value: null })) ?? l.known; });
                    save();
                    draw();
                    return data;
                }

                quote = null;
                draw(data.detail || text.textProblem);
            } catch (problem) {
                if (mine === asked) {
                    failed = true;
                    quote = null;
                    draw(problem.said || (problem.session ? text.textSession : text.textProblem));
                }
            }

            return null;
        };
        asking = run();
        return asking;
    };

    /** What the last quote says of a line; nothing while there is none. */
    const rowOf = line => {
        const at = quote ? quote.of.indexOf(line.id) : -1;
        return at < 0 ? undefined : quote.lines[at];
    };

    const draw = problem => {
        const list = $('[data-till-lines]');
        list.replaceChildren(...cart.lines.map((line, index) => {
            const row = rowOf(line);
            const item = make('li');
            const button = make('button', 'biz-till__line');
            button.type = 'button';
            button.dataset.tillLineOpen = String(index);
            const name = make('span', null, row?.name || line.name);
            name.append(make('span', 'biz-till__how', row?.how || line.quantity));
            (row?.problems || []).forEach(p => name.append(make('span', 'mat-error', p)));
            button.append(name, make('strong', 'mat-nowrap', row?.amountText || ''));
            button.addEventListener('click', () => openLine(line));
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
        payButton.disabled = quote ? !quote.canPay : !failed || !some;
    };

    const changed = () => {
        save();
        return ask();
    };

    /** While a sale has no answer nothing in the basket changes: its question comes back instead. */
    const stuck = () => {
        if (cart.pending && !lostDialog.open) {
            if (sending) {
                waiting();
            } else {
                unanswered({});
            }
        }

        return !!cart.pending;
    };

    const add = async (itemId, name) => {
        if (stuck()) {
            return;
        }

        if (payDialog.open) {
            // the amount is on the table already
            toast(text.textProblem);
            return;
        }

        cart.key ??= id();
        cart.startedAt ??= new Date().toISOString();
        const same = cart.lines.find(l => l.itemId === itemId && !l.price && !l.discount && /^\d+$/.test(l.quantity));
        const line = same || { id: id(), itemId, name, quantity: '1', price: null, discount: null, fields: [] };
        if (same) {
            same.quantity = String(Number(same.quantity) + 1);
        } else {
            cart.lines.push(line);
        }

        draw();
        const answer = await changed();
        const row = answer && cart.lines.includes(line) && !cart.pending && !payDialog.open ? rowOf(line) : null;

        // what has to be said is asked at once: a serial number, a price nobody knows
        if (row && (row.fields.some(f => f.required) || (row.problems.length > 0 && !same))) {
            openLine(line);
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
        const response = await fetch(url, { headers: { Accept: 'application/json' }, credentials: 'same-origin', signal: AbortSignal.timeout(askLimit) });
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

    // how many of them did not end in the basket
    let missed = 0;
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
                    missed++;
                    offer(answer.items);
                } else {
                    missed++;
                    toast(text.textNotfound.replace('{0}', q));
                }
            } catch {
                missed++;
                search.value = q;
                toast(text.textProblem);
            }
        });
    });

    document.querySelectorAll('[data-till-key]').forEach(key => key.addEventListener('click', () => add(key.dataset.tillKey, $('.biz-till__label', key).textContent)));

    /** No customer in the field any more. */
    const forget = () => {
        if (contact) {
            window.MatUi?.picker?.set(contact, '');
        }
    };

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

            if (stuck()) {
                window.MatUi?.picker?.set(contact, cart.contactId || '');
                return;
            }

            cart.contactId = chosen;
            cart.contactName = chosen && $('.mat-picker__option[data-value="' + CSS.escape(chosen) + '"] .mat-picker__name', contact.closest('.mat-picker'))?.textContent;
            changed();
        });
    }

    // ---------------------------------------------------------------- a line

    let open = null;
    const field = name => $('[name="' + name + '"]');
    const openLine = line => {
        if (stuck() || !cart.lines.includes(line) || lineDialog.open) {
            return;
        }

        // without a quote (another line is wrong, the network is away) the fields are the ones known from before; what stands in the basket goes before both
        const row = rowOf(line);
        const own = key => line.fields.find(f => f.key === key)?.value;
        const fields = (row?.fields || line.known || []).filter(f => f.type !== 'Info').map(f => ({ ...f, value: own(f.key) || f.value }));
        open = line;
        $('[data-line-title]').textContent = row?.name || line.name;
        field('line-quantity').value = line.quantity;
        field('line-price').value = line.price ?? row?.price ?? '';
        field('line-price').dataset.shown = field('line-price').value;
        field('line-discount').value = line.discount || '';
        show($('[data-line-problem]'), (row?.problems || []).join(' '));
        $('[data-line-fields]').replaceChildren(...fields.map((f, i) => {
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
        const line = open;
        if (stuck()) {
            lineDialog.close();
            return;
        }

        if (cart.lines.includes(line)) {
            const price = field('line-price');
            line.quantity = field('line-quantity').value.trim() || '1';
            line.price = price.value.trim() === price.dataset.shown ? line.price : price.value.trim() || null;
            line.discount = field('line-discount').value.trim() || null;
            if (rowOf(line) || line.known) {
                line.fields = [...lineDialog.querySelectorAll('[data-line-field]')].map(i => ({ key: i.dataset.lineField, type: i.dataset.type, value: i.value }));
            }
        }

        lineDialog.close();
        changed();
    });
    $('[data-line-remove]').addEventListener('click', () => {
        lineDialog.close();
        if (stuck()) {
            return;
        }

        cart.lines = cart.lines.filter(l => l !== open);
        draw();
        changed();
    });
    $('[data-till-clear]').addEventListener('click', () => {
        if (stuck()) {
            return;
        }

        cart = empty();
        forget();
        window.setTimeout(adopt);

        changed();
        search.focus();
    });

    // ---------------------------------------------------------------- paying

    const amount = field('pay-amount');
    const reference = field('pay-reference');
    const kind = () => $('[name="pay-kind"]:checked').value;

    const finish = $('[data-pay-finish]');

    // the money in the field, beside the payments that stand; an empty field means: exactly what is missing
    const typed = () => amount.value.trim() ? { kind: kind(), amount: amount.value.trim(), reference: reference.value.trim() || null } : null;

    // the total the person sees in the dialog, and the word that it changed
    let shown = null;
    let note = '';

    const drawPay = answer => {
        if (!answer) {
            // no answer at all: the next press asks again
            finish.disabled = !failed;
            show($('[data-pay-problem]'), $('[data-till-problem]').textContent || text.textProblem);
            return;
        }

        if (answer.total !== shown) {
            note = text.textChanged.replace('{0}', answer.totalText);
            shown = answer.total;
        }

        $('[data-pay-due]').textContent = answer.dueText;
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
        reference.closest('.mat-field').hidden = cash;
        $('[data-pay-change-row]').hidden = !answer.hasChange;
        $('[data-pay-change]').textContent = answer.changeText;

        // a part is only offered for less than the rest: the rest itself ends the sale
        const part = !!typed() && answer.isMissing;
        const problem = answer.isMissing ? '' : answer.paymentProblem;
        $('[data-pay-part]').hidden = !part;
        finish.hidden = part;
        show($('[data-pay-problem]'), problem || note);
        finish.disabled = part || !answer.canPay || !!problem;
    };

    let payAsked = 0;
    const payQuote = async () => {
        const mine = ++payAsked;
        const answer = await ask(typed());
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
        await payQuote();
        if (kind() === 'Cash') {
            amount.focus();
        }
    };

    // what was scanned before the press belongs to this sale: first it is in the basket and has its price
    const settled = async () => {
        let last;
        let price;
        do {
            [last, price] = [scans, asking];
            await last;
            await asking;
        } while (last !== scans || price !== asking);
    };

    let opening = false;
    payButton.addEventListener('click', async () => {
        if (opening || stuck()) {
            return;
        }

        const before = missed;
        opening = true;
        payButton.classList.add('is-loading');
        await settled();
        if (failed) {
            await ask();
        }

        opening = false;
        payButton.classList.remove('is-loading');
        if (stuck() || missed !== before || !quote?.canPay || lineDialog.open || payDialog.open) {
            return;
        }

        cart.payments = [];
        $('[name="pay-kind"][value="Cash"]').checked = true;
        [shown, note] = [quote.total, ''];
        $('[data-pay-due]').textContent = quote.totalText;
        finish.disabled = true;
        payDialog.showModal();
        begin();
    });
    document.querySelectorAll('[name="pay-kind"]').forEach(k => k.addEventListener('change', payQuote));
    let typing = 0;
    amount.addEventListener('input', () => {
        window.clearTimeout(typing);
        payAsked++;
        finish.disabled = true;
        typing = window.setTimeout(payQuote, 150);
    });
    $('[data-pay-part]').addEventListener('click', () => {
        const part = typed();
        if (part) {
            cart.payments.push({ ...part, label: $('[name="pay-kind"][value="' + part.kind + '"]').closest('label').textContent.trim() });
            begin();
        }
    });
    payDialog.addEventListener('cancel', event => {
        if (cart.pending) {
            event.preventDefault();
        }
    });
    payDialog.addEventListener('close', () => {
        // a browser closes it at the second Esc whatever the page says: the sale is on its way all the same
        if (!stuck()) {
            cart.payments = [];
            save();
            ask();
        }
    });

    $('form', payDialog).addEventListener('submit', async event => {
        event.preventDefault();
        if (finish.disabled || finish.hidden || stuck()) {
            return;
        }

        const seen = shown;
        note = '';
        finish.disabled = true;
        window.clearTimeout(typing);
        const answer = await payQuote();

        // refused, closed or typed on meanwhile: the dialog says so. Another total is shown now and needs a press of its own
        if (!answer || !payDialog.open || finish.disabled || finish.hidden || answer.total !== seen) {
            return;
        }

        // nothing typed: exactly the rest, in the chosen way (nothing at all for a sale that costs nothing)
        finish.disabled = true;
        const parts = [...cart.payments, typed()].filter(Boolean).map(p => ({ kind: p.kind, amount: p.amount, reference: p.reference }));
        if (!typed() && answer.isMissing) {
            parts.push({ kind: kind(), amount: answer.missing, reference: reference.value.trim() || null });
        }

        cart.key ??= id();
        cart.pending = JSON.stringify({ ...body(parts), total: seen });
        save();
        await send();
    });

    // the dialog of a sale without an answer: on its way (nothing to press), or the question whether it arrived
    const tell = (title, message, button) => {
        $('[data-lost-title]').textContent = title;
        $('[data-lost-text]').textContent = message;
        $('[data-lost-foot]').hidden = !button;
        $('[data-lost-again]').hidden = button !== 'again';
        $('[data-lost-reload]').hidden = button !== 'reload';

        // sending does not help, or nobody knows this sale any more: look whether it is there, then drop it
        const way = !!button && (cart.adopted || cart.tries > 2);
        document.querySelectorAll('[data-lost-receipts], [data-lost-drop]').forEach(b => { b.hidden = !way; });
        if (!lostDialog.open) {
            lostDialog.showModal();
        }
    };
    const waiting = () => tell(text.titleSending, text.textSending, null);

    // signed out, or another company in the browser: sending again from this page changes nothing, loading it anew does
    const unanswered = problem => tell(text.titleLost, problem.said || (problem.session ? text.textSession : text.textLost), problem.said || problem.session ? 'reload' : 'again');

    // while the sale is on its way the dialog to pay takes nothing and does not close
    const hold = on => {
        payDialog.toggleAttribute('data-static', on);
        $('form', payDialog).inert = on;
        finish.classList.toggle('is-loading', on);
    };

    let sending = false;
    const send = async () => {
        if (sending || !cart.pending) {
            return;
        }

        const { key, pending } = cart;
        let answer = null;
        let problem = null;
        sending = true;
        hold(true);
        if (!payDialog.open || lostDialog.open) {
            waiting();
        }

        try {
            answer = await post('Pay', { Cart: pending, Key: key });
            if (cart.lost && answer.data.code === 'forbidden') {
                // the right was taken away since: whether the earlier try went through is not said
                problem = { said: answer.data.detail };
            }
        } catch (lost) {
            problem = lost;
        }

        sending = false;
        if (problem) {
            cart.lost = true;
            cart.tries = (cart.tries || 0) + 1;
            save();
            unanswered(problem);
        } else if (answer.ok) {
            answered(key);
            cart = empty();
            quote = null;
            save();
            hold(false);
            lostDialog.close();
            payDialog.close();
            draw();
            done(answer.data);
        } else {
            await refused(answer.data);
        }
    };

    // a clear no: nothing was sold, the basket is open again
    const refused = async data => {
        answered(cart.key);
        cart.pending = null;
        cart.lost = cart.adopted = false;
        cart.tries = 0;
        let message = data.detail || text.textProblem;
        if (data.code === 'key_reused') {
            // a copy of this basket was sold already (a duplicated tab, one restored after a crash): whether this is another customer only a person knows
            cart.key = id();
            message = text.textReused;
        }

        if (cart.person !== text.person) {
            cart = empty();
            forget();
        }

        save();
        hold(false);
        lostDialog.close();
        if (payDialog.open) {
            await payQuote();
            show($('[data-pay-problem]'), message);
        } else {
            cart.payments = [];
            await ask();
            toast(message);
        }
    };
    $('[data-lost-again]').addEventListener('click', () => send());
    let reloading = false;
    $('[data-lost-reload]').addEventListener('click', () => {
        reloading = true;
        window.location.reload();
    });
    $('[data-lost-drop]').addEventListener('click', async () => {
        const sure = await window.MatUi.confirm(text.textDrop, { danger: true, title: text.titleDrop, ok: text.textDropYes, cancel: text.textDropNo });
        if (!sure || sending || !cart.pending) {
            return;
        }

        answered(cart.key);
        cart = empty();
        quote = null;
        save();
        hold(false);
        lostDialog.close();
        payDialog.close();
        forget();
        ask();
        window.setTimeout(adopt);
    });

    // whether the sale is there is not known yet: this question does not go away, also when a browser closes it at the second Esc
    lostDialog.addEventListener('cancel', event => event.preventDefault());
    lostDialog.addEventListener('close', () => stuck());

    const done = sale => {
        $('[data-done-change-row]').hidden = !sale.hasChange;
        $('[data-done-change]').textContent = sale.changeText;
        $('[data-done-number]').textContent = sale.number;
        $('[data-done-total]').textContent = sale.totalText;
        $('[data-done-receipt]').hidden = !sale.receipt;
        $('[data-done-receipt]').href = sale.receipt || '';
        doneDialog.showModal();
        $('[data-done-next]').focus();
    };
    $('[data-done-next]').addEventListener('click', () => doneDialog.close());
    doneDialog.addEventListener('close', () => {
        forget();
        adopt();
        search.focus();
    });

    // ---------------------------------------------------------------- a sale whose tab is gone

    /** Asks about a sale without an answer that no tab looks after, as soon as nothing else is in the basket. */
    let watching = 0;
    const adopt = () => {
        window.clearTimeout(watching);
        const open = openSales();
        if (cart.pending || cart.lines.length > 0 || open.length === 0) {
            return;
        }

        const free = open.find(o => o.free);
        if (!free) {
            watching = window.setTimeout(adopt, Math.min(...open.map(o => o.until)) - Date.now() + 100);
            return;
        }

        cart = { ...empty(), ...free.cart, payments: [], lost: true, adopted: true };
        quote = null;
        save();
        draw();
        unanswered({});
    };
    window.setInterval(() => keepOpen(), 10000);
    window.addEventListener('pagehide', () => keepOpen(0));
    window.addEventListener('pageshow', event => event.persisted && keepOpen());
    window.addEventListener('beforeunload', event => {
        if (cart.pending && !reloading) {
            event.preventDefault();
            event.returnValue = '';
        }
    });

    // ---------------------------------------------------------------- start

    save();
    draw();
    if (cart.pending && cart.adopted) {
        unanswered({});
    } else if (cart.pending) {
        send();
    } else {
        ask();
        adopt();
    }
})();
