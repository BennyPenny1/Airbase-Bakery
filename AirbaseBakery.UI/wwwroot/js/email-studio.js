(function () {
    "use strict";

    function initStudio() {
        var form = document.getElementById("email-studio-form");
        if (!form || form.dataset.studioBound) return;
        form.dataset.studioBound = "true";

        var data = JSON.parse(document.getElementById("studio-data").textContent);
        var pickups = data.pickups;
        var suggestedFields = {
            subject: document.getElementById("studio-subject"),
            headline: document.getElementById("studio-headline"),
            body: document.getElementById("studio-body"),
            cta: document.getElementById("studio-cta")
        };

        function audience() {
            return form.querySelector('[name="Compose.Audience"]:checked').value;
        }

        function chosenPickup() {
            return pickups[document.getElementById("studio-pickup-select").value];
        }

        function currentSuggestion() {
            return (chosenPickup() || data).suggested[audience()];
        }

        var suggestion = currentSuggestion();

        // Swap in the new starting text, but keep anything the owner has typed.
        function applySuggestion() {
            var next = currentSuggestion();
            Object.keys(suggestedFields).forEach(function (key) {
                if (suggestedFields[key].value === suggestion[key]) suggestedFields[key].value = next[key];
            });
            suggestion = next;
        }

        function renderAudience() {
            var forPaid = audience() === "PaidCustomers";
            var chosen = chosenPickup();
            var recipients = !forPaid ? data.subscribers : chosen ? chosen.paidCustomers : "customers with paid orders";
            form.querySelectorAll("[data-studio-audience]").forEach(function (el) {
                el.hidden = el.dataset.studioAudience !== audience();
            });
            form.querySelectorAll("[data-studio-recipients]").forEach(function (el) {
                el.textContent = recipients;
            });
            var send = document.getElementById("studio-send");
            var alsoPhones = document.getElementById("studio-phones");
            var toPhones = Boolean(alsoPhones && alsoPhones.checked);
            var phones = (forPaid ? chosen && chosen.phones : data.phones) || "nobody yet";
            if (alsoPhones) {
                form.querySelector("[data-studio-phones]").textContent = phones;
                document.getElementById("studio-phone-preview").hidden = !toPhones;
            }
            send.dataset.confirm = "Send this to " + recipients + "?" + (toPhones && phones !== "nobody yet" ? " " + phones + " will also see it on their phone." : "");
            send.disabled = forPaid ? !(chosen && chosen.hasPaidCustomers) : !data.hasSubscribers && !(toPhones && data.hasPhones);
            document.getElementById("studio-date-options").hidden = !chosen;
        }

        var samplePick = document.getElementById("sample-select");
        function showSampleWhen() {
            document.getElementById("sample-when").textContent = samplePick.selectedOptions[0].dataset.when;
        }
        samplePick.addEventListener("change", showSampleWhen);
        showSampleWhen(); // The browser may have restored another choice.

        form.addEventListener("change", function (e) {
            if (e.target.id === "studio-pickup-select" || e.target.name === "Compose.Audience") {
                applySuggestion();
            }
            renderAudience();
        });
        renderAudience();
        window.emailPreview(form, function () { return true; });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initStudio);
    } else {
        initStudio();
    }
    document.addEventListener("htmx:afterSettle", initStudio);
})();
