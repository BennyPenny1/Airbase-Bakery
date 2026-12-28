// One season's page: hides what is switched off, suggests a code and shows the message as customers get it.
(function () {
    const form = document.getElementById('season-form');
    const discount = document.getElementById('Input_HasDiscount');
    const look = document.getElementById('Input_LookOn');
    const message = document.getElementById('Input_MessageOn');
    const code = document.getElementById('Input_Code');
    const value = document.getElementById('Input_Value');
    const email = document.getElementById('season-email');
    const firstDay = document.getElementById('Input_FirstDay');
    const lastDay = document.getElementById('Input_LastDay');
    const usual = form.querySelector('[data-usual-start]');
    let suggested = '';
    let isTyping = false; // an emptied box stays empty until they leave it
    let wait = null;
    let latest = 0;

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
            if (sends) button.dataset.confirm = 'The season is on, so this emails everyone now. Save and send it?';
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

    async function preview() {
        if (!message.checked) return;
        const mine = ++latest;
        try {
            const answer = await fetch(form.dataset.preview, { method: 'POST', body: new FormData(form) });
            if (!answer.ok || answer.redirected) return;
            const shown = await answer.json();
            if (mine !== latest) return;
            email.srcdoc = shown.html;
            const title = document.getElementById('season-phone-title');
            if (title) {
                title.textContent = shown.phoneTitle;
                document.getElementById('season-phone-body').textContent = shown.phoneBody;
            }
        } catch {
            // It stays as it was until the next change.
        }
    }

    // As tall as the email, so there is one scrollbar and not two.
    email.addEventListener('load', () => {
        const page = email.contentDocument?.documentElement;
        if (page && email.offsetParent) {
            email.style.height = '0';
            email.style.height = `${page.scrollHeight + 4}px`;
        }
    });

    document.querySelectorAll('[data-width]').forEach(button => button.addEventListener('click', () => {
        document.querySelectorAll('[data-width]').forEach(b => b.classList.toggle('active', b === button));
        email.classList.toggle('is-phone', button.dataset.width === 'phone');
        preview();
    }));

    code.addEventListener('input', () => suggested = null);
    ['input', 'change'].forEach(kind => form.addEventListener(kind, () => {
        sync();
        clearTimeout(wait);
        wait = setTimeout(preview, 300);
    }));
    sync();
    preview();
})();
