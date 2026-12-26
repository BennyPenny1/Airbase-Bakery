// Quote builder: running totals and extra rows.
(function () {
    const usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });

    document.querySelectorAll('[data-quote-builder]').forEach(form => {
        const rows = Array.from(form.querySelectorAll('[data-quote-row]'));
        const addBtn = form.querySelector('[data-quote-add-row]');
        const feeInput = form.querySelector('[data-quote-service-fee]');
        const grandTotalEl = form.querySelector('[data-quote-grand-total]');

        function syncAddButton() {
            if (!addBtn) return;
            const anyHidden = rows.some(r => r.hidden);
            addBtn.hidden = !anyHidden;
        }

        // A bake comes from the list. Anything else is described in words, only after "Not a bake" is pressed.
        const other = row => row.querySelector('[data-quote-other]');
        function setNotABake(row, on) {
            const select = row.querySelector('[data-quote-product]');
            select.hidden = on;
            other(row).hidden = !on;
            other(row).required = on;
            if (on) select.value = '';
            else other(row).value = '';
            row.querySelector('[data-quote-not-a-bake]').textContent = on ? 'Choose a bake instead' : 'Not a bake';
        }

        function recalc() {
            let grandCents = 0;
            rows.forEach(row => {
                const prodSelect = row.querySelector('[data-quote-product]');
                const qtyInput = row.querySelector('[data-quote-qty]');
                const priceInput = row.querySelector('[data-quote-price]');
                const lineEl = row.querySelector('[data-quote-line-total]');
                if (!prodSelect || !qtyInput || !priceInput || !lineEl) return;

                const hasProduct = Boolean(prodSelect.value || other(row).value.trim());
                const qty = parseInt(qtyInput.value, 10);
                const price = parseFloat(priceInput.value);

                if (hasProduct && Number.isFinite(qty) && qty > 0 && Number.isFinite(price) && price > 0) {
                    const cents = Math.round(price * 100) * qty;
                    grandCents += cents;
                    lineEl.textContent = usd.format(cents / 100);
                } else {
                    lineEl.textContent = '—';
                }
            });

            if (feeInput) {
                const fee = parseFloat(feeInput.value);
                if (Number.isFinite(fee) && fee > 0) {
                    grandCents += Math.round(fee * 100);
                }
            }

            if (grandTotalEl) {
                grandTotalEl.textContent = usd.format(grandCents / 100);
            }
        }

        if (feeInput) feeInput.addEventListener('input', recalc);

        rows.forEach(row => {
            const prodSelect = row.querySelector('[data-quote-product]');
            const qtyInput = row.querySelector('[data-quote-qty]');
            const priceInput = row.querySelector('[data-quote-price]');

            if (prodSelect) {
                prodSelect.addEventListener('change', () => {
                    const selected = prodSelect.options[prodSelect.selectedIndex];
                    const defaultPrice = selected && selected.dataset ? selected.dataset.unitPrice : '';
                    if (defaultPrice && priceInput) {
                        priceInput.value = defaultPrice;
                    }
                    if (prodSelect.value && qtyInput && !qtyInput.value) {
                        qtyInput.value = '1';
                    }
                    recalc();
                });
            }
            if (qtyInput) qtyInput.addEventListener('input', recalc);
            other(row).addEventListener('input', recalc);
            row.querySelector('[data-quote-not-a-bake]').addEventListener('click', () => {
                const on = other(row).hidden;
                setNotABake(row, on);
                priceInput.value = '';
                if (on && !qtyInput.value) qtyInput.value = '1';
                (on ? other(row) : prodSelect).focus();
                window.markUnsaved(form);
                recalc();
            });
            if (priceInput) priceInput.addEventListener('input', recalc);
        });

        if (addBtn) {
            addBtn.addEventListener('click', () => {
                const nextHidden = rows.find(r => r.hidden);
                if (nextHidden) {
                    nextHidden.hidden = false;
                    const sel = nextHidden.querySelector('[data-quote-product]');
                    if (sel) sel.focus();
                }
                syncAddButton();
            });
        }

        form.addEventListener('click', (event) => {
            const row = event.target.closest('[data-quote-remove]') && event.target.closest('[data-quote-row]');
            if (!row) return;
            row.querySelectorAll('select, input').forEach(field => { field.value = ''; });
            setNotABake(row, false);
            row.hidden = rows.some(r => r !== row && !r.hidden);
            window.markUnsaved(form);
            syncAddButton();
            recalc();
            addBtn?.focus();
        });

        // Adding a new bake reloads the page. What was typed in the price form comes back, with the new bake added.
        const key = 'quote-' + form.elements['QuoteInput.RequestId'].value;
        const typed = JSON.parse(sessionStorage.getItem(key) || 'null');
        sessionStorage.removeItem(key);
        if (typed) {
            const products = () => rows.map(row => row.querySelector('[data-quote-product]'));
            typed.forEach(([name, value]) => {
                const field = form.elements[name];
                if (field) field.value = value;
            });
            rows.forEach(row => setNotABake(row, Boolean(other(row).value)));
            const added = form.dataset.added;
            const empty = added && products().every(p => p.value !== added) && products().find(p => !p.value && !p.hidden);
            if (empty) {
                empty.value = added;
                empty.dispatchEvent(new Event('change', {bubbles: true}));
            }
            rows.forEach(row => { row.hidden = row.hidden && !row.querySelector('[data-quote-product]').value && !other(row).value; });
            window.markUnsaved(form);
        }
        document.querySelector('form[data-carries-quote]')?.addEventListener('submit', () => {
            sessionStorage.setItem(key, JSON.stringify([...new FormData(form)].filter(([name]) => name.startsWith('QuoteInput.'))));
        });

        rows.forEach(row => setNotABake(row, !other(row).hidden));
        syncAddButton();
        recalc();
    });
})();
