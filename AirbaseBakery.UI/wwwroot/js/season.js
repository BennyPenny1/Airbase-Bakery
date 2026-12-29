// One season's page: hides what is switched off, suggests a code and shows the message as customers get it.
(function () {
    const form = document.getElementById('season-form');
    const discount = document.getElementById('Input_HasDiscount');
    const look = document.getElementById('Input_LookOn');
    const message = document.getElementById('Input_MessageOn');
    const code = document.getElementById('Input_Code');
    const value = document.getElementById('Input_Value');
    const firstDay = document.getElementById('Input_FirstDay');
    const lastDay = document.getElementById('Input_LastDay');
    const usual = form.querySelector('[data-usual-start]');
    let suggested = '';
    let isTyping = false; // an emptied box stays empty until they leave it

    function sync() {
        const fields = document.getElementById('season-discount');
        if (fields.hidden === discount.checked) {
            fields.hidden = !discount.checked;
            // Its boxes are only switched on while they show.
            document.getElementById('Input_DiscountType').dispatchEvent(new Event('change'));
        }

        document.getElementById('season-message').hidden = !message.checked;
        if (!isTyping && (!code.value || code.value === suggested)) {
            const steps = [...form.querySelectorAll('[data-steps] [name$=".Off"]')].map(s => Number(s.value));
            suggested = form.dataset.code + (value.disabled ? '' : Math.floor(Math.max(Number(value.value), ...steps)) || '');
            code.value = suggested;
        }

        // The banner at the top says what customers will read.
        const offer = document.getElementById('season-offer');
        const percent = document.getElementById('Input_DiscountType').value === 'percent' && value.value;
        offer.hidden = !discount.checked || !code.value;
        offer.textContent = `· ${percent ? `Get ${value.value}% off` : 'Save'} with code ${code.value.toUpperCase()}`;
        document.getElementById('season-look').classList.toggle('is-off', !look.checked);

        usual.hidden = firstDay.value === usual.dataset.usualStart && lastDay.value === usual.dataset.usualEnd;
        // Changing next year's dates moves this year's too, so it can be on now either way.
        const today = form.dataset.today;
        const isOn = [today, `${Number(today.slice(0, 4)) + 1}${today.slice(4)}`].some(day => firstDay.value <= day && lastDay.value >= day);
        form.querySelectorAll('[data-sends-now="true"]').forEach(button => {
            const sends = message.checked && isOn;
            button.textContent = sends ? 'Save and send it now' : 'Save';
            if (sends) button.dataset.confirm = `Save and send the message now? It goes out ${form.querySelector('[data-also-phones]')?.checked ? 'by email and on phones' : 'by email'} to everyone who signed up for news and offers, and only once.`;
            else delete button.dataset.confirm;
        });
    }

    usual.addEventListener('click', () => {
        firstDay.value = usual.dataset.usualStart;
        lastDay.value = usual.dataset.usualEnd;
        lastDay.dispatchEvent(new Event('change', { bubbles: true }));
    });

    code.addEventListener('input', () => { isTyping = true; });
    code.addEventListener('blur', () => {
        isTyping = false;
        sync();
    });

    code.addEventListener('input', () => suggested = null);
    ['input', 'change'].forEach(kind => form.addEventListener(kind, sync));
    sync();
    window.emailPreview(form, () => message.checked);
})();
