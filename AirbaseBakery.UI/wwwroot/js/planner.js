// Bake list: the tickets and the shopping list can be ticked off. This device remembers it for each pickup date.
(function () {
    "use strict";

    function initPlannerChecklist() {
        // What to make, and what to put together, are remembered in one list.
        document.querySelectorAll("[data-planner-ticks]").forEach(function (root) {
            bind(root, "airbase-planner-made-", root.getAttribute("data-planner-ticks"));
        });
        bind(document.querySelector("[data-planner-shopping]"), "airbase-planner-checked-", "checked");
    }

    function bind(root, storagePrefix, word) {
        if (!root || root._planner) return;
        root._planner = true;

        var pickupDate = root.getAttribute("data-pickup-date");
        if (!pickupDate) return;

        var storageKey = storagePrefix + pickupDate;
        var checkboxes = Array.prototype.slice.call(root.querySelectorAll("[data-grocery-check]"));
        var progressEl = root.querySelector("[data-grocery-progress]");
        var resetBtn = root.querySelector("[data-grocery-reset]");

        function loadChecked() {
            try {
                var raw = window.localStorage.getItem(storageKey);
                if (!raw) return new Set();
                var arr = JSON.parse(raw);
                return new Set(Array.isArray(arr) ? arr : []);
            } catch (e) {
                return new Set();
            }
        }

        function saveChecked(set) {
            try {
                window.localStorage.setItem(storageKey, JSON.stringify(Array.from(set)));
            } catch (e) {
                // ignore storage quota / privacy mode errors
            }
        }

        var checkedSet = loadChecked();

        function syncUi() {
            var checkedCount = 0;
            checkboxes.forEach(function (cb) {
                var key = cb.getAttribute("data-grocery-check");
                var isChecked = checkedSet.has(key);
                cb.checked = isChecked;
                var label = cb.closest("[data-grocery-item]");
                if (label) {
                    label.classList.toggle("is-checked", isChecked);
                }
                if (isChecked) checkedCount++;
            });

            if (progressEl) {
                progressEl.textContent = checkedCount + " of " + checkboxes.length + " " + word;
            }
            if (resetBtn) {
                resetBtn.hidden = checkedCount === 0;
            }
        }

        checkboxes.forEach(function (cb) {
            cb.addEventListener("change", function () {
                var key = cb.getAttribute("data-grocery-check");
                checkedSet = loadChecked();
                if (cb.checked) {
                    checkedSet.add(key);
                } else {
                    checkedSet.delete(key);
                }
                saveChecked(checkedSet);
                syncUi();
            });
        });

        if (resetBtn) {
            resetBtn.addEventListener("click", function () {
                checkedSet = loadChecked();
                checkboxes.forEach(function (cb) {
                    checkedSet.delete(cb.getAttribute("data-grocery-check"));
                });
                saveChecked(checkedSet);
                syncUi();
            });
        }

        syncUi();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initPlannerChecklist);
    } else {
        initPlannerChecklist();
    }
    document.addEventListener("htmx:afterSettle", initPlannerChecklist);
    document.addEventListener("htmx:historyRestore", initPlannerChecklist);
})();
