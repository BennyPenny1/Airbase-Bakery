/* Owner-only storefront text editor. In edit mode, clicking a [data-inline-field] opens it in a dialog;
   clicking anywhere in a [data-inline-group] (such as a stamp) opens all of its fields together. */
(() => {
    "use strict";

    const FIELD = "[data-inline-field]";
    const GROUP = "[data-inline-group]";
    // Words can be clicked right away, except while trying out a season or theme.
    let editing = !document.querySelector(".look-preview");

    function create(tag, className, props = {}) {
        return Object.assign(document.createElement(tag), { className }, props);
    }

    function toast(message) {
        const note = create("div", "ld-inline-toast", { textContent: message });
        note.setAttribute("role", "status");
        document.body.append(note);
        setTimeout(() => note.remove(), 2800);
    }

    function createInput(element) {
        const { inlineField, inlineMaxlength, inlineMultiline } = element.dataset;
        const multiline = inlineMultiline === "true";
        const value = element.textContent.trim();
        const input = create(multiline ? "textarea" : "input", "ld-inline-edit-input", {
            name: inlineField,
            value,
            maxLength: Number(inlineMaxlength)
        });
        if (multiline) {
            input.rows = Math.min(10, Math.max(3, Math.ceil(value.length / 60)));
        }
        return input;
    }

    async function save(values) {
        const response = await fetch("/owner/inline-content", {
            method: "POST",
            headers: {
                "Content-Type": "application/json",
                "RequestVerificationToken": document.querySelector('meta[name="request-verification-token"]')?.content ?? ""
            },
            body: JSON.stringify({ fields: values })
        });
        const result = await response.json().catch(() => ({}));
        if (!response.ok) {
            throw new Error(result.error || "Could not save changes.");
        }
        return result.fields;
    }

    function openEditor(elements) {
        const dialog = create("dialog", "ld-inline-dialog");
        const form = create("form", "ld-inline-edit-form");
        for (const element of elements) {
            const label = create("label", "ld-inline-edit-label", { textContent: element.dataset.inlineLabel });
            label.append(createInput(element));
            form.append(label);
        }

        const error = create("p", "ld-inline-edit-error", { hidden: true });
        error.setAttribute("role", "alert");
        const cancelButton = create("button", "ld-inline-cancel-btn", { type: "button", textContent: "Cancel" });
        const saveButton = create("button", "ld-inline-save-btn", { type: "submit", textContent: "Save" });
        const actions = create("div", "ld-inline-edit-actions");
        actions.append(cancelButton, saveButton);
        form.append(error, actions);
        dialog.append(form);

        cancelButton.addEventListener("click", () => dialog.close());
        dialog.addEventListener("close", () => dialog.remove());
        form.addEventListener("submit", async event => {
            event.preventDefault();
            saveButton.disabled = true;
            try {
                // Only what changed, so untouched built-in text is not saved as the owner's own.
                const changed = elements.filter(
                    element => form.elements[element.dataset.inlineField].value.trim() !== element.textContent.trim());
                const shown = await save(Object.fromEntries(
                    changed.map(({ dataset }) => [dataset.inlineField, form.elements[dataset.inlineField].value])));
                for (const element of changed) {
                    element.textContent = shown[element.dataset.inlineField];
                }
                dialog.close();
                toast("Saved!");
            } catch (failure) {
                saveButton.disabled = false;
                error.textContent = failure.message;
                error.hidden = false;
            }
        });

        document.body.append(dialog);
        dialog.showModal();
    }

    function setEditing(enabled) {
        editing = enabled;
        document.documentElement.classList.toggle("ld-inline-editing", editing);
        const note = document.getElementById("ld-inline-note");
        const toggle = document.getElementById("ld-inline-toggle-btn");
        if (note) {
            note.textContent = !toggle ? "No words to edit on this page"
                : editing ? "Click any words to change them" : "Browsing your site";
        }
        if (toggle) {
            toggle.setAttribute("aria-pressed", String(editing));
            toggle.textContent = editing ? "Just browse" : "Edit words";
        }
    }

    function mountBar() {
        document.getElementById("ld-inline-bar")?.remove();
        // The menu can swap an admin page in without reloading; the editor belongs to shop pages only.
        if (document.querySelector(".site-header--owner")) {
            document.documentElement.classList.remove("ld-inline-editing");
            return;
        }

        const bar = create("div", "ld-inline-bar", { id: "ld-inline-bar" });
        const note = create("span", "ld-inline-bar__note", { id: "ld-inline-note" });
        bar.append(note);
        if (document.querySelector(FIELD)) {
            const toggle = create("button", "ld-inline-bar-btn is-primary", { id: "ld-inline-toggle-btn", type: "button" });
            toggle.addEventListener("click", () => setEditing(!editing));
            bar.append(toggle);
        }
        bar.append(create("a", "ld-inline-bar-btn", { href: "/Owner/SiteContent", textContent: "Back to admin" }));
        document.body.append(bar);
        setEditing(editing);
    }

    // Capture phase, so editing text inside a link or button does not also trigger it.
    document.addEventListener("click", event => {
        const target = editing && document.getElementById("ld-inline-bar") && event.target.closest(`${GROUP}, ${FIELD}`);
        if (!target) return;
        event.preventDefault();
        event.stopPropagation();
        openEditor(target.matches(GROUP) ? [...target.querySelectorAll(FIELD)] : [target]);
    }, true);

    mountBar();
    document.addEventListener("htmx:afterSettle", mountBar);
})();
