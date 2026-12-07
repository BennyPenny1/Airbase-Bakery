// Owner pickup calendar and availability controls.
(function () {
    "use strict";

    document.getElementById("main").addEventListener("click", function (event) {
        var button = event.target.closest("[data-copy]");
        if (!button) return;
        var input = document.querySelector(button.dataset.copy);
        if (!input) return;
        navigator.clipboard.writeText(input.value).then(function () {
            button.textContent = "Copied";
            setTimeout(function () {
                button.textContent = "Copy";
            }, 2000);
        });
    });

    var settings = document.getElementById("pickup-settings");
    if (settings && window.location.hash === "#pickup-settings") {
        settings.open = true;
    }

    var element = document.getElementById("owner-calendar");
    if (!element || !window.FullCalendar) return;

    var status = document.getElementById("calendar-status");
    var today = element.dataset.today;
    var editButton = document.getElementById("edit-availability");
    var help = document.getElementById("calendar-help");
    var editing = false;

    function iso(date) {
        var m = String(date.getMonth() + 1).padStart(2, "0"), d = String(date.getDate()).padStart(2, "0");
        return date.getFullYear() + "-" + m + "-" + d;
    }

    function addDays(date, days) {
        var copy = new Date(date);
        copy.setDate(copy.getDate() + days);
        return copy;
    }

    function say(message, isError) {
        status.textContent = message;
        status.className = "small fw-semibold mb-2 " + (isError ? "text-danger" : "text-success");
    }

    function post(url, data) {
        return fetch(url, {
            method: "POST",
            headers: {
                "Content-Type": "application/x-www-form-urlencoded",
                "RequestVerificationToken": element.dataset.token
            },
            body: new URLSearchParams(data),
            credentials: "same-origin"
        }).then(function (response) {
            return response.json().catch(function () {
                return {};
            }).then(function (body) {
                if (!response.ok) throw new Error(body.error || "Something went wrong. Please try again.");
                return body;
            });
        });
    }

    var calendar = new FullCalendar.Calendar(element, {
        initialView: "dayGridMonth",
        height: "auto",
        fixedWeekCount: false,
        headerToolbar: {left: "prev,next today", center: "title", right: "dayGridMonth,listMonth"},
        buttonText: {today: "Today", month: "Month", list: "List"},
        selectable: false,
        unselectAuto: true,
        selectAllow: function (info) {
            return iso(info.start) >= today;
        },
        events: function (info, success, failure) {
            var url = element.dataset.eventsUrl + "&start=" + encodeURIComponent(info.startStr) + "&end=" + encodeURIComponent(info.endStr);
            fetch(url, {credentials: "same-origin"})
                .then(function (r) {
                    return r.json();
                })
                .then(function (data) {
                    success(data.closed.concat(data.pickups));
                })
                .catch(failure);
        },
        select: function (info) {
            var last = addDays(info.end, -1); // FullCalendar's end is exclusive
            var request = iso(info.start) === iso(last)
                ? post(element.dataset.toggleUrl, {date: iso(info.start)})
                : post(element.dataset.rangeUrl, {from: iso(info.start), to: iso(last)});
            request
                .then(function (body) {
                    say(body.message, false);
                    calendar.refetchEvents();
                })
                .catch(function (error) {
                    say(error.message, true);
                })
                .finally(function () {
                    calendar.unselect();
                });
        }
    });
    editButton.addEventListener("click", function () {
        editing = !editing;
        editButton.setAttribute("aria-pressed", String(editing));
        editButton.classList.toggle("active", editing);
        editButton.textContent = editing ? "Done editing" : "Edit availability";
        help.textContent = editing
            ? "Select a day to close or reopen it. Drag across days to close a range."
            : "Select a pickup count to view that day's orders.";
        element.classList.toggle("editing-availability", editing);
        calendar.setOption("selectable", editing);
        if (!editing) calendar.unselect();
    });
    calendar.render();
    editButton.hidden = false;
})();
