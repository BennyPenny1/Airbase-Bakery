// Airbase Bakery: small progressive enhancements. Every page works without JavaScript.
(function () {
    "use strict";

    // Quantity steppers: <div data-qty><button data-step="-1"> <input type="number"> <button data-step="1"></div>
    document.addEventListener("click", function (event) {
        var button = event.target.closest("[data-qty] [data-step]");
        if (!button) return;
        var input = button.parentElement.querySelector("input[type=number]");
        var min = Number(input.min || 0), max = Number(input.max || 100);
        var next = Math.min(max, Math.max(min, (Number(input.value) || 0) + Number(button.dataset.step)));
        input.value = next;
        input.dispatchEvent(new Event("change", { bubbles: true }));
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

    // Homepage slideshow: auto-advance only when the visitor has not asked for reduced motion; pause toggle.
    document.querySelectorAll("[data-slideshow]").forEach(function (element) {
        if (!window.bootstrap) return;
        var reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        var carousel = bootstrap.Carousel.getOrCreateInstance(element, { interval: 6000, ride: reduce ? false : "carousel", pause: "hover" });
        var toggle = element.querySelector("[data-slideshow-toggle]");
        if (!toggle) return;
        var playing = !reduce;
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
})();
