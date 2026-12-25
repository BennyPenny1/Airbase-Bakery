// Lets the owner frame a photo as soon as they choose one:
// <input type="file" data-frame="4/3">, plus data-frame-shape="circle" where the site shows it in a circle.
// The framed copy replaces the chosen file, so forms and previews need nothing else.
(() => {
    const LONGEST_SIDE = 1600;
    const originals = new WeakMap(); // the untouched photos, for "Adjust photo"

    function make(tag, className, text) {
        const element = document.createElement(tag);
        if (className) element.className = className;
        if (text) element.textContent = text;
        return element;
    }

    function button(label, className, run) {
        const element = make("button", "btn " + className, label);
        element.type = "button";
        element.addEventListener("click", run);
        return element;
    }

    function load(file) {
        return new Promise((resolve) => {
            const image = new Image();
            image.onload = () => resolve(image);
            image.onerror = () => resolve(null);
            image.src = URL.createObjectURL(file);
        });
    }

    /** Asks how to frame one photo. Gives back the framed file, or the one already chosen if they skip it. */
    function frame(file, chosen, image, aspect, isCircle, count) {
        return new Promise((resolve) => {
            const view = {zoom: 1, turn: 0, x: 0, y: 0}; // x and y: how far it's moved, as a share of the frame's width
            const dialog = make("dialog", "ask photo-framer");
            const title = make("h2", "ask__title", "Frame your photo");
            title.id = "photo-framer-title";
            dialog.setAttribute("aria-labelledby", title.id);
            const hint = make("p", "ask__text", (count ? count + ". " : "") + "Drag to move it. Zoom or rotate if you need to.");

            const canvas = make("canvas", "photo-framer__canvas" + (isCircle ? " is-circle" : ""));
            canvas.width = aspect >= 1 ? 960 : Math.round(960 * aspect);
            canvas.height = Math.round(canvas.width / aspect);
            canvas.style.aspectRatio = String(aspect);
            canvas.style.setProperty("--frame-aspect", String(aspect));
            canvas.tabIndex = 0;
            canvas.setAttribute("role", "img");
            canvas.setAttribute("aria-label", "Your photo in its frame. Use the arrow keys to move it.");

            const zoomRow = make("label", "photo-framer__zoom");
            const zoom = make("input", "form-range");
            Object.assign(zoom, {type: "range", min: "1", max: "3", step: "0.05", value: "1"});
            const amount = make("output", "tabular-nums", "100%");
            zoomRow.append(make("span", "", "Zoom"), zoom, amount);

            function draw(target) {
                const turned = view.turn % 180 !== 0;
                const width = turned ? image.naturalHeight : image.naturalWidth;
                const height = turned ? image.naturalWidth : image.naturalHeight;
                const scale = Math.max(target.width / width, target.height / height) * view.zoom;
                // The photo always covers the whole frame.
                const spareX = Math.max(0, (width * scale - target.width) / 2) / target.width;
                const spareY = Math.max(0, (height * scale - target.height) / 2) / target.width;
                view.x = Math.min(spareX, Math.max(-spareX, view.x));
                view.y = Math.min(spareY, Math.max(-spareY, view.y));

                const context = target.getContext("2d");
                context.setTransform(1, 0, 0, 1, 0, 0);
                // See-through parts of a PNG get the site's background.
                context.fillStyle = getComputedStyle(document.documentElement).getPropertyValue("--color-surface").trim();
                context.fillRect(0, 0, target.width, target.height);
                context.translate(target.width / 2 + view.x * target.width, target.height / 2 + view.y * target.width);
                context.rotate(view.turn * Math.PI / 180);
                context.scale(scale, scale);
                context.imageSmoothingQuality = "high";
                context.drawImage(image, -image.naturalWidth / 2, -image.naturalHeight / 2);
                return scale;
            }

            function show() {
                draw(canvas);
                zoom.value = String(view.zoom);
                amount.textContent = Math.round(view.zoom * 100) + "%";
            }

            zoom.addEventListener("input", () => {
                view.zoom = Number(zoom.value);
                show();
            });

            let last = null;
            canvas.addEventListener("pointerdown", (event) => {
                last = event;
                canvas.setPointerCapture(event.pointerId);
            });
            canvas.addEventListener("pointermove", (event) => {
                if (!last) return;
                const shown = canvas.getBoundingClientRect().width;
                view.x += (event.clientX - last.clientX) / shown;
                view.y += (event.clientY - last.clientY) / shown;
                last = event;
                show();
            });
            for (const end of ["pointerup", "pointercancel"]) canvas.addEventListener(end, () => last = null);
            canvas.addEventListener("keydown", (event) => {
                const move = {ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1]}[event.key];
                if (!move) return;
                event.preventDefault();
                view.x += move[0] * 0.02;
                view.y += move[1] * 0.02;
                show();
            });

            let result = chosen;

            function use() {
                // As sharp as the photo allows, without blowing it up.
                const perPixel = draw(canvas);
                const width = Math.min(canvas.width / perPixel, LONGEST_SIDE * Math.min(1, aspect));
                const output = document.createElement("canvas");
                output.width = Math.max(1, Math.round(width));
                output.height = Math.max(1, Math.round(width / aspect));
                draw(output);
                // Not toBlob: it waits for the browser to be idle, which can take seconds on a busy page.
                const bytes = atob(output.toDataURL("image/jpeg", 0.92).split(",")[1]);
                result = new File([Uint8Array.from(bytes, (byte) => byte.charCodeAt(0))],
                    file.name.replace(/\.[^.]+$/, "") + ".jpg", {type: "image/jpeg"});
                dialog.close();
            }

            const tools = make("div", "photo-framer__tools");
            tools.append(
                button("Rotate", "btn-outline-primary btn-sm", () => {
                    view.turn = (view.turn + 90) % 360;
                    view.x = view.y = 0;
                    show();
                }),
                button("Reset", "btn-outline-primary btn-sm", () => {
                    Object.assign(view, {zoom: 1, turn: 0, x: 0, y: 0});
                    show();
                }));
            const actions = make("div", "ask__actions");
            actions.append(
                button("Use this photo", "btn-primary", use),
                button("Skip", "btn-outline-primary", () => dialog.close()));

            dialog.append(title, hint, canvas, zoomRow, tools, actions);
            dialog.addEventListener("close", () => {
                dialog.remove();
                resolve(result);
            });
            document.body.append(dialog);
            show();
            dialog.showModal();
        });
    }

    async function frameAll(input) {
        const files = originals.get(input);
        const chosen = Array.from(input.files);
        const [across, down] = input.dataset.frame.split("/").map(Number);
        const framed = new DataTransfer();
        for (const [index, file] of files.entries()) {
            const image = await load(file);
            framed.items.add(image
                ? await frame(file, chosen[index], image, across / (down || 1), input.dataset.frameShape === "circle", files.length > 1 ? `Photo ${index + 1} of ${files.length}` : "")
                : file);
            if (image) URL.revokeObjectURL(image.src);
        }
        input.files = framed.files;
        input.dispatchEvent(new CustomEvent("change", {bubbles: true, detail: "framed"}));
    }

    document.addEventListener("change", (event) => {
        const input = event.target;
        if (!input.matches("input[type=file][data-frame]") || event.detail === "framed") return;
        const spot = input.closest("[data-upload-picker]") || input;
        if (spot.nextElementSibling?.matches(".photo-framer__again")) spot.nextElementSibling.remove();
        originals.set(input, Array.from(input.files));
        if (input.files.length === 0) return;
        spot.after(button("Adjust photo" + (input.files.length > 1 ? "s" : ""), "btn-link btn-sm px-0 photo-framer__again", () => frameAll(input)));
        void frameAll(input);
    });
})();
