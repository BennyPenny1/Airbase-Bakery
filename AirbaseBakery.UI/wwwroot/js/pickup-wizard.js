(function () {
    "use strict";

    function formatIsoDate(date) {
        var y = date.getFullYear();
        var m = String(date.getMonth() + 1).padStart(2, "0");
        var d = String(date.getDate()).padStart(2, "0");
        return y + "-" + m + "-" + d;
    }

    function parseIsoDate(iso) {
        if (!iso || !/^\d{4}-\d{2}-\d{2}$/.test(iso)) return null;
        var p = iso.split("-").map(Number);
        return new Date(p[0], p[1] - 1, p[2]);
    }

    function shiftIsoDate(iso, deltaDays, minIso) {
        var dt = parseIsoDate(iso);
        if (!dt) return "";
        dt.setDate(dt.getDate() + deltaDays);
        var shifted = formatIsoDate(dt);
        if (minIso && shifted < minIso) return minIso;
        return shifted;
    }

    function initWizard() {
        var form = document.getElementById("pickup-wizard-form");
        if (!form || form.dataset.wizardBound) return;
        form.dataset.wizardBound = "true";

        var usd = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });
        var dateInput = document.getElementById("wiz-date");
        var selectedLabel = document.getElementById("wiz-selected-date-label");
        var cutoffInput = document.getElementById("wiz-cutoff");
        var allowRefundsCheck = document.getElementById("wiz-allow-refunds");
        var refundInput = document.getElementById("wiz-refund-deadline");
        var refundBox = document.getElementById("wiz-refund-box");
        var refundHelpOn = document.getElementById("wiz-refund-help-on");
        var refundHelpOff = document.getElementById("wiz-refund-help-off");
        var maxRollsInput = document.getElementById("wiz-max-rolls");
        var titleInput = document.getElementById("wiz-title");
        var calendarEl = document.getElementById("wizard-calendar");
        var fcInstance = null;

        // Track manual user edits on auto-filled fields
        ["wiz-email-subject", "wiz-email-headline", "wiz-cutoff", "wiz-refund-deadline", "wiz-title"].forEach(function (id) {
            var el = document.getElementById(id);
            if (el) el.addEventListener("input", function () { el.dataset.userEdited = "true"; });
        });

        function computeDefaultRefund(cutoffIso, pickupIso) {
            var todayIso = calendarEl ? calendarEl.dataset.today : "";
            var baseIso = cutoffIso || pickupIso;
            if (!baseIso) return "";
            var def = shiftIsoDate(baseIso, -3, todayIso);
            if (cutoffIso && def > cutoffIso) def = cutoffIso;
            return def;
        }

        function syncRefundState() {
            var enabled = !!(allowRefundsCheck && allowRefundsCheck.checked);
            if (refundInput) {
                refundInput.disabled = !enabled;
                if (enabled && !refundInput.value) {
                    refundInput.value = computeDefaultRefund(cutoffInput ? cutoffInput.value : "", dateInput ? dateInput.value : "");
                }
            }
            var hasActiveWindow = enabled && refundInput && !!refundInput.value;
            if (refundBox) refundBox.classList.toggle("is-refunds-off", !hasActiveWindow);
            if (refundHelpOn) refundHelpOn.hidden = !hasActiveWindow;
            if (refundHelpOff) refundHelpOff.hidden = hasActiveWindow;
        }

        if (cutoffInput) {
            cutoffInput.addEventListener("input", function () {
                if (refundInput && !refundInput.dataset.userEdited && allowRefundsCheck && allowRefundsCheck.checked) {
                    refundInput.value = computeDefaultRefund(cutoffInput.value, dateInput ? dateInput.value : "");
                    syncRefundState();
                }
            });
        }

        function paintSelectedCalendarCell() {
            if (!calendarEl) return;
            var selectedIso = dateInput ? dateInput.value : "";
            var takenSet = {};
            try {
                (JSON.parse(calendarEl.dataset.taken || "[]") || []).forEach(function (d) { takenSet[d] = true; });
            } catch (_) { }

            calendarEl.querySelectorAll(".fc-daygrid-day").forEach(function (cell) {
                var iso = cell.getAttribute("data-date");
                cell.classList.toggle("wiz-cell-selected", !!iso && iso === selectedIso);
                cell.classList.toggle("wiz-cell-taken", !!iso && !!takenSet[iso]);
            });
        }

        function selectDate(iso) {
            if (!iso || !dateInput) return;
            dateInput.value = iso;
            var dt = parseIsoDate(iso);
            var todayIso = calendarEl ? calendarEl.dataset.today : "";
            if (dt && selectedLabel) {
                selectedLabel.textContent = dt.toLocaleDateString("en-US", {
                    weekday: "long", month: "long", day: "numeric", year: "numeric"
                });
            }

            if (dt) {
                var shortLabel = dt.toLocaleDateString("en-US", { weekday: "long", month: "long", day: "numeric" });
                var dow = dt.toLocaleDateString("en-US", { weekday: "long" });
                var subjectInput = document.getElementById("wiz-email-subject");
                var headlineInput = document.getElementById("wiz-email-headline");
                if (subjectInput && !subjectInput.dataset.userEdited) {
                    subjectInput.value = "Fresh cinnamon rolls open for pickup \u2014 " + shortLabel + "!";
                }
                if (headlineInput && !headlineInput.dataset.userEdited) {
                    headlineInput.value = shortLabel + " Bake Is Open";
                }
                if (titleInput && !titleInput.dataset.userEdited && calendarEl && calendarEl.dataset.editing !== "true") {
                    titleInput.value = dow + " Bake";
                }
            }

            if (cutoffInput && !cutoffInput.dataset.userEdited) {
                cutoffInput.value = shiftIsoDate(iso, -2, todayIso);
            }
            if (refundInput && !refundInput.dataset.userEdited && allowRefundsCheck && allowRefundsCheck.checked) {
                refundInput.value = computeDefaultRefund(cutoffInput ? cutoffInput.value : "", iso);
            }

            paintSelectedCalendarCell();
            syncRefundState();
            updateSummaryAndPreview();
        }

        if (calendarEl && window.FullCalendar) {
            var todayIso = calendarEl.dataset.today || formatIsoDate(new Date());
            var initialIso = (dateInput && dateInput.value) || calendarEl.dataset.selected || todayIso;
            var isEditing = calendarEl.dataset.editing === "true";
            var takenDates = [];
            try { takenDates = JSON.parse(calendarEl.dataset.taken || "[]") || []; } catch (_) { }
            var takenLookup = {};
            takenDates.forEach(function (d) { takenLookup[d] = true; });

            fcInstance = new window.FullCalendar.Calendar(calendarEl, {
                initialView: "dayGridMonth",
                initialDate: initialIso,
                height: "auto",
                fixedWeekCount: false,
                headerToolbar: {
                    left: "title",
                    center: "",
                    right: "today prev,next"
                },
                events: takenDates.map(function (d) {
                    return {
                        start: d,
                        allDay: true,
                        display: "background",
                        title: "Scheduled",
                        classNames: ["wiz-day-taken"]
                    };
                }),
                datesSet: function () {
                    paintSelectedCalendarCell();
                },
                dateClick: function (info) {
                    var clicked = info.dateStr;
                    if (!isEditing && clicked < todayIso) return;
                    if (takenLookup[clicked]) return;
                    selectDate(clicked);
                }
            });
            fcInstance.render();
            paintSelectedCalendarCell();
        }

        function showStep(step) {
            form.querySelectorAll("[data-wizard-pane]").forEach(function (pane) {
                pane.hidden = Number(pane.dataset.wizardPane) !== step;
            });
            form.querySelectorAll("[data-wizard-goto]").forEach(function (btn) {
                if (!btn.classList.contains("wizard-step-tab")) return;
                var n = Number(btn.dataset.wizardGoto);
                btn.classList.toggle("is-active", n === step);
                btn.classList.toggle("is-done", n < step);
            });
            if (step === 1 && fcInstance) {
                window.setTimeout(function () {
                    fcInstance.updateSize();
                    paintSelectedCalendarCell();
                }, 20);
            }
            updateSummaryAndPreview();
            window.scrollTo({ top: 0, behavior: "smooth" });
        }

        form.addEventListener("click", function (e) {
            var gotoBtn = e.target.closest("[data-wizard-goto]");
            if (gotoBtn) {
                showStep(Number(gotoBtn.dataset.wizardGoto));
                return;
            }

            var stockPreset = e.target.closest("[data-stock-preset]");
            if (stockPreset) {
                var card = stockPreset.closest("[data-wiz-product]");
                var stockInput = card && card.querySelector("[data-wiz-stock]");
                if (stockInput) {
                    stockInput.value = stockPreset.dataset.stockPreset;
                    updateSummaryAndPreview();
                }
                return;
            }

            var heroPick = e.target.closest("[data-hero-pick]");
            if (heroPick) {
                var hidden = document.getElementById("wiz-hero-selected");
                if (hidden) hidden.value = heroPick.dataset.heroPick || "";
                form.querySelectorAll("[data-hero-pick]").forEach(function (b) {
                    b.classList.toggle("is-active", b === heroPick);
                });
                var heroImg = document.getElementById("preview-hero-img");
                if (heroImg) {
                    var url = heroPick.dataset.heroUrl;
                    if (url) {
                        heroImg.src = url;
                        heroImg.hidden = false;
                    } else {
                        heroImg.hidden = true;
                        heroImg.removeAttribute("src");
                    }
                }
                return;
            }
        });

        var uploadInput = document.getElementById("wiz-hero-upload");
        if (uploadInput) {
            uploadInput.addEventListener("change", function () {
                var heroImg = document.getElementById("preview-hero-img");
                if (!heroImg) return;
                if (uploadInput.files && uploadInput.files[0]) {
                    heroImg.src = URL.createObjectURL(uploadInput.files[0]);
                    heroImg.hidden = false;
                }
            });
        }

        form.addEventListener("change", function (e) {
            if (e.target.id === "wiz-allow-refunds" || e.target.id === "wiz-refund-deadline") {
                syncRefundState();
                return;
            }
            if (e.target.matches("[data-wiz-select]")) {
                var card = e.target.closest("[data-wiz-product]");
                var checked = e.target.checked;
                card.classList.toggle("is-selected", checked);
                var cfg = card.querySelector("[data-wiz-config]");
                var pill = card.querySelector("[data-wiz-pill]");
                if (cfg) cfg.hidden = !checked;
                if (pill) pill.hidden = !checked;
                updateSummaryAndPreview();
            } else if (e.target.matches("[data-wiz-sale-toggle]")) {
                var saleCard = e.target.closest("[data-wiz-product]");
                var fields = saleCard.querySelector("[data-wiz-sale-fields]");
                if (fields) fields.hidden = !e.target.checked;
                updateSummaryAndPreview();
            } else if (e.target.matches("[data-wiz-vol-mode]")) {
                var volCard = e.target.closest("[data-wiz-product]");
                var volFields = volCard.querySelector("[data-wiz-vol-fields]");
                if (volFields) volFields.hidden = e.target.value !== "custom";
                updateSummaryAndPreview();
            } else if (e.target.id === "wiz-send-email") {
                var builder = document.getElementById("wiz-email-builder");
                if (builder) builder.hidden = !e.target.checked;
                updateSummaryAndPreview();
            } else {
                updateSummaryAndPreview();
            }
        });

        form.addEventListener("input", function (e) {
            if (e.target.id === "wiz-refund-deadline") {
                syncRefundState();
            }
            updateSummaryAndPreview();
        });

        function updateSummaryAndPreview() {
            var selectedCount = 0;
            var totalCappedRolls = 0;
            var anyUncapped = false;
            var dayMaxRolls = maxRollsInput && maxRollsInput.value ? parseInt(maxRollsInput.value, 10) : null;
            var menuItems = [];

            form.querySelectorAll("[data-wiz-product]").forEach(function (card) {
                var selectBox = card.querySelector("[data-wiz-select]");
                var stockInput = card.querySelector("[data-wiz-stock]");
                var capWarning = card.querySelector("[data-wiz-cap-warning]");
                var maxInput = card.querySelector("[data-wiz-max]");
                var saleToggle = card.querySelector("[data-wiz-sale-toggle]");
                var salePriceInput = card.querySelector("[data-wiz-sale-price]");
                var savingsLabel = card.querySelector("[data-wiz-sale-savings]");
                var regularCents = Number(card.dataset.regularCents || 0);

                var effectiveCents = regularCents;
                var isOnSale = false;
                if (saleToggle && saleToggle.checked && salePriceInput) {
                    var parsedSale = Math.round(Number(salePriceInput.value) * 100);
                    if (parsedSale > 0 && parsedSale < regularCents) {
                        effectiveCents = parsedSale;
                        isOnSale = true;
                        var pct = Math.round((regularCents - parsedSale) * 100 / regularCents);
                        if (savingsLabel) savingsLabel.textContent = "Save " + usd.format((regularCents - parsedSale) / 100) + " (" + pct + "% off)";
                    } else if (savingsLabel) {
                        savingsLabel.textContent = salePriceInput.value ? "Must be below " + usd.format(regularCents / 100) : "";
                    }
                } else if (savingsLabel) {
                    savingsLabel.textContent = "";
                }

                var rawCap = stockInput && stockInput.value ? parseInt(stockInput.value, 10) : null;
                var exceedsDayCap = !!(dayMaxRolls && dayMaxRolls > 0 && rawCap && rawCap > dayMaxRolls);
                if (capWarning) {
                    capWarning.hidden = !exceedsDayCap;
                    if (exceedsDayCap) {
                        capWarning.textContent = "Cannot exceed pickup date max (" + dayMaxRolls + " rolls).";
                    }
                }

                if (selectBox && selectBox.checked) {
                    selectedCount++;
                    if (rawCap && rawCap > 0) {
                        totalCappedRolls += rawCap;
                    } else {
                        anyUncapped = true;
                    }
                    menuItems.push({
                        name: card.dataset.productName || "",
                        qty: rawCap && rawCap > 0 ? rawCap : null,
                        maxPerOrder: maxInput && maxInput.value ? parseInt(maxInput.value, 10) : null,
                        regularCents: regularCents,
                        effectiveCents: effectiveCents,
                        isOnSale: isOnSale
                    });
                }
            });

            var summaryEl = document.getElementById("wizard-capacity-summary");
            if (summaryEl) {
                summaryEl.textContent = selectedCount + " flavor" + (selectedCount === 1 ? "" : "s") + " on lineup";
            }

            var subj = document.getElementById("wiz-email-subject");
            var head = document.getElementById("wiz-email-headline");
            var body = document.getElementById("wiz-email-body");
            var cta = document.getElementById("wiz-email-cta");
            var startSel = document.getElementById("wiz-start-time");
            var endSel = document.getElementById("wiz-end-time");
            var incMenu = document.getElementById("wiz-inc-menu");
            var incInfo = document.getElementById("wiz-inc-info");

            var pSubj = document.getElementById("preview-subject");
            var pHead = document.getElementById("preview-headline");
            var pBody = document.getElementById("preview-body");
            var pCta = document.getElementById("preview-cta");
            var pDate = document.getElementById("preview-date-line");
            var pWin = document.getElementById("preview-window-line");
            var pPickupBox = document.getElementById("preview-pickup-box");
            var pMenuBlock = document.getElementById("preview-menu-block");
            var pMenuList = document.getElementById("preview-menu-list");

            if (pSubj && subj) pSubj.textContent = subj.value || "(No subject)";
            if (pHead && head) pHead.textContent = head.value || (subj ? subj.value : "");
            if (pBody && body) pBody.textContent = body.value || "";
            if (pCta && cta) pCta.textContent = cta.value || "Reserve your rolls";

            if (pPickupBox && incInfo) pPickupBox.hidden = !incInfo.checked;
            if (pDate && dateInput && dateInput.value) {
                var dt = parseIsoDate(dateInput.value);
                if (dt) {
                    pDate.textContent = dt.toLocaleDateString("en-US", { weekday: "long", month: "long", day: "numeric", year: "numeric" });
                }
            }
            if (pWin) {
                var startLabel = startSel && startSel.selectedOptions[0] ? startSel.selectedOptions[0].textContent : "";
                var endLabel = endSel && endSel.selectedOptions[0] ? endSel.selectedOptions[0].textContent : "";
                pWin.textContent = (startLabel && endLabel) ? (startLabel + " \u2013 " + endLabel) : "Free local pickup";
            }

            if (pMenuBlock && incMenu) pMenuBlock.hidden = !incMenu.checked || menuItems.length === 0;
            if (pMenuList) {
                pMenuList.replaceChildren();
                menuItems.forEach(function (item) {
                    var row = document.createElement("div");
                    row.className = "d-flex justify-content-between align-items-center py-1 border-bottom";
                    var left = document.createElement("div");
                    var title = document.createElement("strong");
                    title.textContent = item.name;
                    var sub = document.createElement("div");
                    sub.className = "text-muted";
                    sub.style.fontSize = "12px";
                    sub.textContent = (item.qty ? item.qty + " max" : "Available") + (item.maxPerOrder ? " · max " + item.maxPerOrder + "/order" : "");
                    left.appendChild(title);
                    left.appendChild(sub);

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
                    var price = document.createElement("strong");
                    price.textContent = usd.format(item.effectiveCents / 100) + "/roll";
                    right.appendChild(price);

                    row.appendChild(left);
                    row.appendChild(right);
                    pMenuList.appendChild(row);
                });
            }
        }

        syncRefundState();
        updateSummaryAndPreview();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initWizard);
    } else {
        initWizard();
    }
    document.addEventListener("htmx:afterSettle", initWizard);
})();
