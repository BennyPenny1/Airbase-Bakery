// Promos: when it works, who it is for and its email.
(function () {
    const searchInput = document.getElementById('promo-user-search');
    const resultsBox = document.getElementById('promo-user-results');
    const chipsBox = document.getElementById('promo-selected-chips');
    const hiddenBox = document.getElementById('promo-hidden-inputs');
    const emailToggle = document.getElementById('promo-email-toggle');
    const emailFields = document.getElementById('promo-email-fields');
    const emailHint = document.getElementById('promo-email-hint');
    const subjInput = document.getElementById('promo-email-subject');
    const bodyInput = document.getElementById('promo-email-body');

    const saveButtons = document.querySelectorAll('[data-promo-save]');
    const typeSelect = document.getElementById('Input_DiscountType');
    const mainBox = document.getElementById('promo-main');
    const mainSwitch = document.getElementById('Input_IsAnnounced');
    const when = document.getElementById('Input_When');
    const dates = document.getElementById('promo-dates');
    const first = document.getElementById('Input_StartsOn');
    const last = document.getElementById('Input_ExpiresOn');
    const once = document.getElementById('Input_OncePerCustomer');
    const code = document.getElementById('Input_Code');

    const data = JSON.parse(document.getElementById('promo-data').textContent);

    let userEditedEmail = data.keepEmail;
    subjInput?.addEventListener('input', () => userEditedEmail = true);
    bodyInput?.addEventListener('input', () => userEditedEmail = true);

    const selected = new Map();

    function renderSelected() {
        chipsBox.replaceChildren();
        hiddenBox.replaceChildren();
        selected.forEach((user, id) => {
            const chip = document.createElement('span');
            chip.className = 'm-badge m-badge--dark text-wrap text-break';
            chip.textContent = user.name ? `${user.name} (${user.email})` : user.email;
            const rm = document.createElement('button');
            rm.type = 'button';
            rm.className = 'btn-close btn-close-white ms-1';
            rm.style.fontSize = '0.55rem';
            rm.setAttribute('aria-label', 'Remove ' + user.email);
            rm.addEventListener('click', () => { selected.delete(id); renderSelected(); sync(); });
            chip.appendChild(rm);
            chipsBox.appendChild(chip);

            const hidden = document.createElement('input');
            hidden.type = 'hidden';
            hidden.name = 'Input.RecipientUserIds';
            hidden.value = id;
            hiddenBox.appendChild(hidden);
        });
    }

    const day = iso => new Date(iso + 'T12:00').toLocaleDateString('en-US', { month: 'short', day: 'numeric' });
    let wantsMain = mainSwitch.checked;
    let choseEmail = data.editing || data.keepEmail;
    let suggested = '';

    function sync() {
        const season = when.selectedOptions[0]?.dataset;
        const isSeason = !!season?.name;
        const ownDates = when.value === 'dates';
        dates.hidden = !ownDates;
        first.disabled = last.disabled = !ownDates;
        const start = isSeason ? season.start : ownDates ? first.value : '';
        document.getElementById('promo-when-now').textContent = isSeason ? `${season.name}, ${season.days}`
            : !ownDates || !(first.value || last.value) ? 'Any time'
            : !last.value ? `From ${day(first.value)}`
            : first.value ? `${day(first.value)} \u2013 ${day(last.value)}` : `Until ${day(last.value)}`;

        const people = selected.size;
        document.getElementById('promo-who-now').textContent =
            (people ? `${people} customer${people === 1 ? '' : 's'}` : 'Everyone') + (once.checked ? ', once each' : '');

        // A season's promo is always the main one, and one for a few customers never is.
        mainBox.hidden = people > 0 && !isSeason;
        mainSwitch.checked = isSeason || wantsMain;
        mainSwitch.disabled = isSeason;

        if (!data.editing && (!code.value || code.value === suggested)) {
            const value = document.getElementById('Input_Value');
            const steps = [...typeSelect.form.querySelectorAll('[data-steps] [name$=".Off"]')].map(s => Number(s.value));
            const off = value.disabled ? '' : Math.max(Number(value.value), ...steps) || '';
            suggested = isSeason ? (season.name + off).toUpperCase().replace(/[^A-Z0-9]/g, '') : '';
            code.value = suggested;
        }

        if (!emailToggle) return;
        if (isSeason && !choseEmail) emailToggle.checked = true;
        const later = start > data.today;
        emailHint.textContent = `Goes ${later ? `out the morning of ${day(start)} ` : ''}` +
            (people ? 'only to the customers you chose.' : 'to everyone who signed up for emails or has an account.');
        if (!userEditedEmail) {
            const plain = typeSelect.value === 'percent' && !typeSelect.form.querySelector('input[name$=".BakeIds"]:checked');
            const tpl = isSeason ? data.season : !plain ? data.offer : people ? data.individual : data.everyone;
            subjInput.value = tpl.subject.replace('{0}', season?.name);
            bodyInput.value = tpl.body.replace('{0}', season?.name);
        }
        emailFields.hidden = !emailToggle.checked;
        const now = emailToggle.checked && !later;
        saveButtons.forEach(button => {
            button.textContent = !now ? data.saveText : data.editing ? 'Save and email it' : 'Create and email it';
            if (now) button.dataset.confirm = `Email this promo to ${people ? 'the customers you chose' : 'everyone'} now?`;
            else delete button.dataset.confirm;
        });
    }

    mainSwitch.addEventListener('change', () => wantsMain = mainSwitch.checked);
    emailToggle?.addEventListener('change', () => choseEmail = true);
    code.addEventListener('input', () => suggested = null);
    typeSelect.form.addEventListener('change', sync);
    // Enter would otherwise create the code while the owner is still choosing people.
    searchInput?.addEventListener('keydown', e => { if (e.key === 'Enter') e.preventDefault(); });

    let debounce = null;
    searchInput?.addEventListener('input', () => {
        clearTimeout(debounce);
        const q = searchInput.value.trim();
        debounce = setTimeout(() => {
            fetch('/Owner/Promos?handler=SearchUsers&q=' + encodeURIComponent(q))
                .then(r => r.json())
                .then(users => {
                    resultsBox.replaceChildren();
                    if (!users.length) {
                        const none = document.createElement('div');
                        none.className = 'list-group-item small text-muted';
                        none.textContent = 'No customer matches that.';
                        resultsBox.appendChild(none);
                        resultsBox.hidden = false;
                        return;
                    }
                    users.forEach(u => {
                        const btn = document.createElement('button');
                        btn.type = 'button';
                        btn.className = 'list-group-item list-group-item-action py-2 px-3 small text-start text-break';
                        btn.textContent = u.name ? `${u.name} — ${u.email}` : u.email;
                        btn.addEventListener('click', () => {
                            selected.set(u.id, u);
                            renderSelected();
                            sync();
                            resultsBox.hidden = true;
                            searchInput.value = '';
                        });
                        resultsBox.appendChild(btn);
                    });
                    resultsBox.hidden = false;
                })
                .catch(() => { resultsBox.hidden = true; });
        }, 180);
    });

    data.recipients.forEach(u => selected.set(u.id, u));
    renderSelected();
    sync();
})();
