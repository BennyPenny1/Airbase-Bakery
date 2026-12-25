// Keeps the reward calculator in step with the form while the owner types.
(function () {
    document.querySelectorAll('[data-live-form]').forEach(form => {
        const box = form.querySelector('[data-live]');
        let wait = null;
        let latest = 0;

        async function refresh() {
            const mine = ++latest;
            const query = new URLSearchParams(new FormData(form));
            query.delete('__RequestVerificationToken');
            // The page's own address already has a tab in it.
            const address = new URL(box.dataset.live, location.origin);
            query.forEach((value, name) => address.searchParams.append(name, value));
            try {
                const answer = await fetch(address);
                if (answer.ok && !answer.redirected && mine === latest) {
                    const text = await answer.text();
                    if (mine === latest) box.innerHTML = text;
                }
            } catch {
                // The numbers stay as they were until the next change.
            }
        }

        form.addEventListener('input', () => {
            clearTimeout(wait);
            wait = setTimeout(refresh, 250);
        });
        box.addEventListener('click', e => {
            const use = e.target.closest('[data-use-points]');
            if (!use) return;
            const points = form.querySelector('[data-points]');
            points.value = use.dataset.usePoints;
            points.focus();
            refresh();
        });
        refresh();
    });
})();
