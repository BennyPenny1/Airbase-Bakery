// Picks a color in a pop-up (_ColorPicker). The code box is the real field: a picked color goes into it and fires the
// events typing does. A script that changes the box itself fires "input" too, so the button shows the new color.
(function () {
    "use strict";

    /** [red, green, blue] from a code such as #1B2F4B or #123, or null. */
    window.readColor = function (code) {
        let digits = (code || "").trim().replace("#", "");
        if (digits.length === 3) digits = digits.replace(/./g, "$&$&");
        return /^[0-9a-f]{6}$/i.test(digits) ? [0, 2, 4].map((i) => parseInt(digits.slice(i, i + 2), 16)) : null;
    };

    const toCode = (rgb) => "#" + rgb.map((part) => part.toString(16).padStart(2, "0")).join("").toUpperCase();
    const limit = (value) => Math.min(100, Math.max(0, value));

    /* Hue from 0 to 360, saturation and brightness from 0 to 100. */
    function toHsv(rgb) {
        const [r, g, b] = rgb.map((part) => part / 255);
        const most = Math.max(r, g, b), spread = most - Math.min(r, g, b);
        let hue = 0;
        if (spread) hue = most === r ? (g - b) / spread : most === g ? 2 + (b - r) / spread : 4 + (r - g) / spread;
        return {hue: (hue * 60 + 360) % 360, saturation: most ? spread / most * 100 : 0, brightness: most * 100};
    }

    function toRgb({hue, saturation, brightness}) {
        return [5, 3, 1].map((n) => {
            const k = (n + hue / 60) % 6;
            return Math.round(brightness * 2.55 * (1 - saturation / 100 * Math.max(0, Math.min(k, 4 - k, 1))));
        });
    }

    function make(tag, className, props) {
        return Object.assign(document.createElement(tag), {className}, props);
    }

    function part(tag, text, element) {
        const box = make(tag, "color-picker__part form-label", {textContent: text});
        box.append(element);
        return box;
    }

    function pick(title, old, use) {
        let code = old;
        const color = toHsv(window.readColor(old));
        const content = make("div", "color-picker__tool");

        const square = make("div", "color-picker__square", {tabIndex: 0});
        square.setAttribute("role", "slider");
        square.setAttribute("aria-label", "Saturation and brightness. Use the arrow keys.");
        square.append(make("span", "color-picker__spot"));
        const hue = make("input", "form-range color-picker__hue", {type: "range", min: 0, max: 360});
        hue.setAttribute("aria-label", "Hue");
        const box = make("input", "form-control tabular-nums", {type: "text", maxLength: 7, autocomplete: "off", spellcheck: false});
        const before = make("span", "color-picker__sample");
        before.style.setProperty("--picked", old);
        const row = make("div", "color-picker__row");
        row.append(part("div", "Old", before), part("div", "New", make("span", "color-picker__sample")), part("label", "Code", box));
        content.append(square, hue, row);

        function show() {
            const saturation = Math.round(color.saturation), brightness = Math.round(color.brightness);
            content.style.setProperty("--picked", code);
            content.style.setProperty("--hue", color.hue);
            content.style.setProperty("--across", color.saturation + "%");
            content.style.setProperty("--down", 100 - color.brightness + "%");
            square.setAttribute("aria-valuenow", saturation);
            square.setAttribute("aria-valuetext", `Saturation ${saturation}%, brightness ${brightness}%`);
            hue.value = color.hue;
            if (document.activeElement !== box) box.value = code;
        }

        function change(parts) {
            Object.assign(color, parts);
            code = toCode(toRgb(color));
            show();
        }

        function follow(event) {
            const edge = square.getBoundingClientRect();
            change({
                saturation: limit((event.clientX - edge.left) / edge.width * 100),
                brightness: limit(100 - (event.clientY - edge.top) / edge.height * 100)
            });
        }

        square.addEventListener("pointerdown", (event) => {
            if (event.button) return;
            square.setPointerCapture(event.pointerId);
            follow(event);
        });
        square.addEventListener("pointermove", (event) => {
            if (square.hasPointerCapture(event.pointerId)) follow(event);
        });
        square.addEventListener("keydown", (event) => {
            const move = {ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, 1], ArrowDown: [0, -1]}[event.key];
            if (!move) return;
            event.preventDefault();
            const step = event.shiftKey ? 10 : 1;
            change({
                saturation: limit(color.saturation + move[0] * step),
                brightness: limit(color.brightness + move[1] * step)
            });
        });
        hue.addEventListener("input", () => change({hue: Number(hue.value)}));

        box.addEventListener("input", () => {
            const typed = window.readColor(box.value);
            if (!typed) return;
            code = toCode(typed);
            const next = toHsv(typed);
            // Greys have no hue and black no saturation, so those stay where they were.
            if (!next.saturation) next.hue = color.hue;
            if (!next.brightness) next.saturation = color.saturation;
            Object.assign(color, next);
            show();
        });
        box.addEventListener("blur", () => { box.value = code; });
        box.addEventListener("keydown", (event) => {
            if (event.key !== "Enter" || !window.readColor(box.value)) return;
            event.preventDefault();
            popup.close();
            use(code);
        });

        const popup = window.askBakery({
            title, content, cancel: "Cancel",
            actions: [{label: "Use this color", primary: true, run: () => use(code)}]
        });
        show();
        return popup;
    }

    function start(root) {
        if (root._colorPicker) return;
        root._colorPicker = true;
        const button = root.querySelector("button");
        const input = root.querySelector("input");

        input.addEventListener("input", () => {
            const typed = window.readColor(input.value);
            if (typed) button.style.setProperty("--picked", toCode(typed));
        });
        button.addEventListener("click", () => {
            const old = toCode(window.readColor(button.style.getPropertyValue("--picked")) || [255, 255, 255]);
            pick(root.dataset.label, old, (code) => {
                if (input.value.toUpperCase() === code) return;
                input.value = code;
                for (const name of ["input", "change"]) input.dispatchEvent(new Event(name, {bubbles: true}));
                // The site only counts what a person typed as unsaved, and this came from a script.
                if (input.form?.matches("[data-warn-unsaved]")) window.markUnsaved(input.form);
            }).addEventListener("close", () => button.focus()); // Safari doesn't focus a button that is clicked
        });
    }

    const startAll = () => document.querySelectorAll("[data-color-picker]").forEach(start);
    startAll();
    document.addEventListener("htmx:afterSettle", startAll);
})();
