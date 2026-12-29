/* Owner-only storefront text editor. In edit mode, clicking a [data-inline-field] opens it in a dialog;
   clicking anywhere in a [data-inline-group] (such as a stamp) opens all of its fields together. */
(() => {
    "use strict";

    const FIELD = "[data-inline-field]";
    const GROUP = "[data-inline-group]";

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
        const input = create(multiline ? "textarea" : "input", "form-control mt-2", {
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
        const dialog = create("dialog", "ask");
        const title = create("h2", "ask__title", { id: "ask-title", textContent: "Edit the text" });
        dialog.setAttribute("aria-labelledby", title.id);
        const form = create("form");
        const fields = create("div", "ask__fields");
        for (const element of elements) {
            const label = create("label", "form-label mb-0", { textContent: element.dataset.inlineLabel });
            label.append(createInput(element));
            fields.append(label);
        }

        const error = create("p", "text-danger mt-3 mb-0", { hidden: true });
        error.setAttribute("role", "alert");
        const cancelButton = create("button", "btn btn-outline-primary", { type: "button", textContent: "Cancel" });
        const saveButton = create("button", "btn btn-primary", { type: "submit", textContent: "Save" });
        const actions = create("div", "ask__actions");
        actions.append(saveButton, cancelButton);
        form.append(fields, error, actions);
        dialog.append(title, form);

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

    /* The words can be changed while the site bar says so, but not while trying out a season or theme. */
    function isEditing() {
        return document.getElementById("site-view-bar")?.dataset.editing === "true" && !document.querySelector(".look-preview");
    }

    function mount() {
        const editing = isEditing();
        document.documentElement.classList.toggle("ld-inline-editing", editing);
        if (!editing) return;
        document.querySelectorAll(`${GROUP}, ${FIELD}`).forEach(element => {
            if (element.matches(FIELD) && element.closest(GROUP)) return;
            element.tabIndex = 0;
            element.setAttribute("role", "button");
        });
    }

    function open(event) {
        const target = isEditing() && event.target.closest(`${GROUP}, ${FIELD}`);
        if (!target) return;
        event.preventDefault();
        event.stopPropagation();
        openEditor(target.matches(GROUP) ? [...target.querySelectorAll(FIELD)] : [target]);
    }

    // Capture phase, so editing text inside a link or button does not also trigger it.
    document.addEventListener("click", open, true);
    document.addEventListener("keydown", event => {
        if ((event.key === "Enter" || event.key === " ") && event.target.matches?.(`${GROUP}, ${FIELD}`)) open(event);
    }, true);

    mount();
    document.addEventListener("htmx:afterSettle", mount);
})();
