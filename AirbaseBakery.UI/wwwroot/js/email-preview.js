// Shows the email a form is writing exactly as it will arrive, and runs its photo picker. Used by every page that writes one.
window.emailPreview = function (form, isOn) {
    "use strict";
    const frame = form.querySelector("[data-email-preview]");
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
            if (!answer.ok || answer.redirected) return;
            const email = await answer.json();
            if (mine !== latest) return;
            frame.srcdoc = email.html.replace(new RegExp(`src="[^"]*/media/${newPhoto}[^"]*"`), () => `src="${photoUrl}"`);
            form.querySelectorAll("[data-phone-title]").forEach((title) => title.textContent = email.phoneTitle);
            form.querySelectorAll("[data-phone-body]").forEach((body) => body.textContent = email.phoneBody);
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

    const widths = form.querySelectorAll("[data-email-width]");
    widths.forEach((button) => button.addEventListener("click", () => {
        widths.forEach((other) => other.classList.toggle("active", other === button));
        frame.classList.toggle("is-phone", button.dataset.emailWidth === "phone");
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
