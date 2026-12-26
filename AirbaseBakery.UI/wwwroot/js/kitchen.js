// Kitchen mode: shows one recipe at a time, remembers what is ticked, and keeps the screen on.
// planner.js remembers which recipes are made, so the planner shows the same.
(function () {
    "use strict";

    var lock = null;
    var asking = false;

    function init() {
        var root = document.querySelector("[data-kitchen]");
        keepAwake();
        if (!root || root._kitchen) return;
        root._kitchen = true;
        rememberTicks(root);
        showOneAtATime(root);
    }

    function rememberTicks(root) {
        var key = "airbase-kitchen-" + root.dataset.pickupDate;
        var ticked = new Set();
        try {
            var saved = JSON.parse(localStorage.getItem(key));
            if (Array.isArray(saved)) ticked = new Set(saved);
        } catch (_) { /* nothing remembered */ }

        root.querySelectorAll("[data-kitchen-check]").forEach(function (box) {
            var name = box.dataset.kitchenCheck;
            box.checked = ticked.has(name);
            box.addEventListener("change", function () {
                if (box.checked) ticked.add(name);
                else ticked.delete(name);
                save();
            });
        });

        // Making the same thing again starts with nothing ticked.
        root.querySelectorAll("[data-kitchen-ticket]").forEach(function (ticket) {
            var button = ticket.querySelector("[data-kitchen-uncheck]");
            var boxes = Array.from(ticket.querySelectorAll("[data-kitchen-check]"));
            function update() { button.hidden = !boxes.some(function (box) { return box.checked; }); }
            ticket.addEventListener("change", update);
            button.addEventListener("click", function () {
                boxes.forEach(function (box) {
                    box.checked = false;
                    ticked.delete(box.dataset.kitchenCheck);
                });
                save();
                update();
                ticket.querySelector("h2").focus({ preventScroll: true });
            });
            update();
        });

        function save() {
            try {
                localStorage.setItem(key, JSON.stringify(Array.from(ticked)));
            } catch (_) { /* private mode: only until the page closes */ }
        }
    }

    function showOneAtATime(root) {
        var tickets = Array.from(root.querySelectorAll("[data-kitchen-ticket]"));
        var bar = root.querySelector("[data-kitchen-bar]");
        var back = root.querySelector("[data-kitchen-back]");
        var next = root.querySelector("[data-kitchen-next]");
        var at = Math.max(0, tickets.findIndex(function (t) { return t.id === root.dataset.at; }));

        function show(index) {
            at = index;
            tickets.forEach(function (ticket, i) { ticket.hidden = i !== at; });
            back.disabled = at === 0;
            next.disabled = at === tickets.length - 1;
            root.querySelector("[data-kitchen-place]").textContent = (at + 1) + " of " + tickets.length;
        }

        function go(index) {
            show(index);
            // Reloading the page opens the same recipe.
            var url = new URL(location.href);
            url.searchParams.set("at", tickets[at].id);
            history.replaceState(history.state, "", url);
            window.scrollTo(0, 0);
            tickets[at].querySelector("h2").focus({ preventScroll: true });
        }

        back.addEventListener("click", function () { go(at - 1); });
        next.addEventListener("click", function () { go(at + 1); });
        bar.hidden = tickets.length < 2;
        show(at);
    }

    // The browser lets go of the screen whenever the page is out of sight, so it is asked again after.
    async function keepAwake() {
        var isOpen = document.querySelector("[data-kitchen]") !== null;
        if (!isOpen) {
            if (lock) lock.release();
            lock = null;
            return;
        }

        if (asking || !navigator.wakeLock || document.visibilityState !== "visible") return;
        asking = true;
        try {
            if (!lock || lock.released) lock = await navigator.wakeLock.request("screen");
        } catch (_) {
            lock = null; // low battery, or not allowed
        }

        asking = false;
        var text = document.querySelector("[data-kitchen-awake]");
        if (text) text.hidden = !lock;
        else if (lock) keepAwake();
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", init);
    else init();
    document.addEventListener("htmx:afterSettle", init);
    document.addEventListener("htmx:historyRestore", init);
    document.addEventListener("visibilitychange", keepAwake);
})();
