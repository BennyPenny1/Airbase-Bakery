// The pickup reminders on a customer's Notifications page: tap a day to add one, then set its exact time. Tap it again to remove it.
(function () {
    "use strict";

    function start(root) {
        if (root._reminders) return;
        root._reminders = true;
        const list = root.querySelector("[data-reminder-list]");
        const [earlier, sameDay] = root.querySelector("[data-reminder-template]").content.children;
        const days = Array.from(root.querySelectorAll("[data-reminder-add]"));
        const words = Object.fromEntries(days.map(d => [d.dataset.reminderAdd, d.getAttribute("aria-label")]));
        const rows = () => Array.from(list.children);

        function paint() {
            const isFull = rows().length >= Number(root.dataset.most);
            days.forEach(day => {
                const isSet = rows().some(row => row.dataset.reminder === day.dataset.reminderAdd);
                day.classList.toggle("is-set", isSet);
                day.setAttribute("aria-pressed", isSet);
                day.disabled = isFull && !isSet;
            });
        }

        // Hours and minutes are two boxes, so the browser can't check them together.
        function check(row) {
            const box = row.querySelector("[data-reminder-before]");
            if (!box) return;
            const [hour, minute] = box.querySelectorAll("input");
            const total = Number(hour.value) * 60 + Number(minute.value);
            minute.setCustomValidity(total < Number(root.dataset.shortest) || total > Number(root.dataset.longest) ? root.dataset.wrongTime : "");
        }

        days.forEach(button => button.addEventListener("click", () => {
            const day = button.dataset.reminderAdd;
            const same = rows().filter(row => row.dataset.reminder === day);
            if (same.length) {
                same.forEach(row => row.remove());
                paint();
                return;
            }

            const row = (day === "0" ? sameDay : earlier).cloneNode(true);
            row.dataset.reminder = row.querySelector("[name=RemindDay]").value = day;
            row.querySelector(".reminder-list__day").textContent = words[day];
            const next = rows().find(r => Number(r.dataset.reminder) < Number(day)); // the first to go out comes first
            list.insertBefore(row, next || null);
            paint();
            row.querySelector(day === "0" ? "[name=RemindHours]" : "[name=RemindTime]").focus();
        }));

        list.addEventListener("input", event => check(event.target.closest("[data-reminder]")));
        list.addEventListener("click", event => {
            if (!event.target.closest("[data-reminder-remove]")) return;
            const row = event.target.closest("[data-reminder]"), day = row.dataset.reminder;
            row.remove();
            paint();
            days.find(d => d.dataset.reminderAdd === day).focus();
        });
        paint();
    }

    const startAll = () => document.querySelectorAll("[data-reminders]").forEach(start);
    startAll();
    document.addEventListener("htmx:afterSettle", startAll);
})();
