(function () {
    "use strict";

    function hexToRgb(hex) {
        var h = (hex || "").replace("#", "").trim();
        if (h.length === 3) h = h[0] + h[0] + h[1] + h[1] + h[2] + h[2];
        if (!/^[0-9a-fA-F]{6}$/.test(h)) return null;
        return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16)];
    }

    function luminance(rgb) {
        var vals = rgb.map(function (c) {
            var s = c / 255;
            return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
        });
        return 0.2126 * vals[0] + 0.7152 * vals[1] + 0.0722 * vals[2];
    }

    function contrastRatio(hexA, hexB) {
        var a = hexToRgb(hexA), b = hexToRgb(hexB);
        if (!a || !b) return 21;
        var l1 = luminance(a), l2 = luminance(b);
        return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
    }

    var TOKEN_KEYS = [
        "primary", "secondary", "tertiary", "neutral",
        "sunflower", "butter", "orange", "fuchsia",
        "ice", "cyan", "blush", "lavender",
        "wine", "midnight"
    ];

    function initThemeStudio() {
        var form = document.getElementById("theme-studio-form");
        if (!form || form.dataset.themeStudioBound) return;
        form.dataset.themeStudioBound = "true";

        var preview = document.getElementById("theme-live-preview");
        var trayStripes = document.getElementById("mock-tray-stripes");
        var contrastBadge = document.getElementById("theme-contrast-badge");
        var presetHidden = document.getElementById("theme-preset-name");
        var editingPaletteId = document.getElementById("theme-editing-palette-id");
        var paletteNameInput = document.getElementById("theme-palette-name-input");
        var savePaletteBtn = document.getElementById("btn-save-palette");
        var newPaletteBtn = document.getElementById("btn-new-palette");

        function getColors() {
            var map = {};
            form.querySelectorAll("[data-color-hex]").forEach(function (input) {
                map[input.dataset.colorHex] = input.value.trim();
            });
            return map;
        }

        function syncSavePaletteLabel() {
            if (!savePaletteBtn || !editingPaletteId) return;
            savePaletteBtn.textContent = editingPaletteId.value ? "Update & apply palette" : "Save & apply palette";
        }

        function applyPreview() {
            if (!preview) return;
            var colors = getColors();

            preview.querySelectorAll("[data-prev-bg]").forEach(function (el) {
                var val = colors[el.dataset.prevBg];
                if (val && hexToRgb(val)) el.style.backgroundColor = val;
            });
            preview.querySelectorAll("[data-prev-color]").forEach(function (el) {
                var val = colors[el.dataset.prevColor];
                if (val && hexToRgb(val)) el.style.color = val;
            });
            preview.querySelectorAll("[data-prev-border]").forEach(function (el) {
                var val = colors[el.dataset.prevBorder];
                if (val && hexToRgb(val)) el.style.borderColor = val;
            });

            if (trayStripes && hexToRgb(colors.fuchsia) && hexToRgb(colors.tertiary)) {
                trayStripes.style.backgroundColor = colors.fuchsia;
                trayStripes.style.backgroundImage =
                    "repeating-linear-gradient(118deg, " + colors.tertiary + " 0 8px, transparent 8px 20px)";
            }

            if (contrastBadge) {
                var bodyRatio = contrastRatio(colors.secondary, colors.neutral);
                var btnRatio = contrastRatio(colors.neutral, colors.primary);
                if (bodyRatio < 4.5 || btnRatio < 3.5) {
                    contrastBadge.className = "status-pill status-LowStock";
                    contrastBadge.textContent = "Low contrast (" + Math.min(bodyRatio, btnRatio).toFixed(1) + ":1)";
                } else {
                    contrastBadge.className = "status-pill status-Sent";
                    contrastBadge.textContent = "Contrast AA (" + bodyRatio.toFixed(1) + ":1)";
                }
            }
        }

        if (newPaletteBtn) {
            newPaletteBtn.addEventListener("click", function () {
                if (editingPaletteId) editingPaletteId.value = "";
                if (presetHidden) presetHidden.value = "custom";
                form.querySelectorAll(".preset-card").forEach(function (c) { c.classList.remove("is-active"); });
                if (paletteNameInput) {
                    paletteNameInput.value = "";
                    paletteNameInput.focus();
                }
                syncSavePaletteLabel();
            });
        }

        form.addEventListener("input", function (e) {
            if (e.target.matches("[data-color-picker]")) {
                var key = e.target.dataset.colorPicker;
                var hexInput = form.querySelector('[data-color-hex="' + key + '"]');
                if (hexInput) hexInput.value = e.target.value;
                if (presetHidden && !editingPaletteId.value) presetHidden.value = "custom";
                applyPreview();
            } else if (e.target.matches("[data-color-hex]")) {
                var k = e.target.dataset.colorHex;
                var picker = form.querySelector('[data-color-picker="' + k + '"]');
                if (picker && /^#[0-9a-fA-F]{6}$/.test(e.target.value.trim())) {
                    picker.value = e.target.value.trim();
                }
                if (presetHidden && !editingPaletteId.value) presetHidden.value = "custom";
                applyPreview();
            }
        });

        form.addEventListener("click", function (e) {
            var presetBtn = e.target.closest("[data-preset-key]");
            if (!presetBtn) return;
            TOKEN_KEYS.forEach(function (key) {
                var val = presetBtn.dataset[key];
                var hex = form.querySelector('[data-color-hex="' + key + '"]');
                var pick = form.querySelector('[data-color-picker="' + key + '"]');
                if (hex && val) hex.value = val;
                if (pick && val) pick.value = val;
            });
            if (presetHidden) presetHidden.value = presetBtn.dataset.presetKey;
            if (editingPaletteId) editingPaletteId.value = presetBtn.dataset.paletteId || "";
            if (paletteNameInput) paletteNameInput.value = presetBtn.dataset.paletteName || "";
            form.querySelectorAll(".preset-card").forEach(function (c) { c.classList.toggle("is-active", c === presetBtn); });
            syncSavePaletteLabel();
            applyPreview();
        });

        // Interactive Drag & Zoom Logo Croppers for exact ViewBox framing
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
                var coverScale = Math.max(w / iw, h / ih) * state.zoom;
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
                } else if (slotName === "favicon") {
                    var fav = document.getElementById("mock-favicon-img");
                    if (fav) fav.src = dataUrl;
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
                img.src = url;
            }

            if (canvas.dataset.currentUrl) {
                loadImageUrl(canvas.dataset.currentUrl, false);
            }

            function handleFile(file) {
                if (!file || !/^image\/(png|jpeg)$/.test(file.type)) return;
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
                if (submitter && form.requestSubmit) {
                    form.requestSubmit(submitter);
                } else {
                    form.submit();
                }
            });
        });

        syncSavePaletteLabel();
        applyPreview();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initThemeStudio);
    } else {
        initThemeStudio();
    }
    document.addEventListener("htmx:afterSettle", initThemeStudio);
})();
