// Store settings: live preview of the maintenance page.
(function () {
    const bind = (id, prevId, fallback) => {
        const el = document.getElementById(id);
        const prev = document.getElementById(prevId);
        if (!el || !prev) return;
        el.addEventListener('input', () => { prev.textContent = el.value.trim() || fallback; });
    };
    bind('maint-badge', 'maint-prev-badge', 'Oven warming up');
    bind('maint-heading', 'maint-prev-heading', "We'll be back soon");
    bind('maint-message', 'maint-prev-message', 'We are undergoing a little maintenance. Thanks for your patience.');
    bind('maint-footer', 'maint-prev-footer', 'see you next pickup day!');
    const dateEl = document.getElementById('maint-date');
    const datePrev = document.getElementById('maint-prev-date');
    if (dateEl && datePrev) {
        const tbd = document.getElementById('maint-tbd');
        const syncDate = () => {
            dateEl.disabled = tbd.checked;
            if (tbd.checked) { datePrev.textContent = 'Reopening date: TBD'; return; }
            if (!dateEl.value) { datePrev.textContent = ''; return; }
            const p = dateEl.value.split('-').map(Number);
            const dt = new Date(p[0], p[1] - 1, p[2]);
            datePrev.textContent = 'Reopening ' + dt.toLocaleDateString('en-US', { month: 'long', day: 'numeric', year: 'numeric' });
        };
        tbd.addEventListener('change', syncDate);
        dateEl.addEventListener('input', syncDate);
        dateEl.addEventListener('change', syncDate);
    }
})();
