(function () {
    "use strict";

    function initRecipeIngredients() {
        var root = document.querySelector("[data-recipe-ingredients]");
        if (!root || root.dataset.ingredientsBound) return;
        root.dataset.ingredientsBound = "true";

        var list = root.querySelector("[data-ingredient-list]");
        var emptyState = root.querySelector("[data-ingredient-empty]");
        var countPill = root.querySelector("[data-ingredient-count]");
        var addBtn = root.querySelector("[data-ingredient-add]");
        var template = document.getElementById("recipe-ingredient-row-template");

        if (!list || !addBtn || !template) return;

        function reindex() {
            var rows = list.querySelectorAll("[data-ingredient-row]");
            rows.forEach(function (row, idx) {
                row.querySelectorAll("[data-ri-field]").forEach(function (input) {
                    var field = input.getAttribute("data-ri-field");
                    var id = "ri-" + field.toLowerCase() + "-" + idx;
                    var label = input.labels && input.labels[0];
                    input.id = id;
                    if (label) label.htmlFor = id;
                    input.name = "Input.RecipeIngredients[" + idx + "]." + field;
                });
                row.querySelectorAll("[data-ri-label]").forEach(function (label) {
                    var field = label.getAttribute("data-ri-label");
                    label.setAttribute("for", "ri-" + field.toLowerCase() + "-" + idx);
                });
            });

            if (emptyState) {
                emptyState.hidden = rows.length > 0;
            }
            if (countPill) {
                countPill.textContent = rows.length + " ingredient" + (rows.length === 1 ? "" : "s");
            }
        }

        addBtn.addEventListener("click", function () {
            var fragment = template.content.cloneNode(true);
            list.appendChild(fragment);
            reindex();

            var rows = list.querySelectorAll("[data-ingredient-row]");
            var lastRow = rows[rows.length - 1];
            var nameInput = lastRow && lastRow.querySelector('[data-ri-field="Name"]');
            if (nameInput) {
                nameInput.focus();
            }
        });

        list.addEventListener("click", function (e) {
            var removeBtn = e.target.closest("[data-ingredient-remove]");
            if (!removeBtn) return;
            var row = removeBtn.closest("[data-ingredient-row]");
            if (row) {
                row.remove();
                reindex();
            }
        });

        reindex();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initRecipeIngredients);
    } else {
        initRecipeIngredients();
    }
    document.addEventListener("htmx:afterSettle", initRecipeIngredients);
})();
