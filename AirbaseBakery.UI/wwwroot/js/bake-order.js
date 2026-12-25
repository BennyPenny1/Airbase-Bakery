(function () {
    "use strict";

    function initBakeOrder() {
        const form = document.getElementById("bake-order-form");
        if (!form || form.dataset.bakeOrderInit === "true") return;
        form.dataset.bakeOrderInit = "true";

        const list = document.getElementById("bake-order-list");
        const status = document.getElementById("bake-order-status");
        if (!list) return;

        // Saved after every move, one at a time so the last move wins.
        let saving = Promise.resolve();

        function save(row) {
            const moved = row.dataset.bakeName + " moved to position " + (row.sectionRowIndex + 1) + ".";
            const body = new FormData(form);
            saving = saving
                .then(() => fetch(form.action, {method: "POST", body}))
                .then(response => {
                    if (!response.ok) throw new Error();
                    status.textContent = moved + " Saved.";
                })
                .catch(() => {
                    status.textContent = "The new order didn't save. Reload the page and try again.";
                });
        }

        list.addEventListener("click", function (event) {
            const button = event.target.closest("[data-bake-move]");
            if (!button) return;

            const row = button.closest("tr");
            if (button.dataset.bakeMove === "up" && row.previousElementSibling) {
                list.insertBefore(row, row.previousElementSibling);
            } else if (button.dataset.bakeMove === "down" && row.nextElementSibling) {
                list.insertBefore(row.nextElementSibling, row);
            } else {
                return;
            }
            button.focus();
            save(row);
        });

        if (window.Sortable) {
            window.Sortable.create(list, {
                handle: "[data-bake-drag]",
                animation: 150,
                ghostClass: "sorting-ghost",
                onUpdate: event => save(event.item)
            });
        } else {
            list.querySelectorAll("[data-bake-drag]").forEach(handle => {
                handle.hidden = true;
            });
        }

        document.querySelectorAll("[data-bake-order-control]").forEach(cell => {
            cell.hidden = false;
        });
    }

    initBakeOrder();
    document.addEventListener("htmx:afterSettle", initBakeOrder);
})();
