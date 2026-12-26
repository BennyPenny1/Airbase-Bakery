// Shows the boxes that belong to the chosen kind of offer.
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

        const steps = form.querySelector('[data-steps]');
        const add = form.querySelector('[data-add-step]');
        let made = 0;
        const syncSteps = () => add.hidden = steps.children.length >= Number(steps.dataset.steps);
        add.addEventListener('click', () => {
            const row = form.querySelector('template[data-step]').content.cloneNode(true).querySelector('[data-step-row]');
            const number = `new${made++}`;
            row.querySelectorAll('input').forEach(input => {
                input.name = input.name.replace('NEW', number);
                if (input.type === 'hidden') input.value = number;
            });
            steps.append(row);
            syncSteps();
            row.querySelector('input:not([type=hidden])').focus();
        });
        steps.addEventListener('click', e => {
            const remove = e.target.closest('[data-remove-step]');
            if (!remove) return;
            remove.closest('[data-step-row]').remove();
            syncSteps();
            add.focus();
        });
        syncSteps();
        const bakes = [...form.querySelectorAll('input[name$=".BakeIds"]')];
        const syncBakes = () => {
            const picked = bakes.filter(b => b.checked);
            const now = form.querySelector('[data-bakes-now]');
            if (now) now.textContent = !picked.length ? 'Every bake' : picked.length === 1 ? picked[0].labels[0].textContent : `${picked.length} bakes`;
        };
        bakes.forEach(b => b.addEventListener('change', syncBakes));
        syncBakes();
        kind.addEventListener('change', sync);
        gift.addEventListener('change', sync);
        sync();
    });
})();
