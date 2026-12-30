// Shows the email and the phone notification a form is writing exactly as they will arrive, and runs its photo picker. Used by every page that writes one.
window.emailPreview = function (form, isOn) {
    "use strict";
    const preview = form.querySelector("[data-preview-box]");
    const frame = preview.querySelector("[data-email-preview]");
    const tabs = preview.querySelectorAll("[data-preview-tab]");
    const chosen = form.querySelector("#email-photo-chosen");
    const upload = form.querySelector("#email-photo-upload");
    const photos = form.querySelectorAll("[data-email-photo]");
    const newPhoto = "new-photo"; // stands for a photo that isn't uploaded yet
    let wait = null;
    let latest = 0;
    let photoUrl = null;

    async function show() {
        if (!isOn()) return;
        const mine = ++latest;
        const data = new FormData(form);
        if (upload) {
            data.delete(upload.name);
            if (upload.files.length > 0) data.set(chosen.name, newPhoto);
        }
        try {
            const answer = await fetch(form.dataset.preview, {method: "POST", body: data});
            if (mine !== latest) return;
            // 422: the form doesn't have enough in it yet, such as a promo without its amount.
            if (answer.ok || answer.status === 422) preview.classList.toggle("is-empty", answer.status === 422);
            if (!answer.ok || answer.redirected) return;
            const email = await answer.json();
            if (mine !== latest) return;
            frame.srcdoc = email.html.replace(new RegExp(`src="[^"]*/media/${newPhoto}[^"]*"`), () => `src="${photoUrl}"`);
            if (tabs.length === 0) return;
            preview.querySelector("[data-phone-title]").textContent = email.phoneTitle;
            preview.querySelector("[data-phone-body]").textContent = email.phoneBody;
            preview.querySelector("[data-usual-title]").placeholder = email.usualTitle;
            const text = preview.querySelector("[data-usual-body]");
            if (text) text.placeholder = email.usualBody;
        } catch {
            // It stays as it was until the next change.
        }
    }

    function refresh() {
        clearTimeout(wait);
        wait = setTimeout(show, 300);
    }

    // As tall as the email, so there is one scrollbar and not two.
    frame.addEventListener("load", () => {
        const page = frame.contentDocument?.documentElement;
        if (page && frame.offsetParent) {
            frame.style.height = "0";
            frame.style.height = `${page.scrollHeight + 4}px`;
        }
    });

    const alsoPhones = preview.querySelector("[data-also-phones]");
    alsoPhones?.addEventListener("change", () => preview.querySelector("[data-phone-words]").hidden = !alsoPhones.checked);

    tabs.forEach((tab) => tab.addEventListener("click", () => {
        tabs.forEach((other) => {
            other.classList.toggle("active", other === tab);
            other.setAttribute("aria-pressed", String(other === tab));
        });
        preview.querySelectorAll("[data-preview-view]").forEach((view) => view.hidden = view.dataset.previewView !== tab.dataset.previewTab);
        show();
    }));

    photos.forEach((button) => button.addEventListener("click", () => {
        chosen.value = button.dataset.emailPhoto;
        photos.forEach((other) => other.classList.toggle("is-active", other === button));
        // An uploaded photo would otherwise still be the one that's sent.
        upload.value = "";
        upload.dispatchEvent(new CustomEvent("photo-cleared", {bubbles: true}));
        window.markUnsaved(form);
        refresh();
    }));
    upload?.addEventListener("change", () => {
        if (photoUrl) URL.revokeObjectURL(photoUrl);
        photoUrl = upload.files[0] ? URL.createObjectURL(upload.files[0]) : null;
        if (!photoUrl) return; // the photo from before is put back
        chosen.value = "";
        photos.forEach((button) => button.classList.remove("is-active"));
    });

    form.addEventListener("input", refresh);
    form.addEventListener("change", refresh);
    form.addEventListener("toggle", refresh, true);
    show();
    return refresh;
};
