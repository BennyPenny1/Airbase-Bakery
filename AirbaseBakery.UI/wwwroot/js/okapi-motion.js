// Okapi Bakehouse progressive motion helpers — zero external dependencies, HTMX-safe, reduced-motion compliant.
(function () {
    "use strict";

    var boundGlobal = false;

    function initOkapiMotion() {
        var prefersMotion = window.matchMedia && window.matchMedia("(prefers-reduced-motion: no-preference)").matches;

        // 1. Mobile popover menu auto-close when navigating
        if (!boundGlobal) {
            boundGlobal = true;
            document.addEventListener("click", function (event) {
                var link = event.target.closest && event.target.closest("a[href]");
                if (!link) return;
                var openPopover = link.closest && link.closest(":popover-open");
                if (openPopover && typeof openPopover.hidePopover === "function") {
                    openPopover.hidePopover();
                }
            });
        }

        // 2. Auto-hide floating navbar on scroll down, reveal on scroll up / focus
        var bar = document.getElementById("navigation");
        if (bar && !bar.dataset.okBarBound) {
            bar.dataset.okBarBound = "true";
            var after = parseFloat(bar.getAttribute("data-8b-bar-after") || "120") || 120;
            var lastY = window.scrollY;
            var travel = 0;
            var frame = 0;

            var syncBarHeight = function () {
                document.documentElement.style.setProperty("--navigation-h", bar.offsetHeight + "px");
            };
            syncBarHeight();
            window.addEventListener("resize", syncBarHeight, { passive: true });

            var updateBar = function () {
                frame = 0;
                var y = window.scrollY;
                var dy = y - lastY;
                lastY = y;
                if (y <= after || document.querySelector(":popover-open") || document.querySelector(".dropdown-menu.show")) {
                    bar.removeAttribute("data-8b-hidden");
                    travel = 0;
                    return;
                }
                if (Math.sign(dy) !== Math.sign(travel)) travel = 0;
                travel += dy;
                if (travel > 12) bar.setAttribute("data-8b-hidden", "");
                else if (travel < -12) bar.removeAttribute("data-8b-hidden");
            };

            window.addEventListener("scroll", function () {
                if (!frame) frame = requestAnimationFrame(updateBar);
            }, { passive: true });
            bar.addEventListener("focusin", function () {
                bar.removeAttribute("data-8b-hidden");
            });
        }

        // 3. Duplicate review ribbon rows once for seamless CSS marquee loop
        if (prefersMotion) {
            document.querySelectorAll("[data-8b-copies]").forEach(function (el) {
                if (el.dataset.okCopied) return;
                el.dataset.okCopied = "true";
                var copy = el.cloneNode(true);
                copy.removeAttribute("data-8b-copies");
                copy.setAttribute("aria-hidden", "true");
                copy.setAttribute("inert", "");
                copy.classList.add("is-copy");
                el.after(copy);
            });
        }

        // 4. Lightweight scroll-reveal for [data-8b-motion] notes & bursts
        var motionEls = document.querySelectorAll("[data-8b-motion]");
        if (motionEls.length > 0) {
            if (!prefersMotion || !("IntersectionObserver" in window)) {
                motionEls.forEach(function (el) { el.classList.add("is-in"); });
            } else {
                var observer = new IntersectionObserver(function (entries) {
                    entries.forEach(function (entry) {
                        if (entry.isIntersecting) {
                            entry.target.classList.add("is-in");
                            observer.unobserve(entry.target);
                        }
                    });
                }, { rootMargin: "0px 0px -8% 0px", threshold: 0.05 });

                motionEls.forEach(function (el) {
                    if (!el.classList.contains("is-in")) observer.observe(el);
                });
            }
        }
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initOkapiMotion, { once: true });
    } else {
        initOkapiMotion();
    }
    document.addEventListener("htmx:afterSettle", initOkapiMotion);
})();
