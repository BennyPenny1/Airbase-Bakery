(function () {
    "use strict";

    function initStudio() {
        var form = document.getElementById("email-studio-form");
        if (!form || form.dataset.studioBound) return;
        form.dataset.studioBound = "true";

        var usd = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });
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

        function render() {
            var subject = document.getElementById("studio-subject");
            var headline = document.getElementById("studio-headline");
            var body = document.getElementById("studio-body");
            var cta = document.getElementById("studio-cta");
            var incMenu = document.getElementById("studio-inc-menu");
            var incInfo = document.getElementById("studio-inc-info");

            document.getElementById("studio-prev-subject").textContent = (subject && subject.value) || "(No subject)";
            document.getElementById("studio-prev-headline").textContent = (headline && headline.value) || (subject && subject.value) || "";
            document.getElementById("studio-prev-body").textContent = (body && body.value) || "";
            if (document.getElementById("studio-phone-title")) {
                document.getElementById("studio-phone-title").textContent = (subject && subject.value) || "(No subject)";
                document.getElementById("studio-phone-body").textContent = (body && body.value) || "";
            }
            document.getElementById("studio-prev-cta").textContent = (cta && cta.value) || suggestion.cta;

            var chosen = chosenPickup();
            renderAudience();
            var pickupBox = document.getElementById("studio-prev-pickup");
            var menuWrap = document.getElementById("studio-prev-menu-wrap");
            var menuList = document.getElementById("studio-prev-menu");

            if (pickupBox) {
                pickupBox.hidden = !(chosen && incInfo && incInfo.checked);
                if (chosen) {
                    document.getElementById("studio-prev-date").textContent = chosen.dateLong;
                    document.getElementById("studio-prev-window").textContent = chosen.window;
                }
            }

            if (menuWrap && menuList) {
                menuList.replaceChildren();
                var showMenu = chosen && audience() === "Subscribers" && incMenu && incMenu.checked && chosen.items && chosen.items.length > 0;
                menuWrap.hidden = !showMenu;
                if (showMenu) {
                    chosen.items.forEach(function (item) {
                        var row = document.createElement("div");
                        row.className = "d-flex justify-content-between align-items-center py-1 border-bottom";
                        var left = document.createElement("div");
                        var name = document.createElement("strong");
                        name.textContent = item.name;
                        var meta = document.createElement("div");
                        meta.className = "text-muted";
                        meta.style.fontSize = "12px";
                        meta.textContent = (item.soldOut ? "Sold out" : item.remaining === null ? "Available" : item.remaining + " rolls available") +
                            (item.maxPerOrder && !item.soldOut ? " · max " + item.maxPerOrder + "/order" : "");
                        left.appendChild(name);
                        left.appendChild(meta);

                        var right = document.createElement("div");
                        right.className = "text-nowrap";
                        if (item.isOnSale) {
                            var badge = document.createElement("span");
                            badge.className = "status-pill status-SoldOut me-1";
                            badge.textContent = "Sale";
                            right.appendChild(badge);
                            var del = document.createElement("del");
                            del.className = "text-muted me-1";
                            del.textContent = usd.format(item.regularCents / 100);
                            right.appendChild(del);
                        }
                        var pr = document.createElement("strong");
                        pr.textContent = usd.format(item.effectiveCents / 100) + "/roll";
                        right.appendChild(pr);

                        row.appendChild(left);
                        row.appendChild(right);
                        menuList.appendChild(row);
                    });
                }
            }
        }

        var samplePick = document.getElementById("sample-select");
        function showSampleWhen() {
            document.getElementById("sample-when").textContent = samplePick.selectedOptions[0].dataset.when;
        }
        samplePick.addEventListener("change", showSampleWhen);
        showSampleWhen(); // The browser may have restored another choice.

        form.addEventListener("input", render);
        form.addEventListener("change", function (e) {
            if (e.target.id === "studio-pickup-select" || e.target.name === "Compose.Audience") {
                applySuggestion();
            }
            render();
        });

        form.addEventListener("click", function (e) {
            var heroBtn = e.target.closest("[data-studio-hero]");
            if (heroBtn) {
                document.getElementById("studio-hero-selected").value = heroBtn.dataset.studioHero || "";
                form.querySelectorAll("[data-studio-hero]").forEach(function (b) {
                    b.classList.toggle("is-active", b === heroBtn);
                });
                // An uploaded photo would otherwise still be the one that's sent.
                var chosenFile = document.getElementById("studio-hero-upload");
                chosenFile.value = "";
                chosenFile.dispatchEvent(new CustomEvent("photo-cleared", {bubbles: true}));
                var img = document.getElementById("studio-prev-hero");
                if (heroBtn.dataset.studioHeroUrl) {
                    img.src = heroBtn.dataset.studioHeroUrl;
                    img.hidden = false;
                } else {
                    img.hidden = true;
                    img.removeAttribute("src");
                }
                return;
            }

            var widthBtn = e.target.closest("[data-preview-width]");
            if (widthBtn) {
                var shell = document.getElementById("studio-preview-shell");
                shell.classList.toggle("is-mobile", widthBtn.dataset.previewWidth === "mobile");
                form.querySelectorAll("[data-preview-width]").forEach(function (b) {
                    b.classList.toggle("active", b === widthBtn);
                });
            }
        });

        var upload = document.getElementById("studio-hero-upload");
        if (upload) {
            upload.addEventListener("change", function () {
                var img = document.getElementById("studio-prev-hero");
                if (upload.files && upload.files[0]) {
                    img.src = URL.createObjectURL(upload.files[0]);
                    img.hidden = false;
                    document.getElementById("studio-hero-selected").value = "";
                    form.querySelectorAll("[data-studio-hero]").forEach(function (b) {
                        b.classList.remove("is-active");
                    });
                }
            });
        }

        render();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initStudio);
    } else {
        initStudio();
    }
    document.addEventListener("htmx:afterSettle", initStudio);
})();
