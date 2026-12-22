// Waiting for the confirmation of a code in MatCloud (/Settings/Connections/MatCloud): every three seconds it asks MatBiz where the sign-in stands
// (?handler=State; the server asks MatCloud by itself) and opens the page anew once it is decided, or when another code is valid than the one it shows
// (somebody cancelled and started again elsewhere). Without JavaScript "Jetzt prüfen" does the same.
(() => {
    const box = document.querySelector('[data-cloud-link]');
    if (!box) {
        return;
    }

    const wait = 3000;
    const ask = async () => {
        try {
            const response = await fetch(box.dataset.cloudLink, { headers: { Accept: 'application/json' }, credentials: 'same-origin', cache: 'no-store' });
            if (response.ok && (response.headers.get('Content-Type') || '').includes('json')) {
                const now = await response.json();
                if (now.state !== 'Pending' || now.code !== box.dataset.cloudCode) {
                    // the address, not reload(): the page may be the answer of a form
                    window.location.replace(window.location.pathname);
                    return;
                }
            }
        } catch {
            // offline for a moment: the next question may be answered
        }

        window.setTimeout(ask, wait);
    };

    window.setTimeout(ask, wait);
})();
