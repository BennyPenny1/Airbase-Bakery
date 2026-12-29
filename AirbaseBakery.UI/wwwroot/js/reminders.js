// The list of pickup reminders on a customer's Notifications page: add, remove, and the right kind of time for the day.
(function () {
    "use strict";

    function start(root) {
        if (root._reminders) return;
        root._reminders = true;
        const list = root.querySelector("[data-reminder-list]");
        const template = root.querySelector("[data-reminder-template]");
        const add = root.querySelector("[data-reminder-add]");
        const rows = () => Array.from(list.children);

        function fit(row) {
            const sameDay = row.querySelector("[data-reminder-day]").value === "0";
            row.querySelector("[data-reminder-before]").hidden = !sameDay;
            row.querySelector("[data-reminder-hour]").hidden = sameDay;
        }

        function count() {
            add.hidden = rows().length >= Number(root.dataset.most);
            root.querySelector("[data-reminder-none]").hidden = rows().length > 0;
        }

        add.addEventListener("click", () => {
            const taken = rows().map(row => row.querySelector("[data-reminder-day]").value);
            const row = template.content.firstElementChild.cloneNode(true);
            const day = row.querySelector("[data-reminder-day]");
            day.value = ["1", "0", "2"].find(d => !taken.includes(d)) || "3";
            list.append(row);
            fit(row);
            count();
            day.focus();
        });

        list.addEventListener("change", event => fit(event.target.closest("[data-reminder]")));

        list.addEventListener("click", event => {
            if (!event.target.closest("[data-reminder-remove]")) return;
            event.target.closest("[data-reminder]").remove();
            count();
            add.focus();
        });
    }

    const startAll = () => document.querySelectorAll("[data-reminders]").forEach(start);
    startAll();
    document.addEventListener("htmx:afterSettle", startAll);
})();
