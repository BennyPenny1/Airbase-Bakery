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
    const countWrap = document.getElementById('req-custom-count-wrap');
    const emailWrap = document.getElementById('req-email-wrap');
    const submitLabel = document.getElementById('req-submit-label');

    if (!catalogRadio || !dateRadio) return;

    function syncRequestType() {
        const isDate = dateRadio.checked;
        if (targetWrap) targetWrap.hidden = isDate;
        if (dateWrap) dateWrap.hidden = !isDate;
        if (dateInput) dateInput.required = isDate;
        if (countWrap) countWrap.hidden = !isDate;
        if (emailWrap) emailWrap.hidden = isDate;
        if (photosWrap) {
            photosWrap.hidden = !isDate;
            // Or a photo that can't be used would stop the form from where nobody sees it.
            photosWrap.querySelectorAll('input').forEach(input => { input.disabled = !isDate; });
        }
        document.querySelectorAll('[data-date-only]').forEach(el => { el.hidden = !isDate; });
        document.querySelectorAll('[data-next-only]').forEach(el => { el.hidden = isDate; });
        document.querySelectorAll('[data-date-smallest]').forEach(input => { input.dataset.smallest = isDate ? input.dataset.dateSmallest : 0; });
        if (heading) heading.textContent = isDate ? 'Request a private pickup' : 'Bake requests';
        if (descLabel) descLabel.textContent = isDate ? 'Custom bake or notes' : 'Custom bake idea';
        if (descInput) {
            descInput.placeholder = isDate
                ? 'A custom bake or decoration, your preferred time, or event details'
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

    // "4 of 12 bakes", next to the smallest order for a private pickup date.
    const runningCount = document.getElementById('req-running-count');
    if (runningCount) {
        const amounts = Array.from(document.querySelectorAll('[data-date-smallest], [name="Input.CustomQuantity"]'));
        const needed = Number(runningCount.dataset.needed);
        const count = () => {
            const total = amounts.reduce((sum, input) => sum + (parseInt(input.value, 10) || 0), 0);
            runningCount.textContent = total < needed ? `${total} of ${needed} bakes` : `${total} bakes`;
        };
        amounts.forEach(input => ['input', 'change'].forEach(name => input.addEventListener(name, count)));
        window.addEventListener('pageshow', count);
        count();
    }

    catalogRadio.addEventListener('change', syncRequestType);
    dateRadio.addEventListener('change', syncRequestType);
})();
