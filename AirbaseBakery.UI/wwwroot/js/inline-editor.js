/* Owner-only inline storefront content editor.
   Toggle "Edit page content" to click any [data-inline-field] text and edit in place. */
(function () {
    "use strict";

    var editMode = false;
    var activeEditor = null;

    function getToken() {
        var meta = document.querySelector('meta[name="request-verification-token"]');
        return meta ? meta.getAttribute("content") : "";
    }

    function closeActive(restoreOriginal) {
        if (!activeEditor) return;
        var el = activeEditor.el;
        var wrap = activeEditor.wrap;
        if (restoreOriginal && el) {
            el.style.display = activeEditor.prevDisplay;
        }
        if (wrap && wrap.parentNode) {
            wrap.parentNode.removeChild(wrap);
        }
        activeEditor = null;
    }

    function showToast(msg, isError) {
        var t = document.createElement("div");
        t.className = "ld-inline-toast" + (isError ? " is-error" : "");
        t.textContent = msg;
        document.body.appendChild(t);
        setTimeout(function () {
            if (t.parentNode) t.parentNode.removeChild(t);
        }, 2800);
    }

    function openEditor(el) {
        if (!editMode) return;
        if (activeEditor && activeEditor.el === el) return;
        closeActive(true);

        var field = el.getAttribute("data-inline-field");
        var multiline = el.getAttribute("data-inline-multiline") === "true";
        var originalText = (el.textContent || "").trim();

        var wrap = document.createElement("div");
        wrap.className = "ld-inline-edit-box";
        wrap.addEventListener("click", function (e) { e.stopPropagation(); });

        var input = document.createElement(multiline ? "textarea" : "input");
        if (!multiline) input.type = "text";
        else input.rows = Math.min(8, Math.max(3, originalText.split("\n").length + 1));
        input.className = "ld-inline-edit-input";
        input.value = originalText;

        var actions = document.createElement("div");
        actions.className = "ld-inline-edit-actions";

        var saveBtn = document.createElement("button");
        saveBtn.type = "button";
        saveBtn.className = "ld-inline-save-btn";
        saveBtn.textContent = "Save";

        var cancelBtn = document.createElement("button");
        cancelBtn.type = "button";
        cancelBtn.className = "ld-inline-cancel-btn";
        cancelBtn.textContent = "Cancel";

        var hint = document.createElement("span");
        hint.className = "ld-inline-edit-hint";
        hint.textContent = field;

        actions.appendChild(hint);
        actions.appendChild(cancelBtn);
        actions.appendChild(saveBtn);
        wrap.appendChild(input);
        wrap.appendChild(actions);

        var prevDisplay = el.style.display;
        el.style.display = "none";
        el.parentNode.insertBefore(wrap, el.nextSibling);
        activeEditor = { el: el, wrap: wrap, prevDisplay: prevDisplay };

        input.focus();

        cancelBtn.addEventListener("click", function () {
            closeActive(true);
        });

        saveBtn.addEventListener("click", function () {
            saveBtn.disabled = true;
            saveBtn.textContent = "Saving…";
            fetch("/owner/inline-content", {
                method: "POST",
                headers: {
                    "Content-Type": "application/json",
                    "RequestVerificationToken": getToken()
                },
                body: JSON.stringify({ field: field, value: input.value })
            })
            .then(function (res) {
                return res.json().then(function (data) { return { ok: res.ok, data: data }; });
            })
            .then(function (result) {
                if (!result.ok || !result.data.ok) {
                    throw new Error((result.data && result.data.error) || "Could not save changes.");
                }
                if (!input.value.trim()) {
                    // Cleared: reload so the built-in default text (or nothing) shows, as customers will see it.
                    window.location.reload();
                    return;
                }
                el.textContent = input.value.trim();
                closeActive(true);
                showToast("Saved!", false);
            })
            .catch(function (err) {
                saveBtn.disabled = false;
                saveBtn.textContent = "Save";
                showToast(err.message || "Could not save changes.", true);
            });
        });

        input.addEventListener("keydown", function (e) {
            if (e.key === "Escape") {
                closeActive(true);
            } else if (!multiline && e.key === "Enter") {
                e.preventDefault();
                saveBtn.click();
            }
        });
    }

    function setEditMode(enabled) {
        editMode = enabled;
        document.documentElement.classList.toggle("ld-inline-editing", editMode);
        if (!editMode) {
            closeActive(true);
        }
        var toggle = document.getElementById("ld-inline-toggle-btn");
        if (toggle) {
            toggle.setAttribute("aria-pressed", editMode ? "true" : "false");
            toggle.textContent = editMode ? "Done editing" : "Edit page content";
        }
    }

    function bindFields() {
        document.querySelectorAll("[data-inline-field]").forEach(function (el) {
            if (el.dataset.inlineBound === "true") return;
            el.dataset.inlineBound = "true";
            el.addEventListener("click", function (e) {
                if (!editMode) return;
                e.preventDefault();
                e.stopPropagation();
                openEditor(el);
            });
        });
    }

    function mountBar() {
        var existing = document.getElementById("ld-inline-bar");
        if (!document.querySelector("[data-inline-field]")) {
            // Navigated to a page with nothing to edit (e.g. Owner tools).
            if (existing) existing.remove();
            if (editMode) setEditMode(false);
            return;
        }
        if (existing) return;

        var bar = document.createElement("div");
        bar.id = "ld-inline-bar";
        bar.className = "ld-inline-bar";

        var toggle = document.createElement("button");
        toggle.type = "button";
        toggle.id = "ld-inline-toggle-btn";
        toggle.className = "ld-inline-bar-btn is-primary";
        toggle.setAttribute("aria-pressed", editMode ? "true" : "false");
        toggle.textContent = editMode ? "Done editing" : "Edit page content";
        toggle.addEventListener("click", function () {
            setEditMode(!editMode);
        });

        var more = document.createElement("a");
        more.href = "/Owner/SiteContent";
        more.className = "ld-inline-bar-btn";
        more.textContent = "Photos & editor";

        bar.appendChild(toggle);
        bar.appendChild(more);
        document.body.appendChild(bar);
    }

    function boot() {
        bindFields();
        mountBar();
        if (editMode) document.documentElement.classList.add("ld-inline-editing");
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", boot);
    } else {
        boot();
    }
    document.addEventListener("htmx:afterSettle", function () {
        activeEditor = null;
        boot();
    });
})();
