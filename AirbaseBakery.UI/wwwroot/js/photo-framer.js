// Lets the owner frame a photo as soon as they choose one:
// <input type="file" data-frame="4/3">, plus data-frame-shape="circle" where the site shows it in a circle.
// The framed copy replaces the chosen file, so previews need nothing else. The full photo is sent along under the
// same name plus ".Full", so a saved photo can be framed again:
// <button data-adjust-photo="file name" data-adjust-place="bake" data-frame="4/3">, see PhotosController.
// A photo already on the site is framed for its new place too: <select data-frame-into="#the-file-input">.
(() => {
    const LONGEST_SIDE = 1600;
    const FULL_SIDE = 2400;
    const LEFT_OUT = Symbol("left out");
    const before = new WeakMap(); // what the page showed before a photo was chosen, for when it is left out after all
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

    function load(address) {
        return new Promise((resolve) => {
            const image = new Image();
            image.onload = () => resolve(image);
            image.onerror = () => resolve(null);
            image.src = address;
        });
    }

    function siteBackground() {
        return getComputedStyle(document.documentElement).getPropertyValue("--color-surface").trim();
    }

    function toFile(canvas, name) {
        // Not toBlob: it waits for the browser to be idle, which can take seconds on a busy page.
        const bytes = atob(canvas.toDataURL("image/jpeg", 0.92).split(",")[1]);
        return new File([Uint8Array.from(bytes, (byte) => byte.charCodeAt(0))],
            name.replace(/\.[^.]+$/, "") + ".jpg", {type: "image/jpeg"});
    }

    /** The whole photo, no larger than the site keeps. */
    function wholePhoto(file, image) {
        const scale = Math.min(1, FULL_SIDE / Math.max(image.naturalWidth, image.naturalHeight));
        const canvas = document.createElement("canvas");
        canvas.width = Math.round(image.naturalWidth * scale);
        canvas.height = Math.round(image.naturalHeight * scale);
        const context = canvas.getContext("2d");
        context.fillStyle = siteBackground();
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.imageSmoothingQuality = "high";
        context.drawImage(image, 0, 0, canvas.width, canvas.height);
        return toFile(canvas, file.name);
    }

    function shapeOf(element) {
        const [across, down] = element.dataset.frame.split("/").map(Number);
        return [across / (down || 1), element.dataset.frameShape === "circle"];
    }

    function fits(image, aspect) {
        return Math.abs(image.naturalWidth / image.naturalHeight / aspect - 1) < 0.02;
    }

    /**
     * Asks how to frame one photo, and gives back the framed file. Cancel gives back whenCancelled: LEFT_OUT for a new
     * photo, or what was there before for one that is only being adjusted.
     */
    function frame(file, image, [aspect, isCircle], count, whenCancelled) {
        const isNew = whenCancelled === LEFT_OUT;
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
                context.fillStyle = siteBackground();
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

            let result = whenCancelled;

            function render() {
                // Already the right shape and left alone: keep the file itself, which is sharper than a copy.
                if (isNew && fits(image, aspect) && view.zoom === 1 && !view.turn && !view.x && !view.y) {
                    result = file;
                    return;
                }

                // As sharp as the photo allows, without blowing it up.
                const perPixel = draw(canvas);
                const width = Math.min(canvas.width / perPixel, LONGEST_SIDE * Math.min(1, aspect));
                const output = document.createElement("canvas");
                output.width = Math.max(1, Math.round(width));
                output.height = Math.max(1, Math.round(width / aspect));
                draw(output);
                result = toFile(output, file.name);
            }

            function reset() {
                Object.assign(view, {zoom: 1, turn: 0, x: 0, y: 0});
                show();
            }

            const tools = make("div", "photo-framer__tools");
            tools.append(
                button("Rotate", "btn-outline-primary btn-sm", () => {
                    view.turn = (view.turn + 90) % 360;
                    view.x = view.y = 0;
                    show();
                }),
                button("Reset", "btn-outline-primary btn-sm", reset));
            const actions = make("div", "ask__actions");
            actions.append(
                button(isNew ? "Add photo" : "Save photo", "btn-primary", () => {
                    render();
                    dialog.close();
                }),
                button("Cancel", "btn-outline-primary", () => dialog.close()));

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

    function sendAlong(input, files) {
        const name = input.name + ".Full";
        let full = input.form?.elements.namedItem(name);
        if (!full) {
            full = make("input");
            Object.assign(full, {type: "file", name, multiple: true, hidden: true});
            input.after(full);
        }
        full.files = files;
    }

    /** Frames a photo that is already on the site, and saves it straight away. */
    async function adjustSaved(opener) {
        const {adjustPhoto: old, adjustPlace: place, adjustImage} = opener.dataset;
        const label = opener.textContent;
        opener.disabled = true;
        try {
            const image = await load(`/owner/photos/${old}/full`);
            if (!image) throw new Error("The photo couldn't be opened. Reload the page and try again.");
            const file = await frame({name: old}, image, shapeOf(opener), "", null);
            if (!file) return;

            opener.textContent = "Saving…";
            const body = new FormData();
            body.append("photo", old);
            body.append("place", place);
            body.append("file", file);
            body.append("__RequestVerificationToken", document.querySelector("[name=__RequestVerificationToken]").value);
            const response = await fetch("/owner/photos/adjust", {method: "POST", body});
            const answer = await response.json().catch(() => ({}));
            if (!response.ok) throw new Error(answer.error || "Reload the page and try again.");

            opener.dataset.adjustPhoto = answer.photo;
            const tile = opener.closest("li");
            // A photo that isn't saved with its bake yet is known to the form by its file name.
            tile?.querySelectorAll("input").forEach((input) => {
                if (input.value === old) input.value = answer.photo;
            });
            const shown = adjustImage ? document.querySelector(adjustImage) : tile.querySelector("img");
            shown.src = `/media/${answer.photo}?w=480`;
            shown.dispatchEvent(new CustomEvent("photo-adjusted"));
        } catch (error) {
            window.askBakery({title: "That didn't save", text: error.message, actions: [], cancel: "OK"});
        } finally {
            opener.textContent = label;
            opener.disabled = false;
            opener.focus();
        }
    }

    document.addEventListener("click", (event) => {
        const opener = event.target.closest("[data-adjust-photo]");
        if (opener) void adjustSaved(opener);
    });

    async function frameAll(input, isAgain) {
        const files = originals.get(input);
        const chosen = Array.from(input.files);
        const framed = new DataTransfer();
        const whole = new DataTransfer();
        const kept = [];
        for (const [index, file] of files.entries()) {
            const image = await load(URL.createObjectURL(file));
            const result = image
                ? await frame(file, image, shapeOf(input), files.length > 1 ? `Photo ${index + 1} of ${files.length}` : "", isAgain ? chosen[index] : LEFT_OUT)
                : file;
            if (result !== LEFT_OUT) {
                kept.push(file);
                framed.items.add(result);
                whole.items.add(image ? wholePhoto(file, image) : file);
            }

            if (image) URL.revokeObjectURL(image.src);
        }
        originals.set(input, kept);
        if (kept.length === 0) forget(input);
        input.files = framed.files;
        if (kept.length > 0) sendAlong(input, whole.files);
        input.dispatchEvent(new CustomEvent("change", {bubbles: true, detail: "framed"}));
        if (kept.length === 0) putBack(input);
    }

    /* A roll photo picked for another spot: opened as if it had just been uploaded, so it can be framed for that spot. */
    document.addEventListener("change", async (event) => {
        const pick = event.target;
        if (!pick.matches("select[data-frame-into]") || !pick.value) return;
        const chosen = pick.value;
        await frameInto(pick, chosen, pick.selectedOptions[0].textContent.trim(), () => pick.value === chosen, () => {
            pick.value = "";
            pick.dispatchEvent(new Event("change", {bubbles: true}));
        });
    });

    /* The same from a button: <button data-frame-from="file name" data-frame-into="#the-file-input">. */
    document.addEventListener("click", (event) => {
        const opener = event.target.closest("[data-frame-from]");
        if (opener) void frameInto(opener, opener.dataset.frameFrom, "Main photo", () => true, () => {});
    });

    async function frameInto(opener, photo, name, isStillWanted, giveUp) {
        const image = await load(`/owner/photos/${photo}/full`);
        if (!isStillWanted()) return;
        if (!image) {
            giveUp();
            window.askBakery({title: "That photo didn't open", text: "Reload the page and try again.", actions: [], cancel: "OK"});
            return;
        }

        const input = document.querySelector(opener.dataset.frameInto);
        const files = new DataTransfer();
        files.items.add(wholePhoto({name}, image));
        input.files = files.files;
        input.dispatchEvent(new CustomEvent("change", {bubbles: true, detail: "roll"}));
    }

    /* Says so when a photo saved before it could be framed isn't the shape its spot shows. */
    function checkShape(shown) {
        const opener = (shown.id && document.querySelector(`[data-adjust-image="#${shown.id}"]`)) ||
            shown.closest("li")?.querySelector("[data-adjust-photo]");
        if (!opener || !shown.naturalWidth) return;
        const note = opener.nextElementSibling?.matches(".photo-framer__cut") ? opener.nextElementSibling : null;
        if (fits(shown, shapeOf(opener)[0])) note?.remove();
        else if (!note) opener.after(make("p", "photo-framer__cut", "Its edges are cut off here."));
    }

    document.addEventListener("load", (event) => {
        if (event.target instanceof HTMLImageElement) checkShape(event.target);
    }, true);
    for (const shown of document.images) if (shown.complete) checkShape(shown);

    /** Forgets the photos chosen before; also needed when a page empties the file box itself ("photo-cleared"). */
    function forget(input) {
        (input.closest("[data-upload-picker]") || input).parentElement.querySelectorAll(".photo-framer__again").forEach((link) => link.remove());
        input.form?.elements.namedItem(input.name + ".Full")?.remove();
    }

    document.addEventListener("photo-cleared", (event) => {
        forget(event.target);
        before.delete(event.target);
    });

    /* <input data-puts-back="#preview, #chosen-photo">: what to put back when the photo is left out after all. */
    function remember(input) {
        if (!input.dataset.putsBack || before.has(input)) return;
        before.set(input, Array.from(document.querySelectorAll(input.dataset.putsBack), (element) =>
            ({element, src: element.getAttribute("src"), value: element.value, hidden: element.hidden, active: element.classList.contains("is-active")})));
    }

    function putBack(input) {
        for (const {element, src, value, hidden, active} of before.get(input) || []) {
            if (src !== null) element.setAttribute("src", src);
            else element.removeAttribute("src");
            if (element.matches("input")) element.value = value;
            element.hidden = hidden;
            element.classList.toggle("is-active", active);
        }
        before.delete(input);
        const saved = document.querySelector(`[data-adjust-input="#${input.id}"]`);
        if (saved) saved.hidden = false;
    }

    // Before the page's own scripts show the new photo.
    document.addEventListener("change", (event) => {
        if (event.target.matches("input[type=file][data-puts-back]") && event.detail !== "framed" && event.target.files.length > 0) remember(event.target);
    }, true);

    document.addEventListener("change", (event) => {
        const input = event.target;
        if (!input.matches("input[type=file][data-frame]") || event.detail === "framed") return;
        if (input.files.length === 0) putBack(input);
        const spot = input.closest("[data-upload-picker]") || input;
        forget(input);
        originals.set(input, Array.from(input.files));
        // A newly chosen photo has its own "Adjust photo".
        const saved = document.querySelector(`[data-adjust-input="#${input.id}"]`);
        if (saved) saved.hidden = input.files.length > 0;
        if (!Array.from(input.files).some((file) => /^image\/(png|jpeg)$/.test(file.type))) return;
        const photos = input.files.length > 1 ? "photos" : "photo";
        spot.after(
            button("Adjust " + photos, "btn-outline-secondary btn-quiet btn-sm mt-2 me-2 photo-framer__again", () => frameAll(input, true)),
            button("Remove " + photos, "btn-outline-danger btn-sm mt-2 photo-framer__again", () => {
                input.value = "";
                input.dispatchEvent(new CustomEvent("change", {bubbles: true}));
            }));
        void frameAll(input);
    });
})();
