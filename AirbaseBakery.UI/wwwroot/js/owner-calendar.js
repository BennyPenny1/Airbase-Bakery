// The owner's calendar: tap a day to decide what happens on it, or drag across days to take them off.
(function () {
    "use strict";

    const board = document.getElementById("owner-calendar");
    if (!board || !window.FullCalendar) return;

    const status = document.getElementById("calendar-status");
    const {today, token, eventsUrl, toggleUrl, rangeUrl, newUrl} = board.dataset;
    let closed = new Set();
    let pickups = new Map();

    async function save(url, data) {
        try {
            const response = await fetch(url, {
                method: "POST",
                headers: {"Content-Type": "application/x-www-form-urlencoded", "RequestVerificationToken": token},
                body: new URLSearchParams(data)
            });
            const body = await response.json().catch(() => ({}));
            if (!response.ok) throw new Error(body.error || "That didn't save. Please try again.");
            status.textContent = body.message;
            calendar.refetchEvents();
            // The list of days off under the calendar.
            window.htmx?.ajax("GET", location.pathname, {target: "#pickup-settings", select: "#pickup-settings", swap: "outerHTML"});
        } catch (error) {
            status.textContent = error.message;
        }
    }

    function openDay(iso) {
        const pickup = pickups.get(iso);
        const past = iso < today;
        if (past && !pickup) return;
        const [year, month, day] = iso.split("-").map(Number);
        const title = new Date(year, month - 1, day).toLocaleDateString("en-US", {weekday: "long", month: "long", day: "numeric"});
        const toggle = (label, primary) => ({label, primary, run: () => save(toggleUrl, {date: iso, closed: !closed.has(iso)})});
        if (pickup) {
            const actions = [{label: "See orders", href: pickup.url, primary: true}];
            if (pickup.editUrl && !past) actions.push({label: "Edit pickup date", href: pickup.editUrl});
            if (pickup.callOffUrl) actions.push({label: "Call it off", href: pickup.callOffUrl});
            if (closed.has(iso)) actions.push(toggle("Open this day again"));
            window.askBakery({title, text: pickup.title + (closed.has(iso) ? ". You marked this day off, so nobody new can order." : "."), actions, cancel: "Close"});
        } else if (closed.has(iso)) {
            window.askBakery({title, text: "This is a day off.", actions: [toggle("Open this day again", true)], cancel: "Close"});
        } else {
            window.askBakery({
                title,
                text: "Nothing planned yet.",
                actions: [{label: "Open a pickup", href: `${newUrl}?date=${iso}`, primary: true}, toggle("Take the day off")],
                cancel: "Close"
            });
        }
    }

    const calendar = new FullCalendar.Calendar(board, {
        initialView: "dayGridMonth",
        height: "auto",
        fixedWeekCount: false,
        headerToolbar: {left: "title", right: "prev,next"},
        selectable: true,
        selectMinDistance: 10,
        selectAllow: (range) => range.startStr >= today,
        events: async (range) => {
            const response = await fetch(`${eventsUrl}&start=${encodeURIComponent(range.startStr)}&end=${encodeURIComponent(range.endStr)}`);
            const data = await response.json();
            closed = new Set(data.closed.map((e) => e.start));
            pickups = new Map(data.pickups.map((e) => [e.start, e]));
            return data.closed.concat(data.pickups.map(({url, editUrl, callOffUrl, orders, ...event}) => event));
        },
        dayCellDidMount: ({el}) => {
            if (el.dataset.date < today) return;
            el.tabIndex = 0;
            el.classList.add("is-pickable");
        },
        dateClick: (info) => openDay(info.dateStr),
        // A day off is a background event, and the day under it has already opened.
        eventClick: (info) => info.event.display !== "background" && openDay(info.event.startStr),
        select: (range) => {
            const last = new Date(range.end);
            last.setDate(last.getDate() - 1); // the end is the day after
            const to = [last.getFullYear(), String(last.getMonth() + 1).padStart(2, "0"), String(last.getDate()).padStart(2, "0")].join("-");
            calendar.unselect();
            if (to === range.startStr) return; // a shaky click: dateClick has already opened the day
            const paid = [...pickups].reduce((sum, [day, pickup]) => day >= range.startStr && day <= to ? sum + pickup.orders : sum, 0);
            window.askBakery({
                title: "Take these days off?",
                text: `${range.start.toLocaleDateString("en-US", {month: "long", day: "numeric"})} to ${last.toLocaleDateString("en-US", {month: "long", day: "numeric"})}. Nobody new can order for those days.${paid ? ` The ${paid} paid order${paid === 1 ? "" : "s"} you have stay${paid === 1 ? "s" : ""}. To refund a day, tap it and choose Call it off.` : ""}`,
                actions: [{label: "Take them off", primary: true, run: () => save(rangeUrl, {from: range.startStr, to})}]
            });
        }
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
