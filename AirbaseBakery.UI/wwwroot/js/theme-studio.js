(function () {
    "use strict";

    function parse(hex) {
        let h = (hex || "").trim().replace("#", "");
        if (h.length === 3) h = h.replace(/./g, "$&$&");
        return /^[0-9a-f]{6}$/i.test(h) ? [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16)) : null;
    }

    function luminance(rgb) {
        const [r, g, b] = rgb.map((c) => {
            const s = c / 255;
            return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
        });
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    function readable(a, b) {
        const x = luminance(a), y = luminance(b);
        return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05) >= 4.5;
    }

    const mix = (color, into, amount) => color.map((c, i) => Math.round(c * amount + into[i] * (1 - amount)));
    const css = (rgb) => "rgb(" + rgb.join(",") + ")";

    /* The same rule the site follows (SitePalette.ReadableAccent), so the example shows the real result. */
    function readableAccent(ink, paper, accent) {
        for (let amount = 0; amount < 1; amount += 0.04) {
            const candidate = mix(ink, accent, amount);
            if ([paper, mix(candidate, paper, 0.11), mix(ink, paper, 0.05)].every((ground) => readable(candidate, ground))) {
                return candidate;
            }
        }
        return ink;
    }

    function initThemeStudio() {
        const form = document.getElementById("theme-studio-form");
        if (!form || form.dataset.themeStudioBound) return;
        form.dataset.themeStudioBound = "true";
        const preview = document.getElementById("theme-live-preview");
        const note = document.getElementById("theme-readability");
        const codeFor = (key) => form.querySelector(`[data-color-hex="${key}"]`);
        const pickerFor = (key) => form.querySelector(`[data-color-picker="${key}"]`);

        function showColors() {
            const [ink, paper, accent] = ["primary", "surface", "secondary"].map((key) => parse(codeFor(key).value));
            if (!ink || !paper || !accent) return;
            const shown = readableAccent(ink, paper, accent);
            preview.style.setProperty("--color-primary", css(ink));
            preview.style.setProperty("--color-surface", css(paper));
            preview.style.setProperty("--color-secondary", css(shown));
            const tooClose = !readable(ink, paper);
            note.classList.toggle("is-problem", tooClose);
            note.textContent = tooClose
                ? "The text and background are too close to read. Make one darker or the other lighter."
                : css(shown) !== css(accent)
                    ? "This accent is faint on the background, so the site darkens it slightly to keep words readable."
                    : "Everything is easy to read in these colors.";
        }

        form.addEventListener("input", (event) => {
            const {colorPicker, colorHex} = event.target.dataset;
            if (colorPicker) codeFor(colorPicker).value = event.target.value.toUpperCase();
            const typed = colorHex && parse(event.target.value);
            if (typed) pickerFor(colorHex).value = "#" + typed.map((c) => c.toString(16).padStart(2, "0")).join("");
            if (colorPicker || colorHex) showColors();
        });

        document.querySelectorAll("[data-load-palette]").forEach((button) => button.addEventListener("click", () => {
            for (const key of ["primary", "surface", "secondary"]) {
                codeFor(key).value = button.dataset[key].toUpperCase();
                pickerFor(key).value = button.dataset[key];
            }
            showColors();
            const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;
            form.scrollIntoView({behavior: calm ? "auto" : "smooth", block: "start"});
            codeFor("primary").focus({preventScroll: true});
        }));

        // Interactive Drag & Zoom Logo Croppers
        var slotControllers = [];
        form.querySelectorAll("[data-logo-slot]").forEach(function (slot) {
            var slotName = slot.dataset.logoSlot;
            var exportSize = Number(slot.dataset.exportSize || 512);
            var aspect = Number(slot.dataset.aspect || 1);
            var canvas = slot.querySelector("[data-slot-canvas]");
            var ctx = canvas && canvas.getContext("2d");
            var emptyHint = slot.querySelector("[data-slot-empty]");
            var dropzone = slot.querySelector("[data-slot-dropzone]");
            var fileInput = slot.querySelector("[data-slot-input]");
            var adjustBar = slot.querySelector("[data-slot-adjust]");
            var zoomSlider = slot.querySelector("[data-slot-zoom]");
            var rotateBtn = slot.querySelector("[data-slot-rotate]");
            var resetBtn = slot.querySelector("[data-slot-reset]");
            if (!canvas || !ctx || !fileInput) return;

            var state = { img: null, dirty: false, zoom: 1, rot: 0, panX: 0, panY: 0, dragging: false, lastX: 0, lastY: 0 };

            function drawTo(targetCanvas, targetCtx) {
                var w = targetCanvas.width, h = targetCanvas.height;
                targetCtx.clearRect(0, 0, w, h);
                if (!state.img) return;
                targetCtx.save();
                targetCtx.translate(w / 2 + state.panX * (w / canvas.width), h / 2 + state.panY * (h / canvas.height));
                targetCtx.rotate((state.rot * Math.PI) / 180);
                var rotated = Math.abs(state.rot % 180) === 90;
                var iw = rotated ? state.img.naturalHeight : state.img.naturalWidth;
                var ih = rotated ? state.img.naturalWidth : state.img.naturalHeight;
                // A wide logo starts out whole; the others fill their frame.
                var coverScale = (aspect > 1 ? Math.min : Math.max)(w / iw, h / ih) * state.zoom;
                targetCtx.drawImage(
                    state.img,
                    (-state.img.naturalWidth * coverScale) / 2,
                    (-state.img.naturalHeight * coverScale) / 2,
                    state.img.naturalWidth * coverScale,
                    state.img.naturalHeight * coverScale
                );
                targetCtx.restore();
            }

            function syncMockPreview() {
                if (!state.img) return;
                var dataUrl = canvas.toDataURL("image/png");
                if (slotName === "logo") {
                    var wrap = document.getElementById("mock-logo-wrap");
                    if (wrap) {
                        var img = wrap.querySelector("img");
                        if (!img) {
                            img = document.createElement("img");
                            img.id = "mock-logo-img";
                            wrap.replaceChildren(img);
                        }
                        img.src = dataUrl;
                    }
                }
            }

            function render() {
                drawTo(canvas, ctx);
                if (emptyHint) emptyHint.hidden = !!state.img;
                if (state.dirty) syncMockPreview();
            }

            function loadImageUrl(url, isNewUpload) {
                if (!url) return;
                var img = new Image();
                img.onload = function () {
                    state.img = img;
                    state.zoom = 1;
                    state.rot = 0;
                    state.panX = 0;
                    state.panY = 0;
                    state.dirty = isNewUpload;
                    if (zoomSlider) zoomSlider.value = "1";
                    if (adjustBar) adjustBar.hidden = !isNewUpload;
                    render();
                };
                img.onerror = function () {
                    if (!isNewUpload) return;
                    fileInput.value = "";
                    refuse();
                };
                img.src = url;
            }

            function refuse() {
                fileInput.setCustomValidity("That file isn't a photo the site can use. Choose a PNG or JPEG.");
                fileInput.reportValidity();
                fileInput.setCustomValidity("");
            }

            if (canvas.dataset.currentUrl) {
                loadImageUrl(canvas.dataset.currentUrl, false);
            }

            function handleFile(file) {
                if (!file) return;
                if (!/^image\/(png|jpeg)$/.test(file.type)) return refuse();
                loadImageUrl(URL.createObjectURL(file), true);
            }

            fileInput.addEventListener("change", function () {
                if (fileInput.files && fileInput.files[0]) handleFile(fileInput.files[0]);
            });

            if (dropzone) {
                ["dragenter", "dragover"].forEach(function (ev) {
                    dropzone.addEventListener(ev, function (e) { e.preventDefault(); dropzone.classList.add("is-dragover"); });
                });
                ["dragleave", "drop"].forEach(function (ev) {
                    dropzone.addEventListener(ev, function (e) { e.preventDefault(); dropzone.classList.remove("is-dragover"); });
                });
                dropzone.addEventListener("drop", function (e) {
                    var file = e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files[0];
                    if (file && window.DataTransfer) {
                        var dt = new DataTransfer();
                        dt.items.add(file);
                        fileInput.files = dt.files;
                        handleFile(file);
                    }
                });
            }

            if (zoomSlider) {
                zoomSlider.addEventListener("input", function () {
                    state.zoom = Number(zoomSlider.value) || 1;
                    render();
                });
            }
            if (rotateBtn) {
                rotateBtn.addEventListener("click", function () {
                    state.rot = (state.rot + 90) % 360;
                    render();
                });
            }
            if (resetBtn) {
                resetBtn.addEventListener("click", function () {
                    state.zoom = 1; state.rot = 0; state.panX = 0; state.panY = 0;
                    if (zoomSlider) zoomSlider.value = "1";
                    render();
                });
            }

            canvas.addEventListener("pointerdown", function (e) {
                if (!state.dirty) return;
                state.dragging = true;
                state.lastX = e.clientX;
                state.lastY = e.clientY;
                canvas.setPointerCapture(e.pointerId);
            });
            canvas.addEventListener("pointermove", function (e) {
                if (!state.dragging) return;
                var rect = canvas.getBoundingClientRect();
                state.panX += (e.clientX - state.lastX) * (canvas.width / rect.width);
                state.panY += (e.clientY - state.lastY) * (canvas.height / rect.height);
                state.lastX = e.clientX;
                state.lastY = e.clientY;
                render();
            });
            canvas.addEventListener("pointerup", function () { state.dragging = false; });

            slotControllers.push({
                isDirty: function () { return state.dirty && !!state.img; },
                exportCropped: function () {
                    return new Promise(function (resolve) {
                        if (!state.dirty || !state.img || !window.DataTransfer) {
                            resolve();
                            return;
                        }
                        var off = document.createElement("canvas");
                        off.width = exportSize;
                        off.height = Math.round(exportSize / aspect);
                        drawTo(off, off.getContext("2d"));
                        off.toBlob(function (blob) {
                            if (blob) {
                                var dt = new DataTransfer();
                                dt.items.add(new File([blob], slotName + "-cropped.png", { type: "image/png" }));
                                fileInput.files = dt.files;
                            }
                            resolve();
                        }, "image/png");
                    });
                }
            });
        });

        var submittingCropped = false;
        form.addEventListener("submit", function (e) {
            if (submittingCropped) return;
            var hasDirty = slotControllers.some(function (c) { return c.isDirty(); });
            if (!hasDirty) return;
            e.preventDefault();
            var submitter = e.submitter;
            Promise.all(slotControllers.map(function (c) { return c.exportCropped(); })).then(function () {
                submittingCropped = true;
                window.formNotSentYet(form);
                if (submitter && form.requestSubmit) {
                    form.requestSubmit(submitter);
                } else {
                    form.submit();
                }
            });
        });

        showColors();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initThemeStudio);
    } else {
        initThemeStudio();
    }
    document.addEventListener("htmx:afterSettle", initThemeStudio);
})();
