/* Airbase Bakery — Little Drum progressive motion & dynamic tray photo switcher */
(function () {
    "use strict";

    var reducedMotion = function () {
        return window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    };

    var motionObserver = null;
    var rollObserver = null;

    function initReveals() {
        var targets = document.querySelectorAll("[data-8b-motion]");
        if (!targets.length) return;

        if (reducedMotion() || typeof IntersectionObserver !== "function") {
            targets.forEach(function (el) { el.classList.add("is-in"); });
            return;
        }

        if (motionObserver) motionObserver.disconnect();
        motionObserver = new IntersectionObserver(function (entries) {
            entries.forEach(function (entry) {
                if (entry.isIntersecting) {
                    entry.target.classList.add("is-in");
                    motionObserver.unobserve(entry.target);
                }
            });
        }, { rootMargin: "0px 0px -8% 0px", threshold: 0.05 });

        targets.forEach(function (el) {
            var rect = el.getBoundingClientRect();
            if (rect.top < window.innerHeight * 0.92) {
                el.classList.add("is-in");
            } else {
                motionObserver.observe(el);
            }
        });
    }

    function initDynamicTray() {
        var section = document.getElementById("beans");
        if (!section) return;

        var rows = section.querySelectorAll(".beans__row[data-roll-index]");
        var shots = section.querySelectorAll(".beans__shot[data-roll-shot]");
        if (!rows.length || !shots.length) return;

        function activate(index) {
            var idx = String(index);
            rows.forEach(function (row) {
                row.classList.toggle("is-active", row.getAttribute("data-roll-index") === idx);
            });
            shots.forEach(function (shot) {
                shot.classList.toggle("is-active", shot.getAttribute("data-roll-shot") === idx);
            });
        }

        // Default to first roll active
        if (!section.querySelector(".beans__row.is-active")) {
            activate(rows[0].getAttribute("data-roll-index"));
        }

        rows.forEach(function (row) {
            if (row.dataset.rollBound === "true") return;
            row.dataset.rollBound = "true";
            var idx = row.getAttribute("data-roll-index");
            row.addEventListener("mouseenter", function () { activate(idx); });
            row.addEventListener("focusin", function () { activate(idx); });
        });

        if (typeof IntersectionObserver !== "function") return;
        if (rollObserver) rollObserver.disconnect();
        rollObserver = new IntersectionObserver(function (entries) {
            var best = null;
            entries.forEach(function (entry) {
                if (entry.isIntersecting) {
                    if (!best || entry.intersectionRatio > best.intersectionRatio) {
                        best = entry;
                    }
                }
            });
            if (best) {
                activate(best.target.getAttribute("data-roll-index"));
            }
        }, {
            rootMargin: "-30% 0px -30% 0px",
            threshold: [0.15, 0.4, 0.65]
        });

        rows.forEach(function (row) { rollObserver.observe(row); });
    }

    function initPopoverClose() {
        if (document.documentElement.dataset.ldPopoverBound === "true") return;
        document.documentElement.dataset.ldPopoverBound = "true";
        document.addEventListener("click", function (event) {
            var link = event.target.closest && event.target.closest("a[href]");
            if (!link) return;
            var open = link.closest(":popover-open");
            if (open && typeof open.hidePopover === "function") {
                open.hidePopover();
            }
        });
    }

    function boot() {
        initReveals();
        initDynamicTray();
        initPopoverClose();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", boot, { once: true });
    } else {
        boot();
    }

    document.addEventListener("htmx:afterSettle", boot);
})();
