(function () {
    "use strict";

    var element = document.getElementById("sale-calendar");
    var wrapper = document.getElementById("sale-calendar-wrap");
    var details = document.getElementById("sale-details");
    var enabled = document.getElementById("Input_SaleEnabled");
    var start = document.getElementById("Input_SaleStartDate");
    var end = document.getElementById("Input_SaleEndDate");
    if (!details || !enabled) return;

    function updateDetails() {
        details.hidden = !enabled.checked;
    }

    enabled.addEventListener("change", updateDetails);
    updateDetails();

    if (!element || !wrapper || !start || !end || !window.FullCalendar) return;

    function iso(date) {
        return date.getFullYear() + "-" + String(date.getMonth() + 1).padStart(2, "0") + "-" + String(date.getDate()).padStart(2, "0");
    }

    function addDays(date, days) {
        var copy = new Date(date);
        copy.setDate(copy.getDate() + days);
        return copy;
    }

    var calendar = new FullCalendar.Calendar(element, {
        initialView: "dayGridMonth",
        initialDate: start.value || undefined,
        height: "auto",
        fixedWeekCount: false,
        headerToolbar: {left: "prev,next today", center: "title", right: ""},
        selectable: true,
        select: function (info) {
            start.value = iso(info.start);
            end.value = iso(addDays(info.end, -1));
            calendar.unselect();
            calendar.refetchEvents();
        },
        events: function (info, success) {
            if (!start.value || !end.value || end.value < start.value) return success([]);
            var last = new Date(end.value + "T00:00:00");
            success([{start: start.value, end: iso(addDays(last, 1)), display: "background"}]);
        }
    });

    function updateVisibility() {
        wrapper.hidden = !enabled.checked;
        if (enabled.checked) {
            calendar.render();
            calendar.updateSize();
        }
    }

    function updateDates() {
        if (start.value) calendar.gotoDate(start.value);
        calendar.refetchEvents();
    }

    enabled.addEventListener("change", updateVisibility);
    start.addEventListener("change", updateDates);
    end.addEventListener("change", updateDates);
    updateVisibility();
})();