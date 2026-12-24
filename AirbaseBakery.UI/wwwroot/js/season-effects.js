/* Scatters the seasonal pieces from _SeasonEffect.cshtml and remembers the visitor's on/off choice.
   All movement is CSS (season-effects.css); this only moves a piece to a new spot each time it starts over. */
(() => {
    "use strict";

    const STORAGE_KEY = "season-effect";
    const layer = document.getElementById("season-effect");
    const toggle = document.getElementById("season-toggle");
    if (!layer || !toggle) return;

    const shapes = layer.querySelector("template").content.querySelectorAll(".season-piece");
    const narrow = window.matchMedia("(max-width: 700px)");
    const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
    const between = (low, high) => low + Math.random() * (high - low);

    // Storage can be blocked; the choice then lasts until the page is reloaded.
    let choice = null;
    try { choice = localStorage.getItem(STORAGE_KEY); } catch { /* keep the default */ }

    const isOn = () => choice ? choice === "on" : !reducedMotion.matches;

    /* Even columns with a little jitter, so a few pieces never bunch up. */
    function place(piece, index, count) {
        piece.style.setProperty("--x", `${((index + between(0.15, 0.85)) / count * 100).toFixed(1)}%`);
        piece.style.setProperty("--y", `${between(8, 80).toFixed(1)}%`);
    }

    function createPiece(index, count) {
        const piece = document.importNode(shapes[index % shapes.length], true);
        place(piece, index, count);
        // Starts each piece partway through, so the first view is already settled.
        piece.style.setProperty("--start", `-${between(0, 1).toFixed(3)}`);
        piece.style.setProperty("--pace", between(0.8, 1.25).toFixed(2));
        piece.style.setProperty("--scale", between(0.75, 1.2).toFixed(2));
        piece.addEventListener("animationiteration", event => {
            if (event.target === piece) place(piece, index, count);
        });
        return piece;
    }

    function render() {
        const on = isOn();
        const total = Number(layer.dataset.count);
        const count = narrow.matches ? Math.ceil(total / 2) : total;
        layer.querySelectorAll(":scope > .season-piece").forEach(piece => piece.remove());
        if (on) {
            layer.append(...Array.from({ length: count }, (_, index) => createPiece(index, count)));
        }

        const action = on ? "Turn off" : "Turn on";
        const label = `${action} ${toggle.dataset.effectName}`;
        toggle.classList.toggle("is-off", !on);
        toggle.setAttribute("aria-label", label);
        toggle.title = label;
        toggle.querySelector("[data-season-action]").textContent = action;
        toggle.hidden = false;
    }

    function pauseWhileHidden() {
        layer.classList.toggle("is-paused", document.hidden);
    }

    toggle.addEventListener("click", () => {
        choice = isOn() ? "off" : "on";
        try { localStorage.setItem(STORAGE_KEY, choice); } catch { /* applies to this page only */ }
        render();
    });
    window.addEventListener("storage", event => {
        if (event.key !== STORAGE_KEY) return;
        choice = event.newValue;
        render();
    });
    narrow.addEventListener("change", render);
    reducedMotion.addEventListener("change", render);
    document.addEventListener("visibilitychange", pauseWhileHidden);

    pauseWhileHidden();
    render();
})();
