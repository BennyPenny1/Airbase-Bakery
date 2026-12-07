// Airbase Bakery: small progressive enhancements. Every page works without JavaScript.
(function () {
    "use strict";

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

    // Confirmation for destructive actions: <button data-confirm="Delete this?">
    document.addEventListener("submit", function (event) {
        var submitter = event.submitter;
        var message = (submitter && submitter.dataset.confirm) || event.target.dataset.confirm;
        if (message && !window.confirm(message)) event.preventDefault();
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

    // Gallery slideshow: start automatically unless reduced motion is preferred, and let the button control playback.
    var initializedSlideshows = new WeakSet();

    function initializePage() {
        document.querySelectorAll("[data-slideshow]").forEach(function (element) {
            if (!window.bootstrap) return;
            var toggle = element.querySelector("[data-slideshow-toggle]");
            if (!toggle || initializedSlideshows.has(element)) return;
            initializedSlideshows.add(element);
            var carousel = window.bootstrap.Carousel.getOrCreateInstance(element, {
                interval: 6000,
                ride: false,
                pause: false
            });
            var playing = !window.matchMedia("(prefers-reduced-motion: reduce)").matches;
            var render = function () {
                toggle.textContent = playing ? "Pause slideshow" : "Play slideshow";
                toggle.setAttribute("aria-pressed", String(!playing));
            };
            if (playing) carousel.cycle();
            render();
            toggle.addEventListener("click", function () {
                playing = !playing;
                playing ? carousel.cycle() : carousel.pause();
                render();
            });
        });
    }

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

    function initialize() {
        initializePage();
        initializePasswords();
        initializeUploads();
        initializeSortable();
    }

    window.addEventListener("load", initialize);
    document.addEventListener("htmx:afterSettle", function (event) {
        if (event.detail.elt.id === "page-shell") initialize();
    });
    document.addEventListener("htmx:historyRestore", initialize);
    document.addEventListener("load", function (event) {
        if (event.target.tagName === "SCRIPT" && window.Sortable) initializeSortable();
    }, true);
})();
