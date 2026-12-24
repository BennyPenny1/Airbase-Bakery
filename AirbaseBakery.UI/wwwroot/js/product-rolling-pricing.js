(function () {
    "use strict";

    var enabled = document.getElementById("Input_RollingPricingEnabled");
    var details = document.getElementById("rolling-details");
    var priceInput = document.getElementById("Input_Price");
    var minInput = document.getElementById("Input_MinimumQuantity");
    var startQtyInput = document.getElementById("Input_RollingPriceStartQuantity");
    var extraPriceInput = document.getElementById("Input_RollingAdditionalPrice");
    var preview = document.getElementById("rolling-preview");
    var summary = document.getElementById("rolling-preview-summary");
    var tiersList = document.getElementById("rolling-preview-tiers");

    if (!enabled || !details) return;

    var usd = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });

    function money(cents) {
        return usd.format(cents / 100);
    }

    function toCents(input) {
        if (!input || input.value === "") return NaN;
        var val = Number(input.value);
        return Number.isFinite(val) ? Math.round(val * 100) : NaN;
    }

    function renderPreview() {
        details.hidden = !enabled.checked;
        if (!preview || !summary || !tiersList) return;

        if (!enabled.checked) {
            preview.hidden = true;
            return;
        }

        var baseCents = toCents(priceInput);
        var startQty = parseInt(startQtyInput ? startQtyInput.value : "", 10);
        var extraCents = toCents(extraPriceInput);
        var minQty = parseInt(minInput ? minInput.value : "", 10);
        if (!Number.isFinite(minQty) || minQty < 1) minQty = 1;

        if (!Number.isFinite(baseCents) || baseCents <= 0 || !Number.isFinite(startQty) || startQty < 1 || startQty > 99 || !Number.isFinite(extraCents) || extraCents <= 0) {
            preview.hidden = true;
            return;
        }

        preview.hidden = false;
        tiersList.replaceChildren();

        if (extraCents >= baseCents) {
            summary.textContent = "Set the additional roll price lower than the regular price (" + money(baseCents) + ") to offer a volume discount.";
            return;
        }

        var basePackTotal = baseCents * startQty;
        var rollWord = startQty === 1 ? "roll" : "rolls";
        summary.textContent = "First " + startQty + " " + rollWord + ": " + money(basePackTotal) +
            " (" + money(baseCents) + "/roll), then " + money(extraCents) + " for each additional roll.";

        var sampleSet = [];
        function addSample(q) {
            if (q >= 1 && q <= 100 && sampleSet.indexOf(q) === -1) sampleSet.push(q);
        }

        addSample(startQty);
        addSample(startQty + 1);
        addSample(startQty + 2);
        addSample(Math.max(12, startQty + 4));
        sampleSet.sort(function (a, b) { return a - b; });

        sampleSet.forEach(function (qty) {
            var extra = Math.max(0, qty - startQty);
            var total = baseCents * Math.min(qty, startQty) + extraCents * extra;
            var avg = total / qty;
            var li = document.createElement("li");

            var label = document.createElement("span");
            label.textContent = qty + (qty === 1 ? " roll" : " rolls");

            var value = document.createElement("span");
            var strong = document.createElement("strong");
            strong.textContent = money(total);
            var avgSpan = document.createElement("span");
            avgSpan.className = "tier-avg";
            avgSpan.textContent = " (" + usd.format(avg / 100) + "/roll)";

            value.appendChild(strong);
            value.appendChild(avgSpan);
            li.appendChild(label);
            li.appendChild(value);
            tiersList.appendChild(li);
        });
    }

    enabled.addEventListener("change", renderPreview);
    [priceInput, minInput, startQtyInput, extraPriceInput].forEach(function (el) {
        if (!el) return;
        el.addEventListener("input", renderPreview);
        el.addEventListener("change", renderPreview);
    });

    renderPreview();
})();
