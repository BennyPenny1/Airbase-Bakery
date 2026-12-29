// The owner's calendar: each pickup is a block. Tap one, or a day, to decide what happens on it.
(function () {
    "use strict";

    const board = document.getElementById("owner-calendar");
    if (!board || !window.FullCalendar) return;

    const {today, eventsUrl, newUrl} = board.dataset;
    const phone = window.matchMedia("(max-width: 767.98px)");
    const clock = {hour: "numeric", minute: "2-digit", omitZeroMinute: true};
    const weekdays = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];
    let pickups = [];
    let isWeek = sessionStorage.getItem("view-calendar") === "week";

    // Seven columns of hours don't fit on a phone, so there a week is a list.
    const until = " – ";
    const viewName = () => !isWeek ? "dayGridMonth" : phone.matches ? "listWeek" : "timeGridWeek";
    const joined = (...parts) => parts.filter(Boolean).join(" · ");
    const unbroken = (text) => text.replace(/ /g, "\u00a0");
    const counts = (pickup) => [pickup.hidden, pickup.orders, pickup.bakes].filter(Boolean).map(unbroken);

    /** "2027-01-16" */
    const iso = (date) => [date.getFullYear(), date.getMonth() + 1, date.getDate()].map((part) => String(part).padStart(2, "0")).join("-");

    function dayTitle(date) {
        const [year, month, day] = date.split("-").map(Number);
        return new Date(year, month - 1, day).toLocaleDateString("en-US", {weekday: "long", month: "long", day: "numeric"});
    }

    function openPickup(pickup) {
        if (!pickup.isPrivate) return openDay(pickup.day, [pickup]);
        window.askBakery({
            title: pickup.title,
            text: joined(dayTitle(pickup.day), pickup.hours, pickup.place, ...counts(pickup)),
            actions: [{label: "See order", href: pickup.url, primary: true}],
            cancel: "Close"
        });
    }

    function openDay(date, shown = pickups.filter((p) => p.day === date)) {
        const past = date < today;
        if (past && !shown.length) return;
        const title = dayTitle(date);
        const open = {label: "Open a pickup", href: `${newUrl}?date=${date}`};
        if (!shown.length) {
            window.askBakery({title, text: "Nothing planned yet.", actions: [{...open, primary: true}], cancel: "Close"});
            return;
        }
        const lines = shown.map((p) => joined(p.hours, (shown.length > 1 || p.isPrivate) && p.title, p.place, ...counts(p)));
        const lineup = shown.find((p) => !p.isPrivate);
        const actions = [{label: "See orders", href: shown[0].url.split("#")[0], primary: true}];
        if (!past) {
            actions.push(lineup?.editUrl ? {label: "Edit pickup date", href: lineup.editUrl} : open);
            actions.push({label: "Call it off", href: shown[0].callOffUrl});
        }
        window.askBakery({title, text: lines.length === 1 ? lines[0] : null, dates: lines.length > 1 ? lines : null, actions, cancel: "Close"});
    }

    function block({event, timeText, view}) {
        const pickup = event.extendedProps;
        const [start, end] = timeText.split(until);
        const line = (name, text) => {
            const span = document.createElement("span");
            span.className = name;
            span.textContent = text;
            return span;
        };
        const time = event.allDay ? pickup.hours : view.type === "listWeek" ? null : start; // a list has its own column for times
        const timeLine = time && line("pickup-block__time", time);
        if (timeLine && end && !event.allDay) timeLine.append(line("pickup-block__end", until + unbroken(end)));
        const countLine = line("pickup-block__counts", "");
        countLine.append(...counts(pickup).map((count) => line("", count)));
        return {
            domNodes: [
                timeLine,
                pickup.isPrivate && line("visually-hidden", "Private pickup"),
                line("pickup-block__name", event.title),
                countLine,
                pickup.place && line("pickup-block__place", pickup.place)
            ].filter(Boolean)
        };
    }

    /** The week shows the hours of its pickups, with one to spare on each side, and days with several at once are wider. */
    function fitWeek() {
        if (calendar.view.type !== "timeGridWeek") return;
        const [from, to] = [iso(calendar.view.currentStart), iso(calendar.view.currentEnd)];
        const shown = pickups.filter((p) => p.day >= from && p.day < to);
        const timed = shown.filter((p) => !p.allDay);
        const busy = new Set(timed.filter((p) => timed.some((q) => p !== q && p.start < q.end && q.start < p.end)).map((p) => new Date(p.start).getDay()));
        weekdays.forEach((name, i) => board.classList.toggle(`has-busy-${name}`, busy.has(i)));
        board.style.setProperty("--busy-day", `${Math.min(30, 60 / Math.max(1, busy.size))}%`);
        calendar.setOption("allDaySlot", timed.length < shown.length);
        const hour = (time) => Number(time.slice(11, 13)) + Number(time.slice(14, 16)) / 60;
        const first = timed.length ? Math.max(0, Math.floor(Math.min(...timed.map((p) => hour(p.start)))) - 1) : 8;
        const last = timed.length ? Math.min(24, Math.ceil(Math.max(...timed.map((p) => hour(p.end)))) + 1) : 18;
        calendar.setOption("slotMinTime", `${first}:00:00`);
        calendar.setOption("slotMaxTime", `${last}:00:00`);
    }

    const calendar = new FullCalendar.Calendar(board, {
        initialView: viewName(),
        height: "auto",
        fixedWeekCount: false,
        headerToolbar: {left: "title", right: "prev,next"},
        eventDisplay: "block",
        eventInteractive: true,
        displayEventEnd: true,
        defaultRangeSeparator: until,
        eventTimeFormat: clock,
        slotLabelFormat: clock,
        eventMinHeight: 24,
        slotEventOverlap: false,
        allDayText: "",
        noEventsText: "Nothing planned this week.",
        views: {
            week: {navLinks: true, titleFormat: {month: "short", day: "numeric", year: "numeric"}}
        },
        navLinkDayClick: (date) => openDay(iso(date)),
        events: async (range) => {
            // With only some hours showing, a week ends partway through its last day.
            const last = new Date(range.end.getTime() - 1);
            const end = iso(new Date(last.getFullYear(), last.getMonth(), last.getDate() + 1));
            const response = await fetch(`${eventsUrl}&start=${iso(range.start)}&end=${end}`);
            pickups = (await response.json()).pickups;
            return pickups.map(({url, ...event}) => ({
                ...event,
                classNames: ["pickup-block", event.isPrivate && "pickup-block--private", event.hidden && "pickup-block--hidden"].filter(Boolean)
            }));
        },
        eventsSet: fitWeek,
        datesSet: fitWeek,
        eventContent: block,
        dayCellDidMount: ({el, view}) => {
            if (view.type !== "dayGridMonth" || el.dataset.date < today) return;
            el.tabIndex = 0;
            el.classList.add("is-pickable");
        },
        dateClick: (info) => openDay(info.dateStr.slice(0, 10)),
        eventClick: (info) => openPickup(pickups.find((p) => p.id === info.event.id))
    });
    board.addEventListener("keydown", (event) => {
        const cell = event.target.matches(".fc-daygrid-day") && event.target;
        if (cell && (event.key === "Enter" || event.key === " ")) {
            event.preventDefault();
            openDay(cell.dataset.date);
        }
    });
    document.querySelector('[data-views="calendar"]').addEventListener("click", (event) => {
        const button = event.target.closest("[data-view-button]");
        if (!button) return;
        isWeek = button.dataset.viewButton === "week";
        calendar.changeView(viewName());
    });
    phone.addEventListener("change", () => calendar.changeView(viewName()));
    calendar.render();
})();
