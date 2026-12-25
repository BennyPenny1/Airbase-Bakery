// Airbase Bakery: small progressive enhancements. Every page works without JavaScript.
(function () {
    "use strict";

    // Pages that refresh themselves wait while nobody is looking, so a message isn't counted as read too early.
    document.addEventListener("htmx:beforeRequest", function (event) {
        if (document.hidden && event.target.matches("[data-live]")) event.preventDefault();
    });

    document.addEventListener("htmx:beforeOnLoad", function (event) {
        if (!event.detail.boosted || !event.detail.xhr.responseURL) return;
        var requested = new URL(event.detail.requestConfig.path, location.href);
        var received = new URL(event.detail.xhr.responseURL);
        if (requested.origin + requested.pathname + requested.search !== received.origin + received.pathname + received.search) {
            event.preventDefault();
            location.assign(received.href);
        }
    });

    // "Go back" buttons ([data-go-back]): go to the last page visited on this site (in this tab) that isn't the
    // current one, or the homepage if there isn't one. Every page records itself; reloads and saves that land on
    // the same URL don't count as a new page.
    (function () {
        var here;
        var previous = null;

        function recordPage() {
            here = location.pathname + location.search;
            try {
                var last = sessionStorage.getItem("siteCurrentPage");
                previous = sessionStorage.getItem("sitePreviousPage");
                if (last && last !== here) {
                    previous = last;
                    sessionStorage.setItem("sitePreviousPage", last);
                }
                sessionStorage.setItem("siteCurrentPage", here);
            } catch (e) {
                // Storage unavailable (private mode etc.): Go back just goes home.
            }
        }

        recordPage();
        document.addEventListener("htmx:afterSettle", function (event) {
            if (event.detail.elt.id === "page-shell") recordPage();
        });
        document.addEventListener("htmx:historyRestore", recordPage);

        document.addEventListener("click", function (event) {
            if (!event.target.closest("[data-go-back]")) return;
            location.href = previous && previous !== here ? previous : "/";
        });
    })();

    document.addEventListener("click", function (event) {
        if (event.target.closest("[data-print]")) window.print();
        if (event.target.matches("[data-select-all]")) event.target.select();
    });

    document.addEventListener("change", function (event) {
        if (event.target.matches("[data-submit-on-change]")) event.target.form.submit();
    });

    // Owner sidebar mobile drawer toggle
    function closeOwnerDrawer() {
        var shellToClose = document.getElementById("owner-shell");
        if (shellToClose) shellToClose.classList.remove("is-drawer-open");
        var btn = document.querySelector("[data-owner-drawer-toggle]");
        if (btn) btn.setAttribute("aria-expanded", "false");
    }

    document.addEventListener("click", function (event) {
        var toggle = event.target.closest("[data-owner-drawer-toggle]");
        if (toggle) {
            var shell = document.getElementById("owner-shell");
            if (!shell) return;
            var open = shell.classList.toggle("is-drawer-open");
            toggle.setAttribute("aria-expanded", String(open));
            return;
        }
        if (event.target.closest("[data-owner-drawer-close]") || event.target.closest(".owner-sidebar-link")) {
            closeOwnerDrawer();
        }
    });

    document.addEventListener("keydown", function (event) {
        if (event.key === "Escape") {
            closeOwnerDrawer();
        }
    });

    // Copy to clipboard: <button data-copy="#selector"> or <button data-copy-text="value">
    document.addEventListener("click", function (event) {
        var copyBtn = event.target.closest("[data-copy], [data-copy-text]");
        if (!copyBtn) return;
        var target = copyBtn.dataset.copy && document.querySelector(copyBtn.dataset.copy);
        var text = copyBtn.dataset.copyText || (target && (target.value !== undefined ? target.value : target.textContent));
        if (!text) return;

        function say(words) {
            var label = copyBtn.dataset.label = copyBtn.dataset.label || copyBtn.textContent;
            copyBtn.textContent = words;
            setTimeout(function () { copyBtn.textContent = label; }, 2000);
        }

        function copyByHand() {
            if (!target || !target.select) return say("Couldn't copy");
            target.select();
            say("Press Ctrl+C");
        }

        if (!navigator.clipboard) return copyByHand();
        navigator.clipboard.writeText(text.trim()).then(function () { say("Copied"); }, copyByHand);
    });

    // Quantity steppers: <div data-qty><button data-step="-1"> <input type="number"> <button data-step="1"></div>
    document.addEventListener("click", function (event) {
        var button = event.target.closest("[data-qty] [data-step]");
        if (!button) return;
        var input = button.parentElement.querySelector("input[type=number]");
        var min = Number(input.min || 0), max = Number(input.max || 100);
        var next = Math.min(max, Math.max(min, (Number(input.value) || 0) + Number(button.dataset.step)));
        input.value = next;
        input.dispatchEvent(new Event("change", {bubbles: true}));
    });

    // Auto-submit forms marked data-autosubmit when a field changes (e.g. cart quantities).
    document.addEventListener("change", function (event) {
        var form = event.target.closest("form[data-autosubmit]");
        if (form) form.requestSubmit ? form.requestSubmit() : form.submit();
    });

    // Remembers a half-written note while the customer signs in or changes a quantity. Cleared once they've paid.
    function keepNotes() {
        try {
            var paid = document.querySelector("[data-forget]"); // the pickup date they just paid for
            if (paid) {
                ["promo-", "notes-"].forEach(function (key) { sessionStorage.removeItem("keep-" + key + paid.dataset.forget); });
            }
            document.querySelectorAll("[data-keep]").forEach(function (field) {
                field.value = field.value || sessionStorage.getItem("keep-" + field.dataset.keep) || "";
            });
        } catch (_) { /* storage switched off */ }
    }
    document.addEventListener("input", function (event) {
        if (!event.target.matches("[data-keep]")) return;
        try { sessionStorage.setItem("keep-" + event.target.dataset.keep, event.target.value); } catch (_) { /* storage switched off */ }
    });
    document.addEventListener("DOMContentLoaded", keepNotes);
    document.addEventListener("htmx:afterSettle", keepNotes);

    // One question box for the whole site. Each action is {label, primary, run} or {label, primary, href}.
    window.askBakery = function (question) {
        var box = document.createElement("dialog");
        box.className = "ask";
        var title = document.createElement("h2");
        title.className = "ask__title";
        title.id = "ask-title";
        title.textContent = question.title;
        box.setAttribute("aria-labelledby", title.id);
        box.append(title);
        if (question.text) {
            var text = document.createElement("p");
            text.className = "ask__text";
            text.textContent = question.text;
            box.append(text);
        }
        var actions = document.createElement("div");
        actions.className = "ask__actions";
        question.actions.concat({label: question.cancel || "Never mind"}).forEach(function (action) {
            var button = document.createElement(action.href ? "a" : "button");
            if (action.href) button.href = action.href;
            else button.type = "button";
            button.className = "btn " + (action.primary ? "btn-primary" : "btn-outline-primary");
            button.textContent = action.label;
            button.addEventListener("click", function () {
                box.close();
                if (action.run) action.run();
            });
            actions.append(button);
        });
        box.append(actions);
        box.addEventListener("click", function (event) {
            var edge = box.getBoundingClientRect();
            var outside = event.clientX < edge.left || event.clientX > edge.right || event.clientY < edge.top || event.clientY > edge.bottom;
            if (event.target === box && outside) box.close();
        });
        box.addEventListener("close", function () {
            box.remove();
        });
        document.body.append(box);
        box.showModal();
    };

    // A double click must not send a form twice.
    var sentAt = new WeakMap();
    document.addEventListener("submit", function (event) {
        var form = event.target;
        if (form.hasAttribute("data-autosubmit")) return;
        if (Date.now() - (sentAt.get(form) || 0) < 1500) {
            event.preventDefault();
            event.stopImmediatePropagation();
            return;
        }
        sentAt.set(form, Date.now());
    }, true);
    // For scripts that stop a form to do something first and then send it themselves.
    window.formNotSentYet = function (form) {
        sentAt.delete(form);
    };

    // Check before anything that can't be undone: <button data-confirm="Delete this? It can't be undone.">
    var confirmed = null;
    document.addEventListener("submit", function (event) {
        var form = event.target;
        var submitter = event.submitter;
        var message = (submitter && submitter.dataset.confirm) || form.dataset.confirm;
        if (!message || confirmed === form) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        window.formNotSentYet(form);
        var split = message.indexOf("?") + 1 || message.length;
        window.askBakery({
            title: message.slice(0, split),
            text: message.slice(split).trim(),
            actions: [{
                label: (submitter && submitter.textContent.trim()) || "Yes",
                primary: true,
                run: function () {
                    confirmed = form;
                    form.requestSubmit(submitter);
                    confirmed = null;
                }
            }]
        });
    });

    // Live preview for image uploads: <input type="file" data-preview="#imgId">
    document.addEventListener("change", function (event) {
        var input = event.target;
        if (!input.matches("input[type=file][data-preview]") || !input.files || !input.files[0]) return;
        var preview = document.querySelector(input.dataset.preview);
        if (!preview) return;
        preview.src = URL.createObjectURL(input.files[0]);
        preview.hidden = false;
    });

    // Multi-photo upload previews: <input type="file" multiple data-preview-list="#containerId">
    document.addEventListener("change", function (event) {
        var input = event.target;
        if (!input.matches("input[type=file][data-preview-list]")) return;
        var list = document.querySelector(input.dataset.previewList);
        if (!list) return;
        list.replaceChildren();
        Array.prototype.forEach.call(input.files || [], function (file) {
            var img = document.createElement("img");
            img.src = URL.createObjectURL(file);
            img.alt = "";
            img.className = "thumb";
            list.appendChild(img);
        });
    });

    // Show/hide password: <div data-password-field><input type="password"><button data-password-toggle hidden></div>.
    // The button starts hidden so it only appears when this script can make it work.
    var initializedPasswords = new WeakSet();

    function initializePasswords() {
        document.querySelectorAll("[data-password-field]").forEach(function (field) {
            var input = field.querySelector("input");
            var button = field.querySelector("[data-password-toggle]");
            if (!input || !button || initializedPasswords.has(field)) return;
            initializedPasswords.add(field);
            button.hidden = false;
            button.addEventListener("click", function () {
                var show = input.type === "password";
                input.type = show ? "text" : "password";
                button.textContent = show ? "Hide" : "Show";
                button.setAttribute("aria-pressed", show ? "true" : "false");
                button.setAttribute("aria-label", show ? "Hide password" : "Show password");
                input.focus();
            });
        });
    }

    // Never submit with the password showing (so browsers don't offer to save it as plain form history).
    document.addEventListener("submit", function (event) {
        event.target.querySelectorAll("[data-password-field] input[type=text]").forEach(function (input) {
            input.type = "password";
        });
    });

    // "Add files" buttons: hidden until files are chosen (<div data-upload-picker> file input + [data-upload-button]).
    var initializedUploads = new WeakSet();

    function initializeUploads() {
        document.querySelectorAll("[data-upload-picker]").forEach(function (picker) {
            var input = picker.querySelector("input[type=file]");
            var button = picker.querySelector("[data-upload-button]");
            if (!input || !button || initializedUploads.has(picker)) return;
            initializedUploads.add(picker);
            var sync = function () {
                var count = input.files ? input.files.length : 0;
                button.hidden = count === 0;
                button.textContent = count > 1 ? "Add " + count + " files" : "Add file";
            };
            input.addEventListener("change", sync);
            sync();
        });
    }

    // Drag-to-reorder photo lists (SortableJS is loaded only on pages that use it, after this file).
    function initializeSortable() {
        if (!window.Sortable) return;
        document.querySelectorAll("[data-sortable]").forEach(function (list) {
            if (Sortable.get(list)) return;
            Sortable.create(list, {
                animation: 150,
                ghostClass: "sorting-ghost",
                filter: ".remove, input, textarea, select, label",
                preventOnFilter: false
            });
        });
    }

    // Live rolling-pricing nudge on product cards: updates total & savings as quantity changes.
    var usdFormatter = new Intl.NumberFormat("en-US", {style: "currency", currency: "USD"});

    function formatUsd(cents) {
        return usdFormatter.format(cents / 100);
    }

    function updateRollingNudge(form) {
        var nudge = form.querySelector("[data-rolling-nudge]");
        var input = form.querySelector("input[name=quantity]");
        if (!nudge || !input) return;

        var baseCents = Number(form.dataset.baseCents);
        var threshold = Number(form.dataset.threshold);
        var extraCents = Number(form.dataset.extraCents);
        if (!baseCents || !threshold || !extraCents || extraCents >= baseCents) return;
        // No point offering a price they can't reach.
        nudge.hidden = Number(input.max || 100) <= threshold;

        var min = Number(input.min || 1);
        var max = Number(input.max || 100);
        var parsed = parseInt(input.value, 10);
        var qty = Number.isFinite(parsed) ? Math.min(max, Math.max(min, parsed)) : min;

        var baseQty = Math.min(qty, threshold);
        var extraQty = Math.max(0, qty - threshold);
        var totalCents = baseQty * baseCents + extraQty * extraCents;
        var savingsCents = Math.max(0, qty * baseCents - totalCents);

        if (savingsCents > 0) {
            var avgCents = Math.round(totalCents / qty);
            nudge.classList.add("is-saving");
            nudge.textContent = "Total " + formatUsd(totalCents) + " \u00b7 Saving " + formatUsd(savingsCents) + " (" + formatUsd(avgCents) + "/roll avg)";
        } else if (qty === threshold) {
            nudge.classList.remove("is-saving");
            nudge.textContent = "Total " + formatUsd(totalCents) + " \u00b7 Add 1 more for just " + formatUsd(extraCents) + " (save " + formatUsd(baseCents - extraCents) + ")";
        } else {
            var toUnlock = threshold - qty + 1;
            nudge.classList.remove("is-saving");
            nudge.textContent = "Total " + formatUsd(totalCents) + " \u00b7 Add " + toUnlock + " more to get " + formatUsd(extraCents) + "/roll on extras";
        }
    }

    function initializeRollingPricing() {
        document.querySelectorAll("form[data-rolling-pricing]").forEach(updateRollingNudge);
    }

    document.addEventListener("input", function (event) {
        var form = event.target.closest("form[data-rolling-pricing]");
        if (form) updateRollingNudge(form);
    });

    document.addEventListener("change", function (event) {
        var form = event.target.closest("form[data-rolling-pricing]");
        if (form) updateRollingNudge(form);
    });

    /* Problems a browser finds in a form are shown under the field in the site's style, not in the browser's pop-up. */
    var firstInvalid = null;

    function problemWith(field) {
        var v = field.validity;
        if (v.valueMissing) {
            return field.type === "checkbox" ? "Check this box to continue."
                : field.type === "radio" || field.tagName === "SELECT" ? "Choose one."
                : field.type === "date" ? "Choose a date." : "Fill this in.";
        }
        if (v.typeMismatch && field.type === "email") return "Enter a full email address, like name@example.com.";
        if (v.rangeOverflow && field.type === "number") return "The most you can enter is " + field.max + ".";
        if (v.rangeUnderflow && field.type === "number") return "The least you can enter is " + field.min + ".";
        if (v.rangeOverflow || v.rangeUnderflow) return "Choose a different date.";
        if (v.tooShort) return "Use at least " + field.minLength + " characters.";
        return field.validationMessage;
    }

    function problemSpot(field) {
        return field.closest(".pickup-card-actions, .form-check") || field.closest(".input-group, .ld-dp-wrap, .qty, [data-password-field]") || field;
    }

    document.addEventListener("invalid", function (event) {
        var field = event.target;
        event.preventDefault();
        if (!field._problem) {
            field._problem = document.createElement("div");
            field._problem.className = "text-danger small mt-1";
            field._problem.setAttribute("role", "alert");
        }
        field._problem.textContent = problemWith(field);
        problemSpot(field).after(field._problem);
        field.setAttribute("aria-invalid", "true");
        if (firstInvalid) return;
        firstInvalid = field;
        // After anything that opens the part of the page the field is in.
        setTimeout(function () {
            (firstInvalid._ldDateTrigger || firstInvalid).focus();
            firstInvalid = null;
        });
    }, true);

    ["input", "change"].forEach(function (name) {
        document.addEventListener(name, function (event) {
            var field = event.target;
            if (!field._problem || !field.validity.valid) return;
            field._problem.remove();
            field._problem = null;
            field.removeAttribute("aria-invalid");
        }, true);
    });

    /* On a phone the chosen pickup date can start off-screen in the sideways list. */
    function showChosenDate() {
        var chosen = document.querySelector(".pickup-date-rail .is-selected");
        if (!chosen) return;
        var rail = chosen.parentElement;
        rail.scrollLeft += chosen.getBoundingClientRect().left - rail.getBoundingClientRect().left - 16;
    }

    /* <form data-keep-place>: after sending it, the page opens where the person was instead of at the top. */
    document.addEventListener("submit", function (event) {
        if (event.defaultPrevented || !event.target.matches("[data-keep-place]")) return;
        sessionStorage.setItem("keep-place", JSON.stringify({page: location.pathname, top: scrollY, at: Date.now()}));
    });

    function returnToPlace() {
        var place = JSON.parse(sessionStorage.getItem("keep-place") || "null");
        sessionStorage.removeItem("keep-place");
        if (place && place.page === location.pathname && Date.now() - place.at < 15000) {
            window.scrollTo({top: place.top, behavior: "instant"});
        }
        // Wait for a jump to a #section, then bring the message along if it was left behind.
        setTimeout(function () {
            var message = document.querySelector(".ok-status-alert");
            if (message && message.getBoundingClientRect().bottom < 68) message.classList.add("is-floating");
        }, place ? 0 : 700);
    }

    function initialize() {
        showChosenDate();
        initializePasswords();
        initializeUploads();
        initializeSortable();
        initializeRollingPricing();
    }

    window.addEventListener("load", function () {
        initialize();
        returnToPlace();
    });
    document.addEventListener("htmx:afterSettle", function (event) {
        if (event.detail.elt.id === "page-shell") initialize();
    });
    document.addEventListener("htmx:historyRestore", initialize);
    document.addEventListener("load", function (event) {
        if (event.target.tagName === "SCRIPT" && window.Sortable) initializeSortable();
    }, true);
})();
