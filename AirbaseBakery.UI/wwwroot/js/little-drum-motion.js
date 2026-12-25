/* Airbase Bakery — Little Drum progressive motion & the homepage lineup picture */
(function () {
    "use strict";

    var reducedMotion = function () {
        return window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    };

    var motionObserver = null;
    var lineup = null;
    var scrollTimelines = !!(window.CSS && CSS.supports && CSS.supports("animation-timeline: view()"));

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

    /* The homepage lineup. The browser itself holds the picture at the middle of the screen (position: sticky);
       this only works out which row that middle line is crossing, always from where the rows are right now, so
       the answer is the same scrolling down, up, jumping or coming back. The mouse and the keyboard play no part. */
    function initLineup() {
        var list = document.querySelector("#beans .beans__list");
        var frame = document.querySelector("#beans .beans__frame");
        if (lineup && lineup.list === list) return;
        if (lineup) lineup.stop.abort();
        lineup = null;
        if (!list || !frame) return;

        lineup = {
            list: list,
            frame: frame,
            turn: frame.querySelector(".beans__turn"),
            rows: Array.from(list.querySelectorAll(".beans__row")),
            shots: Array.from(frame.querySelectorAll(".beans__shot")),
            current: -1,
            stop: new AbortController()
        };
        var signal = lineup.stop.signal;
        var frameRequest = 0;
        var queue = function () {
            if (!frameRequest) {
                frameRequest = requestAnimationFrame(function () {
                    frameRequest = 0;
                    if (!signal.aborted) updateLineup();
                });
            }
        };
        window.addEventListener("scroll", queue, { passive: true, signal: signal });
        window.addEventListener("resize", queue, { passive: true, signal: signal });
        window.addEventListener("pageshow", queue, { signal: signal });
        if (typeof ResizeObserver === "function") {
            var sizes = new ResizeObserver(queue);
            sizes.observe(list);
            signal.addEventListener("abort", function () { sizes.disconnect(); });
        }
        loadShotsEarly(frame, signal);
        updateLineup();
    }

    function updateLineup() {
        // The line runs through the center of the picture's resting place, so the two can never disagree.
        var stick = parseFloat(getComputedStyle(lineup.frame).top) || 0;
        var size = lineup.frame.getBoundingClientRect().height;
        var line = stick + size / 2;
        var last = lineup.rows.length - 1;
        var current = 0;
        while (current < last && lineup.rows[current].getBoundingClientRect().bottom <= line) current++;

        if (current !== lineup.current) {
            lineup.current = current;
            lineup.rows.forEach(function (row, i) { row.classList.toggle("is-active", i === current); });
            // Shots are stacked in order. Opening everything up to the current one leaves it on top.
            lineup.shots.forEach(function (shot, i) { shot.classList.toggle("is-open", i <= current); });
        }

        // Browsers without scroll-driven animations get the same turn from here (see motion.css).
        if (!scrollTimelines && lineup.turn && last > 0 && !reducedMotion()) {
            var box = lineup.list.getBoundingClientRect();
            var margin = parseFloat(getComputedStyle(lineup.frame).marginTop) || 0;
            var travel = box.height - size - 2 * margin;
            var rolled = travel > 0 ? Math.min(1, Math.max(0, (stick - margin - box.top) / travel)) : 0;
            lineup.turn.style.rotate = rolled * 360 + "deg";
        }
    }

    // Fetches and decodes every photo while the section is still a screen or two away, so none opens onto a blank.
    function loadShotsEarly(frame, signal) {
        var load = function () {
            frame.querySelectorAll("img").forEach(function (img) {
                img.loading = "eager";
                if (img.decode) img.decode().catch(function () { });
            });
        };
        if (typeof IntersectionObserver !== "function") {
            load();
            return;
        }
        var near = new IntersectionObserver(function (entries) {
            if (entries.some(function (entry) { return entry.isIntersecting; })) {
                near.disconnect();
                load();
            }
        }, { rootMargin: "200% 0px" });
        near.observe(frame);
        signal.addEventListener("abort", function () { near.disconnect(); });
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
        initLineup();
        initPopoverClose();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", boot, { once: true });
    } else {
        boot();
    }

    document.addEventListener("htmx:afterSettle", boot);
})();
