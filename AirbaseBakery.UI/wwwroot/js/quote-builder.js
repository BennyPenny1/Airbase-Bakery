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

        function recalc() {
            let grandCents = 0;
            rows.forEach(row => {
                const prodSelect = row.querySelector('[data-quote-product]');
                const qtyInput = row.querySelector('[data-quote-qty]');
                const priceInput = row.querySelector('[data-quote-price]');
                const lineEl = row.querySelector('[data-quote-line-total]');
                if (!prodSelect || !qtyInput || !priceInput || !lineEl) return;

                const hasProduct = Boolean(prodSelect.value);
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

        syncAddButton();
        recalc();
    });
})();
