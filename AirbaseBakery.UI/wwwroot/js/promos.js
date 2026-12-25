// Promos: recipient picker and email templates.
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

    const saveButtons = document.querySelectorAll('[data-promo-save]');
    const typeSelect = document.getElementById('Input_DiscountType');
    const automatic = document.getElementById('promo-automatic');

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
            chip.className = 'm-badge m-badge--dark text-wrap text-break';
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
            ? 'Only the customers you choose can use it.'
            : 'Off: anyone can use it.';
        if (emailHint) emailHint.textContent = restricted
            ? 'Goes only to the customers you choose.'
            : 'Goes to everyone who signed up for emails or has an account.';
        if (!userEditedEmail && subjInput && bodyInput) {
            const plain = ['percent', 'amount'].includes(typeSelect.value);
            const tpl = automatic.checked ? data.automatic : !plain ? data.offer : restricted ? tplIndividual : tplEveryone;
            subjInput.value = tpl.subject;
            bodyInput.value = tpl.body;
        }
        document.querySelector('[data-by-code]').hidden = automatic.checked;
        const emailing = !!emailToggle?.checked;
        if (emailFields) emailFields.hidden = !emailing;
        saveButtons.forEach(button => {
            button.textContent = emailing ? 'Create and email it' : data.saveText;
            if (emailing) button.dataset.confirm = `Create this promo and email it to ${restricted ? 'the customers you chose' : 'everyone'}?`;
            else delete button.dataset.confirm;
        });
    }

    restrictToggle?.addEventListener('change', syncToggles);
    emailToggle?.addEventListener('change', syncToggles);
    typeSelect.addEventListener('change', syncToggles);
    document.querySelectorAll('[name="Input.IsAutomatic"]').forEach(choice => choice.addEventListener('change', syncToggles));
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
