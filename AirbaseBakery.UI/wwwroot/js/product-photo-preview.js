(() => {
    const input = document.querySelector('[data-photo-preview-input]');
    const panel = document.getElementById('photo-preview-panel');
    const canvas = document.getElementById('photo-preview-canvas');
    const zoomInput = document.getElementById('photo-preview-zoom');
    const zoomValue = document.getElementById('photo-preview-zoom-value');
    const rotateBtn = document.getElementById('photo-preview-rotate');
    const resetBtn = document.getElementById('photo-preview-reset');
    const thumbsContainer = document.getElementById('photo-preview-thumbs');
    const fileLabel = document.getElementById('photo-preview-filename');

    if (!input || !panel || !canvas || !zoomInput) {
        return;
    }

    const form = input.closest('form');
    const ctx = canvas.getContext('2d');
    const OUTPUT_WIDTH = 1200;
    const OUTPUT_HEIGHT = 900;

    /** @type {Array<{file: File, img: HTMLImageElement, url: string, zoom: number, offsetX: number, offsetY: number, rotation: number}>} */
    let items = [];
    let activeIndex = 0;
    let isDragging = false;
    let dragStartX = 0;
    let dragStartY = 0;
    let startOffsetX = 0;
    let startOffsetY = 0;
    let isProcessingSubmit = false;

    const clearItems = () => {
        for (const item of items) {
            URL.revokeObjectURL(item.url);
        }
        items = [];
        activeIndex = 0;
        if (thumbsContainer) {
            thumbsContainer.innerHTML = '';
            thumbsContainer.hidden = true;
        }
        panel.hidden = true;
    };

    const getRotatedDimensions = item => {
        const swapped = item.rotation % 180 !== 0;
        return {
            width: swapped ? item.img.naturalHeight : item.img.naturalWidth,
            height: swapped ? item.img.naturalWidth : item.img.naturalHeight
        };
    };

    const clampOffsets = (item, targetWidth, targetHeight) => {
        const dims = getRotatedDimensions(item);
        const baseScale = Math.max(targetWidth / dims.width, targetHeight / dims.height);
        const drawWidth = dims.width * baseScale * item.zoom;
        const drawHeight = dims.height * baseScale * item.zoom;
        const maxX = Math.max(0, (drawWidth - targetWidth) / 2);
        const maxY = Math.max(0, (drawHeight - targetHeight) / 2);
        item.offsetX = Math.min(maxX, Math.max(-maxX, item.offsetX));
        item.offsetY = Math.min(maxY, Math.max(-maxY, item.offsetY));
    };

    const drawItemToContext = (targetCtx, item, width, height) => {
        clampOffsets(item, width, height);
        const dims = getRotatedDimensions(item);
        const baseScale = Math.max(width / dims.width, height / dims.height);
        const scale = baseScale * item.zoom;

        targetCtx.clearRect(0, 0, width, height);
        targetCtx.fillStyle = getComputedStyle(document.documentElement).getPropertyValue('--color-surface').trim() || 'Canvas';
        targetCtx.fillRect(0, 0, width, height);

        targetCtx.save();
        targetCtx.translate(width / 2 + item.offsetX, height / 2 + item.offsetY);
        targetCtx.rotate((item.rotation * Math.PI) / 180);
        targetCtx.scale(scale, scale);
        targetCtx.drawImage(item.img, -item.img.naturalWidth / 2, -item.img.naturalHeight / 2);
        targetCtx.restore();
    };

    const renderActive = () => {
        const item = items[activeIndex];
        if (!item) {
            return;
        }

        drawItemToContext(ctx, item, canvas.width, canvas.height);
        zoomInput.value = String(item.zoom);
        if (zoomValue) {
            zoomValue.textContent = `${Math.round(item.zoom * 100)}%`;
        }
        if (fileLabel) {
            fileLabel.textContent = items.length > 1
                ? `${item.file.name} (${activeIndex + 1} of ${items.length})`
                : item.file.name;
        }

        if (thumbsContainer) {
            thumbsContainer.querySelectorAll('button').forEach((btn, idx) => {
                btn.classList.toggle('active', idx === activeIndex);
                btn.setAttribute('aria-pressed', String(idx === activeIndex));
            });
        }
    };

    const renderThumbs = () => {
        if (!thumbsContainer) {
            return;
        }
        thumbsContainer.innerHTML = '';
        if (items.length <= 1) {
            thumbsContainer.hidden = true;
            return;
        }

        items.forEach((item, idx) => {
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'photo-preview-thumb';
            btn.setAttribute('aria-label', `Preview ${item.file.name}`);
            const img = document.createElement('img');
            img.src = item.url;
            img.alt = '';
            btn.appendChild(img);
            btn.addEventListener('click', () => {
                activeIndex = idx;
                renderActive();
            });
            thumbsContainer.appendChild(btn);
        });
        thumbsContainer.hidden = false;
    };

    const loadFile = file => new Promise(resolve => {
        const url = URL.createObjectURL(file);
        const img = new Image();
        img.onload = () => resolve({
            file,
            img,
            url,
            zoom: 1,
            offsetX: 0,
            offsetY: 0,
            rotation: 0
        });
        img.onerror = () => {
            URL.revokeObjectURL(url);
            resolve(null);
        };
        img.src = url;
    });

    input.addEventListener('change', async () => {
        clearItems();
        const files = Array.from(input.files || []).filter(f => f.type === 'image/png' || f.type === 'image/jpeg');
        if (files.length === 0) {
            return;
        }

        const loaded = (await Promise.all(files.map(loadFile))).filter(Boolean);
        if (loaded.length === 0) {
            return;
        }

        items = loaded;
        activeIndex = 0;
        panel.hidden = false;
        renderThumbs();
        renderActive();
    });

    zoomInput.addEventListener('input', () => {
        const item = items[activeIndex];
        if (!item) {
            return;
        }
        item.zoom = Number(zoomInput.value) || 1;
        renderActive();
    });

    rotateBtn?.addEventListener('click', () => {
        const item = items[activeIndex];
        if (!item) {
            return;
        }
        item.rotation = (item.rotation + 90) % 360;
        item.offsetX = 0;
        item.offsetY = 0;
        renderActive();
    });

    resetBtn?.addEventListener('click', () => {
        const item = items[activeIndex];
        if (!item) {
            return;
        }
        item.zoom = 1;
        item.offsetX = 0;
        item.offsetY = 0;
        item.rotation = 0;
        renderActive();
    });

    canvas.addEventListener('pointerdown', event => {
        const item = items[activeIndex];
        if (!item) {
            return;
        }
        isDragging = true;
        canvas.setPointerCapture(event.pointerId);
        canvas.classList.add('dragging');
        dragStartX = event.clientX;
        dragStartY = event.clientY;
        startOffsetX = item.offsetX;
        startOffsetY = item.offsetY;
    });

    canvas.addEventListener('pointermove', event => {
        if (!isDragging) {
            return;
        }
        const item = items[activeIndex];
        if (!item) {
            return;
        }
        const rect = canvas.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) {
            return;
        }
        const scaleX = canvas.width / rect.width;
        const scaleY = canvas.height / rect.height;
        item.offsetX = startOffsetX + (event.clientX - dragStartX) * scaleX;
        item.offsetY = startOffsetY + (event.clientY - dragStartY) * scaleY;
        renderActive();
    });

    const endDrag = event => {
        if (!isDragging) {
            return;
        }
        isDragging = false;
        canvas.classList.remove('dragging');
        if (canvas.hasPointerCapture(event.pointerId)) {
            canvas.releasePointerCapture(event.pointerId);
        }
    };

    canvas.addEventListener('pointerup', endDrag);
    canvas.addEventListener('pointercancel', endDrag);

    const exportCroppedFile = item => new Promise(resolve => {
        const outCanvas = document.createElement('canvas');
        outCanvas.width = OUTPUT_WIDTH;
        outCanvas.height = OUTPUT_HEIGHT;
        const outCtx = outCanvas.getContext('2d');
        if (!outCtx) {
            resolve(item.file);
            return;
        }

        const ratioX = OUTPUT_WIDTH / canvas.width;
        const ratioY = OUTPUT_HEIGHT / canvas.height;
        const scaledItem = {
            ...item,
            offsetX: item.offsetX * ratioX,
            offsetY: item.offsetY * ratioY
        };
        drawItemToContext(outCtx, scaledItem, OUTPUT_WIDTH, OUTPUT_HEIGHT);

        const mimeType = item.file.type === 'image/png' ? 'image/png' : 'image/jpeg';
        outCanvas.toBlob(blob => {
            if (!blob) {
                resolve(item.file);
                return;
            }
            const ext = mimeType === 'image/png' ? '.png' : '.jpg';
            const baseName = item.file.name.replace(/\.[^.]+$/, '');
            resolve(new File([blob], baseName + ext, { type: mimeType, lastModified: Date.now() }));
        }, mimeType, 0.92);
    });

    if (form && typeof DataTransfer === 'function') {
        form.addEventListener('submit', async event => {
            if (isProcessingSubmit || items.length === 0) {
                return;
            }
            event.preventDefault();
            isProcessingSubmit = true;
            const submitter = event.submitter;

            try {
                const croppedFiles = await Promise.all(items.map(exportCroppedFile));
                const transfer = new DataTransfer();
                for (const file of croppedFiles) {
                    transfer.items.add(file);
                }
                input.files = transfer.files;
            } catch {
                // Fall back to the original selected files if canvas export fails.
            }

            window.formNotSentYet(form);
            if (submitter && typeof form.requestSubmit === 'function') {
                form.requestSubmit(submitter);
            } else {
                form.submit();
            }
        });
    }
})();
