// The steps of a recipe (_RecipeText), a row for each. Enter starts the next one, and a pasted list becomes one row a line.
(function () {
    "use strict";

    function start(root) {
        if (root._steps) return;
        root._steps = true;
        const list = root.querySelector("[data-step-list]");
        const template = root.querySelector("[data-step-template]");
        const changed = () => window.markUnsaved(root.closest("form"));

        function fit(box) {
            box.style.height = "auto";
            box.style.height = box.scrollHeight + box.offsetHeight - box.clientHeight + "px";
        }

        function add(text, after) {
            const row = template.content.firstElementChild.cloneNode(true);
            const box = row.querySelector("textarea");
            row.querySelector("[data-drag]").hidden = !list.dataset.reorderReady;
            box.value = text;
            if (after) after.after(row);
            else list.append(row);
            fit(box);
            return box;
        }

        function focus(box, place) {
            box.focus();
            box.setSelectionRange(place, place);
        }

        function remove(row) {
            const next = row.previousElementSibling || row.nextElementSibling;
            row.remove();
            const box = next ? next.querySelector("textarea") : add("");
            focus(box, box.value.length);
            changed();
        }

        root.addEventListener("click", event => {
            if (event.target.closest("[data-step-add]")) add("").focus();
            else if (event.target.closest("[data-step-remove]")) remove(event.target.closest("[data-step-row]"));
        });

        list.addEventListener("input", event => fit(event.target));

        list.addEventListener("keydown", event => {
            const box = event.target;
            if (box.tagName !== "TEXTAREA" || event.isComposing) return;
            const row = box.closest("[data-step-row]");
            if (event.key === "Enter") {
                event.preventDefault();
                const rest = box.value.slice(box.selectionEnd);
                box.value = box.value.slice(0, box.selectionStart);
                fit(box);
                focus(add(rest.trimStart(), row), 0);
                changed();
            } else if (event.key === "Backspace" && !box.value && list.children.length > 1) {
                event.preventDefault();
                remove(row);
            }
        });

        list.addEventListener("paste", event => {
            const box = event.target;
            const lines = event.clipboardData.getData("text").split(/\r?\n/)
                .map(line => line.replace(/^\s*(\d{1,2}[.)]\s+|[-•*]\s+)?/, "").trim()).filter(Boolean);
            if (box.tagName !== "TEXTAREA" || lines.length < 2) return;
            event.preventDefault();
            const rest = box.value.slice(box.selectionEnd);
            box.value = box.value.slice(0, box.selectionStart) + lines[0];
            fit(box);
            let last = box;
            lines.slice(1).forEach(line => { last = add(line, last.closest("[data-step-row]")); });
            const end = last.value.length;
            last.value += rest;
            fit(last);
            focus(last, end);
            changed();
        });

        const fitAll = () => list.querySelectorAll("textarea").forEach(fit);
        let width = 0;
        new ResizeObserver(() => {
            if (list.clientWidth === width) return;
            width = list.clientWidth;
            fitAll();
        }).observe(list);
        document.fonts.ready.then(fitAll);
    }

    const startAll = () => document.querySelectorAll("[data-steps]").forEach(start);
    startAll();
    document.addEventListener("htmx:afterSettle", startAll);
})();
