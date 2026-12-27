// Quote builder: running totals and extra rows.
(function () {
    const usd = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });

    document.querySelectorAll('[data-quote-builder]').forEach(form => {
        const rows = Array.from(form.querySelectorAll('[data-quote-row]'));
        const addButtons = form.querySelector('[data-quote-add]');
        const addBtn = form.querySelector('[data-quote-add-row]');
        const feeInput = form.querySelector('[data-quote-service-fee]');
        const grandTotalEl = form.querySelector('[data-quote-grand-total]');

        function syncAddButton() {
            if (addButtons) addButtons.hidden = !rows.some(r => r.hidden);
        }

        // A bake comes from the list. Anything else is described in words, in a row from "Add something else".
        const other = row => row.querySelector('[data-quote-other]');
        function setNotABake(row, on) {
            const select = row.querySelector('[data-quote-product]');
            select.hidden = on;
            other(row).hidden = !on;
            other(row).required = on;
            if (on) select.value = '';
            else other(row).value = '';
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

        form.querySelector('[data-quote-add-other]')?.addEventListener('click', () => {
            const blank = r => !r.hidden && !other(r).required && Array.from(r.querySelectorAll('select, input')).every(field => !field.value);
            const row = rows.find(blank) || rows.find(r => r.hidden);
            if (!row) return;
            row.hidden = false;
            setNotABake(row, true);
            row.querySelector('[data-quote-qty]').value = '1';
            other(row).focus();
            window.markUnsaved(form);
            syncAddButton();
            recalc();
        });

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
