// Lists the owner puts in order by dragging. Each item has Partials/_DragHandle on its far left, and data-name.
// data-reorder="form-id": that form holds the ids in order, and is sent after every move. Screen readers hear that it
// saved, and everyone sees when it didn't. data-reorder="": the order is saved with the form the list is in.
(function () {
    "use strict";

    function start(list) {
        if (list.dataset.reorderReady || !window.Sortable) return;
        list.dataset.reorderReady = "true";
        const form = document.getElementById(list.dataset.reorder);
        const status = document.createElement("p");
        status.className = "visually-hidden";
        status.setAttribute("role", "status");
        (list.closest("table") || list).before(status);
        let saving = Promise.resolve(); // one at a time, so the last move wins

        function moved(item) {
            if (!form) {
                window.markUnsaved(list.closest("form"));
                return;
            }

            const said = item.dataset.name + " moved to position " + ([...list.children].indexOf(item) + 1) + ". Saved.";
            const body = new FormData(form);
            saving = saving
                .then(() => fetch(form.action, {method: "POST", body}))
                .then(response => {
                    if (!response.ok) throw new Error();
                    if ("reorderReload" in list.dataset) window.location.reload();
                    status.className = "visually-hidden";
                    status.textContent = said;
                })
                .catch(() => {
                    status.className = "small text-danger";
                    status.textContent = "The new order didn't save. Reload the page and try again.";
                });
        }

        // The handle also works without a mouse or finger.
        list.addEventListener("keydown", event => {
            const handle = event.target.closest("[data-drag]");
            const back = event.key === "ArrowUp" || event.key === "ArrowLeft";
            if (!handle || !back && event.key !== "ArrowDown" && event.key !== "ArrowRight") return;
            event.preventDefault();
            const item = [...list.children].find(child => child.contains(handle));
            const other = back ? item.previousElementSibling : item.nextElementSibling;
            if (!other) return;
            if (back) other.before(item);
            else other.after(item);
            handle.focus();
            moved(item);
        });

        window.Sortable.create(list, {
            handle: "[data-drag]",
            animation: 150,
            ghostClass: "sorting-ghost",
            onUpdate: event => moved(event.item)
        });
        list.querySelectorAll("[data-drag]").forEach(handle => { handle.hidden = false; });
        document.querySelectorAll("[data-reorder-control]").forEach(part => { part.hidden = false; });
    }

    const startAll = () => document.querySelectorAll("[data-reorder]").forEach(start);
    startAll();
    document.addEventListener("htmx:afterSettle", startAll);
    document.addEventListener("part-replaced", startAll);
})();
