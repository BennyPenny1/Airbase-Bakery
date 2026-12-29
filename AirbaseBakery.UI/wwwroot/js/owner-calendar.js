// The owner's calendar: tap a day to decide what happens on it.
(function () {
    "use strict";

    const board = document.getElementById("owner-calendar");
    if (!board || !window.FullCalendar) return;

    const {today, eventsUrl, newUrl} = board.dataset;
    let pickups = new Map();

    function openDay(iso) {
        const pickup = pickups.get(iso);
        const past = iso < today;
        if (past && !pickup) return;
        const [year, month, day] = iso.split("-").map(Number);
        const title = new Date(year, month - 1, day).toLocaleDateString("en-US", {weekday: "long", month: "long", day: "numeric"});
        if (pickup) {
            const actions = [{label: "See orders", href: pickup.url, primary: true}];
            if (pickup.editUrl && !past) actions.push({label: "Edit pickup date", href: pickup.editUrl});
            if (pickup.callOffUrl) actions.push({label: "Call it off", href: pickup.callOffUrl});
            window.askBakery({title, text: pickup.title + ".", actions, cancel: "Close"});
        } else {
            window.askBakery({
                title,
                text: "Nothing planned yet.",
                actions: [{label: "Open a pickup", href: `${newUrl}?date=${iso}`, primary: true}],
                cancel: "Close"
            });
        }
    }

    const calendar = new FullCalendar.Calendar(board, {
        initialView: "dayGridMonth",
        height: "auto",
        fixedWeekCount: false,
        headerToolbar: {left: "title", right: "prev,next"},
        events: async (range) => {
            const response = await fetch(`${eventsUrl}&start=${encodeURIComponent(range.startStr)}&end=${encodeURIComponent(range.endStr)}`);
            const data = await response.json();
            pickups = new Map(data.pickups.map((e) => [e.start, e]));
            return data.pickups.map(({url, editUrl, callOffUrl, ...event}) => event);
        },
        dayCellDidMount: ({el}) => {
            if (el.dataset.date < today) return;
            el.tabIndex = 0;
            el.classList.add("is-pickable");
        },
        dateClick: (info) => openDay(info.dateStr),
        eventClick: (info) => openDay(info.event.startStr)
    });
    board.addEventListener("keydown", (event) => {
        const cell = event.target.matches(".fc-daygrid-day") && event.target;
        if (cell && (event.key === "Enter" || event.key === " ")) {
            event.preventDefault();
            openDay(cell.dataset.date);
        }
    });
    calendar.render();
})();
