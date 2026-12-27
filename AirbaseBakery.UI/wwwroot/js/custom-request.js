// Custom request form: switch wording and fields between next-order and custom-date requests.
(function () {
    const catalogRadio = document.getElementById('req-type-catalog');
    const dateRadio = document.getElementById('req-type-date');
    const nextNote = document.getElementById('next-order-disclaimer');
    const dateNote = document.getElementById('custom-date-disclaimer');
    const stepsDate = document.getElementById('steps-date');
    const stepsNext = document.getElementById('steps-next');
    const targetWrap = document.getElementById('target-pickup-wrap');
    const dateWrap = document.getElementById('req-date-wrap');
    const dateInput = document.getElementById('req-date-input');
    const photosWrap = document.getElementById('req-photos-wrap');
    const descLabel = document.getElementById('req-desc-label');
    const descInput = document.getElementById('req-desc-input');
    const heading = document.getElementById('custom-request-heading');
    const introLead = document.getElementById('intro-copy-lead');
    const introBody = document.getElementById('intro-copy-body');
    const countWrap = document.getElementById('req-custom-count-wrap');
    const emailWrap = document.getElementById('req-email-wrap');
    const submitLabel = document.getElementById('req-submit-label');

    if (!catalogRadio || !dateRadio) return;

    function syncRequestType() {
        const isDate = dateRadio.checked;
        if (nextNote) nextNote.hidden = isDate;
        if (dateNote) dateNote.hidden = !isDate;
        if (stepsDate) stepsDate.hidden = !isDate;
        if (stepsNext) stepsNext.hidden = isDate;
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
        document.querySelectorAll('[data-date-smallest]').forEach(input => { input.dataset.smallest = isDate ? input.dataset.dateSmallest : 0; });
        if (heading) heading.textContent = isDate ? 'Request a custom pickup date' : 'Next order request';
        if (introLead) {
            introLead.textContent = isDate
                ? "Need something baked for a date that isn't on the pickup schedule? Let me know the day you're hoping for and what you'd like."
                : "Tell me which flavors and quantities you'd love to see on the next pickup date — plus any custom bake idea.";
        }
        if (introBody) {
            introBody.textContent = isDate
                ? 'Private pickup dates are subject to availability and may include an additional service fee, which will always be shown clearly in your quote before you pay.'
                : "This is a request, not a confirmed order, and nothing is charged. Final flavors and quantities on the next pickup date may vary based on overall demand.";
        }
        if (descLabel) descLabel.textContent = isDate ? 'Custom bake or notes' : 'Custom flavor or bake idea';
        if (descInput) {
            descInput.placeholder = isDate
                ? 'A custom flavor or decoration, your preferred time, or event details'
                : 'Want a custom flavor or twist on the lineup? Share your idea here.';
        }
        if (submitLabel) submitLabel.textContent = isDate ? 'Send date request' : 'Send next order request';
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
