// Custom request form: switch wording and fields between next-order and custom-date requests.
(function () {
    const catalogRadio = document.getElementById('req-type-catalog');
    const dateRadio = document.getElementById('req-type-date');
    const targetWrap = document.getElementById('target-pickup-wrap');
    const dateWrap = document.getElementById('req-date-wrap');
    const dateInput = document.getElementById('req-date-input');
    const photosWrap = document.getElementById('req-photos-wrap');
    const descLabel = document.getElementById('req-desc-label');
    const descInput = document.getElementById('req-desc-input');
    const heading = document.getElementById('custom-request-heading');
    const emailWrap = document.getElementById('req-email-wrap');
    const submitLabel = document.getElementById('req-submit-label');

    if (!catalogRadio || !dateRadio) return;

    function syncRequestType() {
        const isDate = dateRadio.checked;
        if (targetWrap) targetWrap.hidden = isDate;
        if (dateWrap) dateWrap.hidden = !isDate;
        if (dateInput) dateInput.required = isDate;
        if (emailWrap) emailWrap.hidden = isDate;
        if (photosWrap) {
            photosWrap.hidden = !isDate;
            // Or a photo that can't be used would stop the form from where nobody sees it.
            photosWrap.querySelectorAll('input').forEach(input => { input.disabled = !isDate; });
        }
        document.querySelectorAll('[data-date-only]').forEach(el => { el.hidden = !isDate; });
        document.querySelectorAll('[data-next-only]').forEach(el => { el.hidden = isDate; });
        if (heading) heading.textContent = isDate ? 'Request a private pickup' : 'Bake requests';
        if (descLabel) descLabel.textContent = isDate ? 'Custom bake or notes' : 'Custom bake idea';
        if (descInput) {
            descInput.placeholder = isDate
                ? 'A custom bake and how many, your preferred time, or event details'
                : 'Want a custom bake or a twist on the lineup? Share your idea here.';
        }
        // Signing in comes back to the kind of request they picked.
        document.querySelectorAll('[data-request-sign-in]').forEach(link => {
            const url = new URL(link.href);
            const back = new URL(url.searchParams.get('returnUrl'), location.origin);
            if (isDate) back.searchParams.set('reason', 'date');
            else back.searchParams.delete('reason');
            url.searchParams.set('returnUrl', back.pathname + back.search);
            link.href = url.href;
        });
        if (submitLabel) submitLabel.textContent = isDate ? 'Send private pickup request' : 'Send bake request';
    }

    // A bake can have a different smallest order and sets for private pickups. What they picked goes up to the next amount that works.
    function syncAmounts() {
        document.querySelectorAll('[data-date-amounts]').forEach(box => {
            const list = dateRadio.checked ? box.dataset.dateAmounts : box.dataset.nextAmounts;
            if (!list) return; // the same on both
            const amounts = list.split(',').map(Number);
            const smallest = amounts[0], most = amounts.at(-1), sets = amounts.length > 1 ? amounts[1] - smallest : smallest;
            const input = box.querySelector('input[type=number]');
            const [fewer, more] = box.querySelectorAll('[data-step]');
            input.dataset.smallest = smallest;
            input.max = most;
            fewer.dataset.step = -sets;
            more.dataset.step = sets;
            const picked = parseInt(input.value, 10) || 0;
            if (picked > 0) input.value = amounts.find(amount => amount >= picked) ?? most;
        });
    }

    [catalogRadio, dateRadio].forEach(radio => radio.addEventListener('change', () => {
        syncRequestType();
        syncAmounts();
    }));
})();
