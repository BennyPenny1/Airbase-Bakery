(function () {
    "use strict";

    function initBakeOrder() {
        const form = document.getElementById("bake-order-form");
        if (!form || form.dataset.bakeOrderInit === "true") return;
        form.dataset.bakeOrderInit = "true";

        const list = document.getElementById("bake-order-list");
        const status = document.getElementById("bake-order-status");
        if (!list) return;

        function announce(row) {
            form.hidden = false;
            form.classList.add("d-flex");
            if (status) {
                status.textContent = row.dataset.bakeName + " moved to position " + (row.sectionRowIndex + 1) + ".";
            }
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
            announce(row);
        });

        if (window.Sortable) {
            window.Sortable.create(list, {
                handle: "[data-bake-drag]",
                animation: 150,
                ghostClass: "sorting-ghost",
                onUpdate: event => announce(event.item)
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
