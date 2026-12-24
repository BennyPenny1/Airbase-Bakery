// Promo codes: recipient picker and email templates.
(function () {
    const restrictToggle = document.getElementById('promo-restrict-toggle');
    const scopeHint = document.getElementById('promo-scope-hint');
    const picker = document.getElementById('promo-recipient-picker');
    const searchInput = document.getElementById('promo-user-search');
    const resultsBox = document.getElementById('promo-user-results');
    const chipsBox = document.getElementById('promo-selected-chips');
    const hiddenBox = document.getElementById('promo-hidden-inputs');
    const emailToggle = document.getElementById('promo-email-toggle');
    const emailFields = document.getElementById('promo-email-fields');
    const emailHint = document.getElementById('promo-email-hint');
    const subjInput = document.getElementById('promo-email-subject');
    const bodyInput = document.getElementById('promo-email-body');

    const data = JSON.parse(document.getElementById('promo-data').textContent);
    const tplEveryone = data.everyone;
    const tplIndividual = data.individual;

    let userEditedEmail = data.keepEmail;
    subjInput?.addEventListener('input', () => userEditedEmail = true);
    bodyInput?.addEventListener('input', () => userEditedEmail = true);

    const selected = new Map();

    function renderSelected() {
        chipsBox.replaceChildren();
        hiddenBox.replaceChildren();
        selected.forEach((user, id) => {
            const chip = document.createElement('span');
            chip.className = 'm-badge m-badge--dark d-inline-flex align-items-center gap-1';
            chip.textContent = user.name ? `${user.name} (${user.email})` : user.email;
            const rm = document.createElement('button');
            rm.type = 'button';
            rm.className = 'btn-close btn-close-white ms-1';
            rm.style.fontSize = '0.55rem';
            rm.setAttribute('aria-label', 'Remove ' + user.email);
            rm.addEventListener('click', () => { selected.delete(id); renderSelected(); });
            chip.appendChild(rm);
            chipsBox.appendChild(chip);

            const hidden = document.createElement('input');
            hidden.type = 'hidden';
            hidden.name = 'Input.RecipientUserIds';
            hidden.value = id;
            hiddenBox.appendChild(hidden);
        });
    }

    function syncToggles() {
        const restricted = !!restrictToggle?.checked;
        if (picker) picker.hidden = !restricted;
        if (scopeHint) scopeHint.textContent = restricted
            ? 'Only selected customers can redeem this code.'
            : 'Default: anyone can use this promo code.';
        if (emailHint) emailHint.textContent = restricted
            ? 'Sends a personal email only to the selected customers.'
            : 'Emails active subscribers & registered customers.';
        if (!userEditedEmail && subjInput && bodyInput) {
            const tpl = restricted ? tplIndividual : tplEveryone;
            subjInput.value = tpl.subject;
            bodyInput.value = tpl.body;
        }
        if (emailFields) emailFields.hidden = !emailToggle?.checked;
    }

    restrictToggle?.addEventListener('change', syncToggles);
    emailToggle?.addEventListener('change', syncToggles);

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
                        resultsBox.hidden = true;
                        return;
                    }
                    users.forEach(u => {
                        const btn = document.createElement('button');
                        btn.type = 'button';
                        btn.className = 'list-group-item list-group-item-action py-2 px-3 small text-start';
                        btn.textContent = u.name ? `${u.name} — ${u.email}` : u.email;
                        btn.addEventListener('click', () => {
                            selected.set(u.id, u);
                            renderSelected();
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
    syncToggles();
})();
