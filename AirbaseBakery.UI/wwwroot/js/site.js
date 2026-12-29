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
        if (event.detail.elt.closest("[data-stay]") && requested.pathname === received.pathname) return; // the camera stays allowed
        if (requested.origin + requested.pathname + requested.search !== received.origin + received.pathname + received.search) {
            event.preventDefault();
            location.assign(received.href);
        }
    });

    // A new message shows under the header until it's opened, or closed for this visit.
    (function () {
        var closed = null;
        try { closed = sessionStorage.getItem("replyClosed"); } catch (e) { /* shown again on the next page */ }

        function showReply() {
            var reply = document.querySelector("[data-reply]");
            if (reply) reply.hidden = reply.dataset.reply === closed;
        }

        document.addEventListener("click", function (event) {
            if (!event.target.closest("[data-reply-close]")) return;
            closed = event.target.closest("[data-reply]").dataset.reply;
            try { sessionStorage.setItem("replyClosed", closed); } catch (e) { /* only this page */ }
            showReply();
        });
        document.addEventListener("htmx:afterSettle", showReply);
        document.addEventListener("htmx:historyRestore", showReply);
        if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", showReply);
        else showReply();
    })();

    /* How something went (_Notice). Good news closes by itself once there was time to read it, but not while it is pointed at. */
    function timeNotes() {
        document.querySelectorAll("[data-pop-note]:not([data-timed]):not(.pop-note--problem)").forEach(function (note) {
            var timer;
            note.dataset.timed = "";
            function stay() { clearTimeout(timer); }
            function start() {
                stay();
                timer = setTimeout(function () { note.remove(); }, 5000 + note.textContent.trim().length * 60);
            }
            ["pointerenter", "focusin"].forEach(function (name) { note.addEventListener(name, stay); });
            ["pointerleave", "focusout"].forEach(function (name) { note.addEventListener(name, start); });
            start();
        });
    }

    document.addEventListener("htmx:afterSettle", timeNotes);
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", timeNotes);
    else timeNotes();

    document.addEventListener("click", function (event) {
        var close = event.target.closest("[data-pop-note-close]");
        if (close) close.closest("[data-pop-note]").remove();
        if (event.target.closest("[data-print]")) window.print();
        if (event.target.matches("[data-select-all]")) event.target.select();
    });

    document.addEventListener("change", function (event) {
        if (event.target.matches("[data-submit-on-change]")) event.target.form.requestSubmit();
    });

    // Copy to clipboard: <button data-copy="#selector"> or <button data-copy-text="value">
    document.addEventListener("click", function (event) {
        var copyBtn = event.target.closest("[data-copy], [data-copy-text]");
        if (!copyBtn) return;
        var target = copyBtn.dataset.copy && document.querySelector(copyBtn.dataset.copy);
        var text = copyBtn.dataset.copyText || (target && (target.value !== undefined ? target.value : target.textContent));
        if (!text) return;

        function say(words) {
            // Keeps the icon too.
            copyBtn._label = copyBtn._label || Array.from(copyBtn.childNodes);
            copyBtn.textContent = words;
            setTimeout(function () { copyBtn.replaceChildren.apply(copyBtn, copyBtn._label); }, 2000);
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
        var step = Number(button.dataset.step), size = Math.abs(step);
        // Amounts go up from the smallest one. data-smallest: none at all is fine too.
        var smallest = Number(input.dataset.smallest || min);
        var now = ((Number(input.value) || 0) - smallest) / size;
        // From a typed amount between two steps, goes to the nearest one.
        var next = smallest + (step > 0 ? Math.floor(now) : Math.ceil(now)) * size + step;
        if (next < smallest) next = step > 0 ? smallest : min;
        input.value = Math.min(max, next);
        input.dispatchEvent(new Event("change", {bubbles: true}));
    });

    // Auto-submit forms marked data-autosubmit when a field changes (e.g. cart quantities).
    document.addEventListener("change", function (event) {
        var form = event.target.closest("form[data-autosubmit]");
        if (form) form.requestSubmit();
    });

    // Remembers a half-written note while the customer signs in or changes a quantity. Cleared once they've paid.
    function keptFor(date) {
        return Object.keys(sessionStorage).filter(function (key) { return key.startsWith("keep-promo-" + date) || key.startsWith("keep-notes-" + date); });
    }

    function keepNotes() {
        try {
            var paid = document.querySelector("[data-forget]"); // the pickup date they just paid for
            if (paid) {
                keptFor(paid.dataset.forget).forEach(function (key) { sessionStorage.removeItem(key); });
            }
            // data-moved="2027-01-02 2027-01-09": rolls went to another date, so their note and code go along.
            document.querySelectorAll("[data-moved]").forEach(function (note) {
                note.dataset.moved.split(",").forEach(function (move) {
                    var dates = move.split(" ");
                    keptFor(dates[0]).forEach(function (key) {
                        var words = sessionStorage.getItem(key);
                        if (words) sessionStorage.setItem(key.replace(dates[0], dates[1]), words);
                        sessionStorage.removeItem(key);
                    });
                });
                note.remove();
            });
            document.querySelectorAll("[data-keep]").forEach(function (field) {
                if (field.dataset.refused) {
                    sessionStorage.removeItem("keep-" + field.dataset.keep); // a code that didn't work must not come back
                    return;
                }
                var typed = sessionStorage.getItem("keep-" + field.dataset.keep);
                // data-suggested: the page filled it in, so what the customer typed over it counts more.
                field.value = (field.hasAttribute("data-suggested") ? typed || field.value : field.value || typed) || "";
                if (field.selectedIndex === -1) field.value = ""; // fewer in the cart now than the note was for
                var folded = field.closest("details[data-open-filled]");
                if (folded && field.value) folded.open = true;
            });
        } catch (_) { /* storage switched off */ }
        document.querySelectorAll("[data-item-notes]").forEach(showItemNotes);
    }

    // Cart: the notes on one bake. Those with words in them show, and "Another note" opens the next.
    function showItemNotes(notes) {
        var rows = Array.from(notes.querySelectorAll("[data-item-note]"));
        rows.forEach(function (row) {
            if (!row.querySelector("input[type=text]").value) return;
            row.hidden = false;
            notes.open = true;
        });
        var more = notes.querySelector("[data-item-note-more]");
        if (more) more.hidden = rows.every(function (row) { return !row.hidden; });
    }
    document.addEventListener("click", function (event) {
        var more = event.target.closest("[data-item-note-more]");
        if (!more) return;
        var notes = more.closest("[data-item-notes]"), next = notes.querySelector("[data-item-note][hidden]");
        next.hidden = false;
        next.querySelector("input[type=text]").focus();
        showItemNotes(notes);
    });
    document.addEventListener("keydown", function (event) {
        if (event.key === "Enter" && event.target.matches("[data-item-note] input")) event.preventDefault(); // it would press Apply on the promo code
    });
    document.addEventListener("input", function (event) {
        if (!event.target.matches("[data-keep]")) return;
        try { sessionStorage.setItem("keep-" + event.target.dataset.keep, event.target.value); } catch (_) { /* storage switched off */ }
        document.querySelectorAll('[data-keep="' + CSS.escape(event.target.dataset.keep) + '"]').forEach(function (same) {
            if (same !== event.target) same.value = event.target.value; // the name and email are asked at each pickup date
        });
    });
    // <input data-enter="#button">: Enter presses this button instead of the first one in the form.
    document.addEventListener("keydown", function (event) {
        if (event.key !== "Enter" || !event.target.matches("[data-enter]")) return;
        event.preventDefault();
        document.querySelector(event.target.dataset.enter).click();
    });
    document.addEventListener("DOMContentLoaded", keepNotes);
    document.addEventListener("htmx:afterSettle", keepNotes);

    // Every fold-out (<details>) slides open and shut, except class="no-fold". Clicking again halfway turns it around.
    // data-one-open="name": opening one shuts the others with that name.
    document.addEventListener("click", function (event) {
        var summary = event.target.closest("details:not(.no-fold) > summary");
        if (!summary || event.defaultPrevented) return;
        event.preventDefault();
        var fold = summary.parentElement;
        var opening = !fold.open || fold.classList.contains("is-closing");
        if (opening && fold.dataset.oneOpen) {
            document.querySelectorAll('details[open][data-one-open="' + fold.dataset.oneOpen + '"]').forEach(function (other) {
                if (other !== fold) slideFold(other, false);
            });
        }
        slideFold(fold, opening, function () {
            if (opening && fold.dataset.oneOpen) summary.scrollIntoView({block: "nearest"}); // the one that shut above may have pulled it off the screen
        });
    });

    function slideFold(fold, opening, done) {
        if (matchMedia("(prefers-reduced-motion: reduce)").matches) {
            fold.open = opening;
            if (done) done();
            return;
        }
        var from = fold.offsetHeight;
        fold.getAnimations().forEach(function (running) { running.cancel(); });
        fold.open = opening;
        var to = fold.offsetHeight;
        fold.open = true; // while it shuts, what's inside is still seen
        fold.classList.toggle("is-opening", opening);
        fold.classList.toggle("is-closing", !opening);
        fold.animate([{height: from + "px"}, {height: to + "px"}], {duration: 350, easing: "cubic-bezier(0.6, 0, 0.2, 1)"}).onfinish = function () {
            fold.open = opening;
            fold.classList.remove("is-opening", "is-closing");
            if (done) done();
        };
    }

    // The one pop-up for questions and warnings. Title: a short question. Text: what happens, if it isn't obvious.
    // Content: an element with more in it, such as the color picker. Gives back the box.
    // Each action is {label, primary, danger, run} or {label, primary, danger, href}. Danger is for what deletes or cancels.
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
        if (question.dates && question.dates.length) {
            var list = document.createElement("ul");
            list.className = "ask__dates tabular-nums";
            question.dates.forEach(function (date) {
                var item = document.createElement("li");
                item.textContent = date;
                list.append(item);
            });
            box.append(list);
        }
        if (question.content) box.append(question.content);
        var actions = document.createElement("div");
        actions.className = "ask__actions";
        question.actions.concat({label: question.cancel || "Never mind"}).forEach(function (action) {
            var button = document.createElement(action.href ? "a" : "button");
            if (action.href) button.href = action.href;
            else button.type = "button";
            button.className = "btn " + (action.danger ? "btn-danger" : action.primary ? "btn-primary" : "btn-outline-primary");
            button.textContent = action.label;
            button.addEventListener("click", function () {
                box.close();
                if (action.run) action.run();
                // The second half of a double click would land on whatever is behind the question.
                function swallow(second) {
                    if (!second.isTrusted) return;
                    second.preventDefault();
                    second.stopImmediatePropagation();
                }
                document.addEventListener("click", swallow, true);
                setTimeout(function () { document.removeEventListener("click", swallow, true); }, 400);
            });
            actions.append(button);
        });
        box.append(actions);
        function isOutside(event) {
            var edge = box.getBoundingClientRect();
            return event.target === box &&
                (event.clientX < edge.left || event.clientX > edge.right || event.clientY < edge.top || event.clientY > edge.bottom);
        }
        // A drag that starts in the box and ends outside it doesn't close it.
        var pressedOutside = false;
        box.addEventListener("pointerdown", function (event) { pressedOutside = isOutside(event); });
        box.addEventListener("click", function (event) {
            if (pressedOutside && isOutside(event)) box.close();
        });
        box.addEventListener("close", function () {
            box.remove();
        });
        document.body.append(box);
        box.showModal();
        return box;
    };

    // A double click must not send a form twice.
    var sentAt = new WeakMap();
    document.addEventListener("submit", function (event) {
        var form = event.target;
        if (form.hasAttribute("data-autosubmit")) return;
        // Still on its way, such as photos from a phone (is-busy), or only just sent.
        if (form.querySelector(".is-busy") || Date.now() - (sentAt.get(form) || 0) < 1500) {
            event.preventDefault();
            event.stopImmediatePropagation();
            return;
        }
        sentAt.set(form, Date.now());
        // Stopped because something is missing: the next try is a new one, however quick.
        setTimeout(function () {
            if (event.defaultPrevented && form.querySelector(".input-validation-error, :invalid")) sentAt.delete(form);
        });
    }, true);
    // For scripts that stop a form to do something first and then send it themselves.
    window.formNotSentYet = function (form) {
        sentAt.delete(form);
    };

    /* <form data-warn-unsaved>: ask before typed changes are lost to a link, another form or closing the tab. */
    var leavingOnPurpose = false;
    window.markUnsaved = function (form) {
        form._unsaved = true;
    };
    function unsavedForm(except) {
        return Array.from(document.querySelectorAll("form[data-warn-unsaved]")).find(function (form) {
            return form !== except && form._unsaved;
        });
    }
    function askToLeave(go, savesAPart) {
        window.askBakery({
            title: savesAPart ? "Save only this part?" : "Leave without saving?",
            text: savesAPart ? "You'd lose your other changes on this page." : "Your changes on this page haven't been saved.",
            actions: [{
                label: savesAPart ? "Save only this" : "Leave", danger: true, run: function () {
                    document.querySelectorAll("form[data-warn-unsaved]").forEach(function (form) { form._unsaved = false; });
                    go();
                }
            }],
            cancel: "Stay here"
        });
    }
    ["input", "change", "click"].forEach(function (name) {
        document.addEventListener(name, function (event) {
            if (!event.isTrusted || !event.target.closest) return;
            var form = event.target.closest("form[data-warn-unsaved]");
            if (form && (name !== "click" || event.target.closest("[data-step]"))) window.markUnsaved(form);
        });
    });
    document.addEventListener("click", function (event) {
        var link = event.target.closest("a[href]");
        if (!link || event.defaultPrevented || event.button || event.ctrlKey || event.metaKey || event.shiftKey || link.target === "_blank" || link.hasAttribute("download")) return;
        var to = new URL(link.href, location.href);
        if (!/^http/.test(to.protocol) || (to.hash && to.pathname + to.search === location.pathname + location.search) || !unsavedForm()) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        askToLeave(function () { link.click(); });
    }, true);
    document.addEventListener("submit", function (event) {
        var form = event.target;
        if (form.hasAttribute("data-carries-quote") || !unsavedForm(form)) return;
        var submitter = event.submitter;
        event.preventDefault();
        event.stopImmediatePropagation();
        window.formNotSentYet(form);
        askToLeave(function () { form.requestSubmit(submitter); }, form.hasAttribute("data-warn-unsaved"));
    }, true);
    document.addEventListener("submit", function (event) {
        // Once every other check has let it through.
        setTimeout(function () {
            if (event.defaultPrevented) return;
            leavingOnPurpose = true;
            event.target._unsaved = false;
            if (!event.target.hasAttribute("data-downloads")) showBusy(event.submitter);
        });
    });
    // A slow save, such as photos from a phone, must not look as if nothing happened.
    function showBusy(button) {
        if (!button) return;
        var wait = setTimeout(function () {
            button.classList.add("is-busy");
            button.setAttribute("aria-busy", "true");
        }, 400);
        function done() {
            clearTimeout(wait);
            button.classList.remove("is-busy");
            button.removeAttribute("aria-busy");
        }
        window.addEventListener("pageshow", done, {once: true}); // back to this page
        document.addEventListener("htmx:afterRequest", done, {once: true});
        setTimeout(done, 60000);
    }
    window.addEventListener("beforeunload", function (event) {
        if (!leavingOnPurpose && unsavedForm()) event.preventDefault();
    });
    window.addEventListener("pageshow", function () { leavingOnPurpose = false; });

    // Check before anything that can't be undone: <button data-confirm="Delete this? It can't be undone.">
    // Each new line after that is a date, such as "Sat, Jan 2".
    var confirmed = null;
    document.addEventListener("submit", function (event) {
        var form = event.target;
        var submitter = event.submitter;
        var message = (submitter && submitter.dataset.confirm) || form.dataset.confirm;
        if (!message || confirmed === form) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        window.formNotSentYet(form);
        var lines = message.split("\n");
        message = lines.shift();
        // The question is the heading, and the rest is explained under it.
        var split = message.indexOf("?") + 1 || message.indexOf(". ") + 1 || message.length;
        window.askBakery({
            title: message.slice(0, split),
            text: message.slice(split).trim(),
            dates: lines,
            cancel: submitter && submitter.dataset.confirmCancel,
            actions: [{
                label: (submitter && submitter.textContent.trim()) || "Yes",
                primary: true,
                danger: !!submitter && submitter.matches(".btn-danger, .btn-outline-danger, .text-danger"),
                run: function () {
                    confirmed = form;
                    form.requestSubmit(submitter);
                    confirmed = null;
                }
            }]
        });
    });

    // An empty file would otherwise be left out without a word.
    document.addEventListener("change", function (event) {
        var input = event.target;
        if (!input.matches("input[type=file]")) return;
        // data-max-files and data-max-bytes: said here, because a form that comes back has lost its photos.
        var files = Array.from(input.files || []);
        var most = Number(input.dataset.maxFiles), bytes = Number(input.dataset.maxBytes);
        var empty = files.find(function (file) { return file.size === 0; });
        var big = bytes && files.find(function (file) { return file.size > bytes; });
        input.setCustomValidity(empty ? "“" + empty.name + "” is empty. Choose another file."
            : most && files.length > most ? "Choose up to " + most + " photos."
            : big ? "“" + big.name + "” is too big. Each photo can be up to " + Math.floor(bytes / 1048576) + " MB." : "");
        if (!input.validity.valid) input.reportValidity();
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
            img.addEventListener("error", function () {
                img.remove();
                if (!Array.from(input.files).includes(file) || !input.validity.valid) return;
                input.setCustomValidity("“" + file.name + "” isn't a photo I can open. Use PNG or JPEG.");
                input.reportValidity();
            });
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
        if (!baseCents || !(threshold >= 0) || !extraCents || extraCents >= baseCents) return;
        // No point offering a price they can't reach.
        nudge.hidden = Number(input.max || 100) <= threshold;

        var min = Number(input.min || 1);
        var max = Number(input.max || 100);
        var parsed = parseInt(input.value, 10);
        var qty = Number.isFinite(parsed) ? Math.min(max, Math.max(min, parsed)) : min;

        var step = Number(input.step) || 1;

        var baseQty = Math.min(qty, threshold);
        var extraQty = Math.max(0, qty - threshold);
        var totalCents = baseQty * baseCents + extraQty * extraCents;
        var savingsCents = Math.max(0, qty * baseCents - totalCents);

        if (savingsCents > 0) {
            var avgCents = Math.round(totalCents / qty);
            nudge.classList.add("is-saving");
            nudge.textContent = "Total " + formatUsd(totalCents) + " \u00b7 Saving " + formatUsd(savingsCents) + " (" + formatUsd(avgCents) + " each)";
        } else if (qty === threshold) {
            nudge.classList.remove("is-saving");
            nudge.textContent = "Total " + formatUsd(totalCents) + " \u00b7 Add " + step + " more for " + formatUsd(extraCents * step) + " (save " + formatUsd((baseCents - extraCents) * step) + ")";
        } else {
            var toUnlock = Math.ceil((threshold - qty + 1) / step) * step;
            nudge.classList.remove("is-saving");
            nudge.textContent = "Total " + formatUsd(totalCents) + " \u00b7 Add " + toUnlock + " more to get extras at " + formatUsd(extraCents) + " each";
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
        if (v.patternMismatch && field.title) return field.title;
        if (v.stepMismatch) return Number(field.step || 1) === 1 ? "Enter a whole number." : Number(field.step) > 1 ? (Number(field.min) > 0 && field.min !== field.step ? "Starts at " + field.min + ", then " + field.step + " at a time." : "This is sold in sets of " + field.step + ".") : "Use at most two decimals.";
        if (v.tooShort) return "Use at least " + field.minLength + " characters.";
        return field.validationMessage;
    }

    function problemSpot(field) {
        return field.closest(".pickup-card-actions, .form-check, .cart-line-actions, .color-token-row") || field.closest(".input-group, .ld-dp-wrap, .qty, [data-password-field]") || field;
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
            // What the server said about the old answer no longer applies.
            if (field.name && field.classList.contains("input-validation-error")) {
                field.classList.remove("input-validation-error");
                document.querySelectorAll("[data-valmsg-for]").forEach(function (message) {
                    if (message.dataset.valmsgFor === field.name) message.replaceChildren();
                });
            }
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
        rail.scrollLeft += chosen.getBoundingClientRect().left - rail.getBoundingClientRect().left - 44; // a bit of the date before it, so it is clear there is one
    }

    /* <form data-keep-place>: after sending it, the page opens where the person was instead of at the top. */
    document.addEventListener("submit", function (event) {
        if (event.defaultPrevented || !event.target.matches("[data-keep-place]")) return;
        sessionStorage.setItem("keep-place", JSON.stringify({page: location.pathname, top: scrollY, at: Date.now(), focus: focusName()}));
    });

    /* So the same button can be pressed again with the keyboard. Not for text boxes, which open a phone's keyboard. */
    function focusName() {
        var field = document.activeElement;
        return field && field.matches("button, select") ? field.id || field.getAttribute("aria-label") : null;
    }

    /* A problem the server found, or something that is only shown once, must not be waiting below the screen. */
    function showWhatNeedsAttention() {
        var spot = Array.from(document.querySelectorAll("#main [data-show-first], #main .validation-summary-errors, #main .field-validation-error")).find(function (item) {
            return item.checkVisibility() && item.textContent.trim();
        });
        if (!spot) return;
        var box = spot.getBoundingClientRect();
        if (box.top < 80 || box.bottom > innerHeight - 80) spot.scrollIntoView({block: box.height > innerHeight / 2 ? "start" : "center", behavior: "instant"});
    }

    function returnToPlace() {
        var place = JSON.parse(sessionStorage.getItem("keep-place") || "null");
        sessionStorage.removeItem("keep-place");
        if (place && place.page === location.pathname && Date.now() - place.at < 15000) {
            window.scrollTo({top: place.top, behavior: "instant"});
            var field = place.focus && Array.from(document.querySelectorAll("button, select")).find(function (item) {
                return item.id === place.focus || item.getAttribute("aria-label") === place.focus;
            });
            if (field) field.focus({preventScroll: true});
        }
        showWhatNeedsAttention();
    }

    // The gray example in an empty text box can take more lines than the box has, most of all on a phone.
    // The box is always tall enough for it.
    var exampleWidths = new ResizeObserver(function (entries) {
        entries.forEach(function (entry) { fitExample(entry.target); });
    });

    function fitExample(box) {
        if (box._exampleWidth === box.clientWidth || !box.clientWidth || box.value) return;
        box._exampleWidth = box.clientWidth;
        box.style.minHeight = "";
        var height = box.offsetHeight;
        box.value = box.placeholder;
        var needed = box.scrollHeight + box.offsetHeight - box.clientHeight;
        box.value = "";
        if (needed > height) box.style.minHeight = needed + "px";
    }

    function watchExamples() {
        document.querySelectorAll("textarea[placeholder]").forEach(function (box) { exampleWidths.observe(box); });
    }

    watchExamples();
    document.addEventListener("htmx:afterSettle", watchExamples);

    /* .segmented-control[data-views="name"]: its [data-view-button]s show one [data-view] of the section at a time, and remember which. */
    function showView(buttons, name) {
        var chosen = buttons.querySelector('[data-view-button="' + name + '"]');
        if (!chosen) return;
        buttons.querySelectorAll("[data-view-button]").forEach(function (button) {
            button.classList.toggle("active", button === chosen);
            button.setAttribute("aria-pressed", String(button === chosen));
        });
        buttons.closest("section").querySelectorAll("[data-view]").forEach(function (view) { view.hidden = view.dataset.view !== name; });
    }

    document.addEventListener("click", function (event) {
        var button = event.target.closest("[data-view-button]");
        if (!button) return;
        var buttons = button.closest("[data-views]");
        sessionStorage.setItem("view-" + buttons.dataset.views, button.dataset.viewButton);
        showView(buttons, button.dataset.viewButton);
    });

    function initialize() {
        document.querySelectorAll("[data-views]").forEach(function (buttons) {
            showView(buttons, sessionStorage.getItem("view-" + buttons.dataset.views));
        });
        showChosenDate();
        initializePasswords();
        initializeRollingPricing();
        // Sent back with a problem: what they typed still isn't saved.
        document.querySelectorAll("form[data-warn-unsaved]").forEach(function (form) {
            if (form.querySelector(".validation-summary-errors, .field-validation-error")) window.markUnsaved(form);
        });
    }

    window.addEventListener("load", function () {
        initialize();
        returnToPlace();
    });
    document.addEventListener("htmx:afterSettle", function (event) {
        if (event.detail.elt.id === "page-shell") {
            initialize();
            showWhatNeedsAttention();
        }
    });
    document.addEventListener("htmx:historyRestore", initialize);
    /* The owner menu is taller than most screens, so it starts where the current page is. */
    function showCurrentPage() {
        var groups = document.querySelector("#nav .nav__groups");
        var current = groups && groups.querySelector("[aria-current]:not([aria-current='false'])");
        if (!current) return;
        var box = groups.getBoundingClientRect();
        var link = current.getBoundingClientRect();
        if (link.top < box.top || link.bottom > box.bottom) groups.scrollTop += link.top - box.top - box.height / 2;
    }

    showCurrentPage();
    document.addEventListener("htmx:afterSettle", function (event) {
        if (event.detail.elt.id === "page-shell") showCurrentPage();
    });
})();
