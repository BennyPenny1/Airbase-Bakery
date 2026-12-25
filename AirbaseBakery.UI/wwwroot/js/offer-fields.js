// Shows the boxes that belong to the chosen kind of offer, on promos and loyalty rewards.
(function () {
    document.querySelectorAll('select[id$="_DiscountType"]').forEach(kind => {
        const form = kind.form;
        const value = form.querySelector('[id$="_Value"]');
        const gift = form.querySelector('[data-offer-gift]');
        function sync() {
            form.querySelectorAll('[data-offer-kinds]').forEach(part =>
                part.hidden = !part.dataset.offerKinds.split(' ').includes(kind.value));
            form.querySelector('[data-offer-own-gift]').hidden = !!gift.value;
            const percent = kind.value === 'percent';
            value.min = value.step = percent ? '1' : '0.01';
            value.max = percent ? '100' : '10000';
            // The browser can't point at a mistake in a box that isn't shown.
            form.querySelectorAll('[data-offer-kinds] input, [data-offer-kinds] select').forEach(input =>
                input.disabled = !!input.closest('[hidden]'));
        }

        kind.addEventListener('change', sync);
        gift.addEventListener('change', sync);
        sync();
    });
})();
