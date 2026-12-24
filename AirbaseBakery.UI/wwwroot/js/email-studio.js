(function () {
    "use strict";

    function initStudio() {
        var form = document.getElementById("email-studio-form");
        if (!form || form.dataset.studioBound) return;
        form.dataset.studioBound = "true";

        var usd = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });
        var pickups = {};
        var dataEl = document.getElementById("studio-pickups-data");
        if (dataEl) {
            try { pickups = JSON.parse(dataEl.textContent || "{}"); } catch (e) {}
        }

        function render() {
            var subject = document.getElementById("studio-subject");
            var headline = document.getElementById("studio-headline");
            var body = document.getElementById("studio-body");
            var cta = document.getElementById("studio-cta");
            var select = document.getElementById("studio-pickup-select");
            var incMenu = document.getElementById("studio-inc-menu");
            var incInfo = document.getElementById("studio-inc-info");

            document.getElementById("studio-prev-subject").textContent = (subject && subject.value) || "(No subject)";
            document.getElementById("studio-prev-headline").textContent = (headline && headline.value) || (subject && subject.value) || "";
            document.getElementById("studio-prev-body").textContent = (body && body.value) || "";
            document.getElementById("studio-prev-cta").textContent = (cta && cta.value) || "Reserve your rolls";

            var chosen = select && select.value ? pickups[select.value] : null;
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
                var showMenu = chosen && incMenu && incMenu.checked && chosen.items && chosen.items.length > 0;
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
                        meta.textContent = item.remaining + " available" + (item.maxPerOrder ? " · max " + item.maxPerOrder + "/order" : "");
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

        form.addEventListener("input", render);
        form.addEventListener("change", function (e) {
            if (e.target.id === "studio-pickup-select" && e.target.value && pickups[e.target.value]) {
                var p = pickups[e.target.value];
                var subject = document.getElementById("studio-subject");
                var headline = document.getElementById("studio-headline");
                if (subject) subject.value = "Fresh cinnamon rolls open for pickup — " + p.dateShort + "!";
                if (headline) headline.value = p.title || (p.dateShort + " Bake Is Open");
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
