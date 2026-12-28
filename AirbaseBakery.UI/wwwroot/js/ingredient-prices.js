// Ingredient prices: fills in what the owner paid from a photo of the receipt. Nothing is saved until they press Save.
(function () {
    "use strict";

    function initReceipt() {
        var form = document.querySelector("[data-prices-form]");
        var pick = document.querySelector("[data-receipt-pick]");
        var photo = document.querySelector("[data-receipt-photo]");
        var status = document.querySelector("[data-receipt-status]");
        if (!form || !pick || !photo || !status || pick.dataset.bound) return;
        pick.dataset.bound = "true";

        function key(name) {
            return String(name || "").trim().toLowerCase();
        }

        function fill(row, field, value) {
            // What the receipt didn't say stays as it was.
            if (value === null || value === undefined || value === "") return false;
            var box = row.querySelector('[data-price-field="' + field + '"]');
            var text = field === "price" ? Number(value).toFixed(2) : String(value);
            if (box.options && !Array.from(box.options).some(function (option) { return option.value === text; })) return false;
            box.value = text;
            return true;
        }

        // They can be spread over the pages, so the ones to check are shown together.
        function showOnlyFilled() {
            var filter = document.querySelector("#prices [data-grid-filter]");
            if (!filter.querySelector("[value=receipt]")) filter.add(new Option("From your receipt", "receipt"));
            document.querySelector("#prices [data-grid-search]").value = "";
            document.querySelector("#prices [data-grid-search]").dispatchEvent(new Event("input"));
            filter.value = "receipt";
            filter.dispatchEvent(new Event("change"));
        }

        function show(prices) {
            var rows = form.closest("[data-grid]").gridRows;
            var changed = new Set();
            prices.forEach(function (found) {
                var row = rows.find(function (item) { return key(item.dataset.priceRow) === key(found.name); });
                if (!row || !fill(row, "price", found.price)) return;
                fill(row, "amount", found.amount);
                fill(row, "unit", found.unit);
                changed.add(row);
            });
            rows.forEach(function (row) {
                row.classList.toggle("is-filled", changed.has(row));
                row.dataset.kind = row.dataset.kind.replace(/\|?receipt/, "") + (changed.has(row) ? "|receipt" : "");
            });
            if (!changed.size) {
                status.textContent = "Nothing on that receipt matches your ingredients.";
                return;
            }
            window.markUnsaved(form);
            showOnlyFilled();
            status.textContent = "Filled in " + changed.size + (changed.size === 1 ? " price. Check it, then save." : " prices. Check them, then save.");
        }

        pick.addEventListener("click", function () {
            photo.click();
        });

        photo.addEventListener("change", async function () {
            if (!photo.files.length) return;
            var body = new FormData();
            body.append("photo", photo.files[0]);
            body.append("__RequestVerificationToken", form.querySelector("[name=__RequestVerificationToken]").value);
            photo.value = ""; // so the same photo can be chosen again
            pick.disabled = true;
            status.textContent = "Reading your receipt…";
            try {
                var response = await fetch("/owner/read-receipt", {method: "POST", body: body});
                var answer = await response.json();
                if (response.ok) show(answer.prices);
                else status.textContent = answer.error || "Couldn't read that photo. Try again.";
            } catch (e) {
                status.textContent = "Couldn't read that photo. Try again.";
            } finally {
                pick.disabled = false;
            }
        });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initReceipt);
    } else {
        initReceipt();
    }
    document.addEventListener("htmx:afterSettle", initReceipt);
})();
