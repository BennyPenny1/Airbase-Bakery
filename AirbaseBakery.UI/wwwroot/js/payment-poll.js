// After paying: wait for the payment to be confirmed, then show the finished order.
(function () {
    const el = document.querySelector('[data-status-url]');
    if (!el) return;
    const url = el.dataset.statusUrl;
    const done = el.dataset.doneUrl || window.location.href;
    let attempts = 0;
    const maxAttempts = 24;
    async function poll() {
        if (!el.isConnected) return; // they moved on to another page
        attempts++;
        try {
            // Stripe normally tells the site within seconds. When it doesn't, the site asks Stripe now and then.
            const late = attempts % 4 === 0;
            const res = await fetch(late ? url + (url.includes('?') ? '&' : '?') + 'ask=true' : url, { credentials: 'same-origin' });
            if (res.ok) {
                const data = await res.json();
                if (data.paid || (data.status && data.status !== 'Pending')) {
                    window.location.assign(done);
                    return;
                }
            }
        } catch (_) { /* retry */ }
        if (attempts < maxAttempts) {
            setTimeout(poll, 2500);
        } else {
            const link = document.createElement('a');
            link.className = 'btn btn-sm btn-outline-primary';
            link.href = done;
            link.textContent = 'Refresh status';
            el.replaceChildren(link);
        }
    }
    setTimeout(poll, 2000);
})();
