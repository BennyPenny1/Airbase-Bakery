// Bake planner: grocery checklist, remembered on this device.
(function () {
    "use strict";

    function initPlannerChecklist() {
        var root = document.querySelector("[data-planner-shopping]");
        if (!root || root.dataset.plannerBound) return;
        root.dataset.plannerBound = "true";

        var pickupDayId = root.getAttribute("data-pickup-day-id");
        if (!pickupDayId) return;

        var storageKey = "airbase-planner-checked-" + pickupDayId;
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
                progressEl.textContent = checkedCount + " of " + checkboxes.length + " checked";
            }
            if (resetBtn) {
                resetBtn.hidden = checkedCount === 0;
            }
        }

        checkboxes.forEach(function (cb) {
            cb.addEventListener("change", function () {
                var key = cb.getAttribute("data-grocery-check");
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
                checkedSet.clear();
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
})();
