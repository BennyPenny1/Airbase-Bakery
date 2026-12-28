// Draws "Month by month" and "Running total" on the owner's Financials page, the way finance-flow.js draws the picture
// above them: plain SVG, with the theme's colors as CSS variables. Amounts arrive in cents.
(function () {
    "use strict";

    const PLOT = 240;
    const TOP = 10;
    const LINE = 17;
    const PAD = 8;
    const COLUMN = 32;
    const DAY = 86400000;

    const exact = new Intl.NumberFormat("en-US", {style: "currency", currency: "USD"});
    const dateText = (time, options) => new Intl.DateTimeFormat("en-US", {timeZone: "UTC", ...options}).format(time);
    const money = cents => exact.format(cents / 100).replace("-", "−");

    /** $85, $1.2K, −$40: for the axis and under the columns, where cents don't fit. */
    function shortMoney(cents) {
        const dollars = Math.abs(cents) / 100;
        const text = dollars >= 999.5 ? Number((dollars / 1000).toFixed(1)) + "K"
            : dollars < 10 ? String(Number(dollars.toFixed(2))) : String(Math.round(dollars));
        return (cents < 0 ? "−$" : "$") + text;
    }

    function svg(name, attributes, parent) {
        const element = document.createElementNS("http://www.w3.org/2000/svg", name);
        for (const key in attributes) element.setAttribute(key, attributes[key]);
        if (parent) parent.append(element);
        return element;
    }

    function write(parent, text, x, y, anchor, className) {
        const element = svg("text", {x, y, "text-anchor": anchor, class: className || ""}, parent);
        element.textContent = text;
        return element;
    }

    function widest(picture, texts, className) {
        const ruler = write(picture, "", 0, 0, "start", className);
        const width = Math.max(0, ...texts.map(text => {
            ruler.textContent = text;
            return ruler.getComputedTextLength();
        }));
        ruler.remove();
        return width;
    }

    /** Round amounts from the lowest value to just over the highest, always with zero among them. */
    function ticks(values) {
        const low = Math.min(0, ...values);
        const high = Math.max(0, ...values);
        const rough = Math.max(100, (high - low) / 4);
        const size = 10 ** Math.floor(Math.log10(rough));
        const step = [1, 2, 2.5, 5, 10].find(times => times * size >= rough) * size;
        const all = [];
        for (let at = Math.ceil(low / step); at <= Math.ceil(high / step); at++) all.push(at * step);
        return all;
    }

    /** The lines across and their amounts. Gives back where an amount sits and where the drawing area starts. */
    function drawScale(picture, values, right, rowNames) {
        const marks = ticks(values);
        const low = Math.min(0, ...values);
        const span = (marks.at(-1) - low) || 1;
        const y = cents => TOP + PLOT * (1 - (cents - low) / span);
        const left = Math.ceil(Math.max(widest(picture, marks.map(shortMoney)), widest(picture, rowNames))) + PAD;
        for (const mark of marks) {
            svg("line", {class: mark === 0 ? "trend-zero" : "trend-line", x1: left, x2: right, y1: y(mark), y2: y(mark)}, picture);
            write(picture, shortMoney(mark), left - PAD, y(mark) + 4, "end", "trend-faint");
        }
        return {y, left};
    }

    /** Shows the note for whatever is nearest the mouse, or for what a finger taps. */
    function listen(host, picture, tip, show, clear) {
        function point(event) {
            const box = host.getBoundingClientRect();
            const {title, rows, x} = show(event.clientX - box.left);
            const heading = document.createElement("strong");
            heading.textContent = title;
            tip.replaceChildren(heading, ...rows.map(([name, cents]) => {
                const row = document.createElement("span");
                const amount = document.createElement("b");
                amount.textContent = money(cents);
                row.append(name, amount);
                return row;
            }));
            tip.hidden = false;
            const beside = x + 16 + tip.offsetWidth <= host.clientWidth ? x + 16 : x - 16 - tip.offsetWidth;
            tip.style.left = Math.max(0, beside) + "px";
            tip.style.top = TOP + "px";
        }
        function leave() {
            tip.hidden = true;
            clear();
        }
        picture.addEventListener("pointermove", event => {
            if (event.pointerType === "mouse") point(event);
        });
        picture.addEventListener("click", point);
        picture.addEventListener("pointerleave", event => {
            if (event.pointerType === "mouse") leave();
        });
    }

    /** Two bars a month, sales beside costs, with what was left written underneath. */
    function drawMonths(host, picture, tip, months) {
        const width = host.clientWidth;
        const keptName = "You kept";
        const costs = month => month.sales - month.kept;
        const keptText = month => shortMoney(month.kept);
        // The numbers go away on a narrow screen with many months, and their name with them.
        const fits = (widest(picture, months.map(keptText), "trend-strong") + 8) * months.length + widest(picture, [keptName]) + PAD <= width;
        const {y, left} = drawScale(picture, months.flatMap(month => [month.sales, costs(month)]), width, fits ? [keptName] : []);
        const band = (width - left) / months.length;
        const thick = Math.max(2, Math.min(COLUMN, band * 0.34));
        const middle = index => left + band * (index + 0.5);
        const every = Math.ceil((widest(picture, months.map(month => month.name)) + 8) / band);

        const columns = months.map((month, index) => {
            const group = svg("g", {class: "trend-column"}, picture);
            const bar = (className, cents, x) => {
                if (cents > 0) svg("rect", {class: className, x, width: thick, y: y(cents), height: Math.max(1.5, y(0) - y(cents))}, group);
            };
            bar("trend-sales", month.sales, middle(index) - thick - 1);
            bar("trend-costs", costs(month), middle(index) + 1);
            return group;
        });

        let bottom = TOP + PLOT + LINE + 6;
        let year = "";
        months.forEach((month, index) => {
            if (index % every) return;
            write(picture, month.name, middle(index), bottom, "middle", "trend-faint");
            // The year only where it starts or changes.
            if (month.year !== year) write(picture, month.year, middle(index), bottom + LINE, "middle", "trend-faint");
            year = month.year;
        });
        bottom += LINE;
        if (fits) {
            bottom += LINE + 8;
            write(picture, keptName, left - PAD, bottom, "end");
            months.forEach((month, index) => write(picture, keptText(month), middle(index), bottom, "middle", "trend-strong" + (month.kept < 0 ? " trend-negative" : "")));
        }
        picture.setAttribute("height", bottom + 6);

        listen(host, picture, tip, at => {
            const index = Math.max(0, Math.min(months.length - 1, Math.floor((at - left) / band)));
            const month = months[index];
            picture.classList.add("is-lit");
            columns.forEach((column, place) => column.classList.toggle("is-on", place === index));
            return {
                title: `${month.name} ${month.year}`,
                rows: [["Sales", month.sales], ["Costs", -costs(month)], [month.kept < 0 ? "Loss" : "You kept", month.kept]],
                x: middle(index) + thick
            };
        }, () => picture.classList.remove("is-lit"));
    }

    /** Two lines that climb day by day. The space between them is what costs took. */
    function drawTotal(host, picture, tip, days) {
        const points = days.map(day => ({...day, time: Date.parse(day.date + "T00:00:00Z")}));
        // Everything starts from nothing the day before the first sale or cost.
        const start = {time: points[0].time - DAY, sales: 0, kept: 0};
        const last = points.at(-1);
        const ends = [
            {name: "Sales", cents: last.sales, key: "sales"},
            {name: last.kept < 0 ? "Loss" : "You kept", cents: last.kept, key: "kept"}
        ];
        const room = Math.max(widest(picture, ends.map(end => end.name)), widest(picture, ends.map(end => money(end.cents)), "trend-strong"));
        const right = host.clientWidth - Math.ceil(room) - PAD - 6;
        const {y, left} = drawScale(picture, points.flatMap(point => [point.sales, point.kept]), right, []);
        const x = time => left + (right - left) * (time - start.time) / (last.time - start.time);

        function path(key) {
            let before = start;
            let line = `M${x(start.time)} ${y(0)}`;
            for (const point of points) {
                // Flat through the days when nothing happened.
                if (point.time - before.time > DAY) line += `L${x(point.time - DAY)} ${y(before[key])}`;
                line += `L${x(point.time)} ${y(point[key])}`;
                before = point;
            }
            return line;
        }
        svg("path", {class: "trend-wash", d: `${path("kept")}V${y(0)}H${x(start.time)}Z`}, picture);
        for (const end of ends) svg("path", {class: `trend-path trend-path-${end.key}`, d: path(end.key)}, picture);

        const guide = svg("line", {class: "trend-guide", y1: TOP, y2: TOP + PLOT, visibility: "hidden"}, picture);
        const dots = ends.map(end => svg("circle", {class: `trend-dot trend-dot-${end.key}`, r: 5}, picture));
        function moveDots(point) {
            ends.forEach((end, index) => {
                dots[index].setAttribute("cx", x(point.time));
                dots[index].setAttribute("cy", y(point[end.key]));
            });
        }
        moveDots(last);

        // Each line is named where it ends. Names that would touch move apart.
        const tall = LINE * 2 + 4;
        const places = ends.map(end => y(end.cents));
        const overlap = tall - (places[1] - places[0]);
        if (overlap > 0) {
            places[0] -= overlap / 2;
            places[1] += overlap / 2;
        }
        const down = Math.max(0, TOP + LINE - 4 - places[0]) - Math.max(0, places[1] + LINE - TOP - PLOT + 6);
        ends.forEach((end, index) => {
            write(picture, end.name, right + PAD + 4, places[index] + down - 3, "start");
            write(picture, money(end.cents), right + PAD + 4, places[index] + down + LINE - 3, "start", "trend-strong");
        });

        drawDates(picture, start.time + DAY, last.time, x);

        listen(host, picture, tip, at => {
            const point = points.reduce((best, next) => Math.abs(x(next.time) - at) < Math.abs(x(best.time) - at) ? next : best);
            guide.setAttribute("x1", x(point.time));
            guide.setAttribute("x2", x(point.time));
            guide.setAttribute("visibility", "visible");
            moveDots(point);
            return {
                title: dateText(point.time, {month: "short", day: "numeric", year: "numeric"}),
                rows: [["Sales so far", point.sales], ["Costs so far", point.kept - point.sales], [point.kept < 0 ? "Loss so far" : "Kept so far", point.kept]],
                x: x(point.time)
            };
        }, () => {
            guide.setAttribute("visibility", "hidden");
            moveDots(last);
        });
    }

    /** Days for a short stretch, the first of each month for a long one, and no more than fit. */
    function drawDates(picture, first, last, x) {
        const dates = [];
        const byMonth = last - first > 75 * DAY;
        if (byMonth) {
            const month = new Date(first);
            if (month.getUTCDate() > 1) month.setUTCMonth(month.getUTCMonth() + 1, 1);
            for (; month.getTime() <= last; month.setUTCMonth(month.getUTCMonth() + 1)) dates.push(month.getTime());
        } else {
            for (let day = first; day <= last; day += DAY) dates.push(day);
        }
        const text = date => dateText(date, byMonth ? {month: "short"} : {month: "short", day: "numeric"});
        const room = widest(picture, dates.map(text)) + 14;
        const every = Math.max(1, Math.ceil(room * (dates.length - 1) / Math.max(1, x(dates.at(-1)) - x(dates[0]))));
        const bottom = TOP + PLOT + LINE + 6;
        let year = "";
        // Counted back from the newest, so the end always has its date.
        dates.filter((_, index) => (dates.length - 1 - index) % every === 0).forEach(date => {
            write(picture, text(date), x(date), bottom, "middle", "trend-faint");
            const its = dateText(date, {year: "numeric"});
            if (its !== year) write(picture, its, x(date), bottom + LINE, "middle", "trend-faint");
            year = its;
        });
        picture.setAttribute("height", bottom + LINE + 6);
    }

    function mount(id, data, drawInto) {
        const host = document.getElementById(id);
        if (!host || host.dataset.trendBound) return;
        host.dataset.trendBound = "true";
        let drawnWidth = 0;

        function draw() {
            if (!host.clientWidth) return;
            drawnWidth = host.clientWidth;
            const picture = svg("svg", {"aria-hidden": "true"});
            const tip = document.createElement("div");
            tip.className = "flow-tip trend-tip";
            tip.hidden = true;
            host.replaceChildren(picture, tip);
            drawInto(host, picture, tip, data);
            host.style.minHeight = "0";
        }

        // Drawing changes the height, so only a new width counts.
        new ResizeObserver(() => {
            if (host.clientWidth !== drawnWidth) draw();
        }).observe(host);
        // Labels are measured, so measure them again once the site's font is in.
        document.fonts.ready.then(draw);
    }

    function initFinanceTrends() {
        const source = document.getElementById("finance-trends-data");
        if (!source) return;
        const {months, days} = JSON.parse(source.textContent);
        mount("finance-months", months, drawMonths);
        mount("finance-total", days, drawTotal);
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initFinanceTrends);
    } else {
        initFinanceTrends();
    }
    document.addEventListener("htmx:afterSettle", initFinanceTrends);
})();
