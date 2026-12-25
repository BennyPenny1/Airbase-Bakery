// Draws "Where the money goes" on the owner's Financials page from the data MoneyFlow.cs puts beside it.
// Colors go into the SVG as CSS variables, so the browser works them out and they always match the theme.
(function () {
    "use strict";

    const BAR = 10;
    const MIN_BAR = 4;
    const GAP = 18;
    const LINE = 17;
    const PAD = 8;
    const FULL_HEIGHT = 400;
    const NARROW = 700;

    function svg(name, attributes, parent) {
        const element = document.createElementNS("http://www.w3.org/2000/svg", name);
        for (const key in attributes) element.setAttribute(key, attributes[key]);
        if (parent) parent.append(element);
        return element;
    }

    const sum = (items, value) => items.reduce((total, item) => total + value(item), 0);

    /** Copies the data for one drawing. A narrow one leaves out the nodes marked for it and joins their neighbors. */
    function read(data, narrow) {
        const nodes = data.nodes.map(node => ({...node}));
        let links = data.links.map(link => ({...link, from: nodes[link.from], to: nodes[link.to]}));
        for (const node of narrow ? nodes.filter(item => item.foldWhenNarrow) : []) {
            const before = links.filter(link => link.to === node);
            const after = links.filter(link => link.from === node);
            // One of the two sides is a single link, so the smaller amount is exactly what passes through.
            const joined = before.flatMap(a => after.map(b => ({...(a.cents < b.cents ? a : b), from: a.from, to: b.to})));
            links = links.filter(link => link.from !== node && link.to !== node).concat(joined);
        }
        // Ribbons leave and arrive in the order of the bars, so they don't cross.
        links.sort((a, b) => nodes.indexOf(a.from) - nodes.indexOf(b.from) || nodes.indexOf(a.to) - nodes.indexOf(b.to));
        return {nodes: nodes.filter(node => links.some(link => link.from === node || link.to === node)), links};
    }

    /** Puts each node one column after the nodes it gets money from; one that gets none sits just before its target. */
    function toColumns(nodes, links) {
        for (const node of nodes) {
            node.column = Math.max(-1, ...links.filter(link => link.to === node).map(link => link.from.column)) + 1;
        }
        for (const node of nodes) {
            if (!links.some(link => link.to === node)) {
                node.column = links.find(link => link.from === node).to.column - 1;
            }
        }
        const count = Math.max(...nodes.map(node => node.column)) + 1;
        return Array.from({length: count}, (_, column) => nodes.filter(node => node.column === column));
    }

    function initFinanceFlow() {
        const host = document.getElementById("finance-flow");
        const source = document.getElementById("finance-flow-data");
        if (!host || !source || host.dataset.flowBound) return;
        host.dataset.flowBound = "true";
        const data = JSON.parse(source.textContent);
        let drawnWidth = 0;

        function draw() {
            const width = host.clientWidth;
            if (!width) return;
            drawnWidth = width;

            const narrow = width < NARROW;
            const {nodes, links} = read(data, narrow);
            const columns = toColumns(nodes, links);
            const last = columns.length - 1;
            const picture = svg("svg", {});
            const tip = document.createElement("div");
            tip.className = "flow-tip";
            tip.hidden = true;
            host.replaceChildren(picture, tip);

            const ruler = svg("text", {}, picture);
            function fits(text, room, className) {
                ruler.setAttribute("class", className);
                ruler.textContent = text;
                return ruler.getComputedTextLength() <= room;
            }

            /** A name on one line, or two when it is long. What still doesn't fit ends in three dots. */
            function nameLines(name, room) {
                const lines = [""];
                for (const word of name.split(/\s+/)) {
                    const longer = (lines.at(-1) + " " + word).trim();
                    if (lines.length === 2 || !lines[0] || fits(longer, room, "")) {
                        lines[lines.length - 1] = longer;
                    } else {
                        lines.push(word);
                    }
                }
                return lines.map(line => {
                    if (fits(line, room, "")) return line;
                    while (line && !fits(line + "…", room, "")) line = line.slice(0, -1).trimEnd();
                    return line + "…";
                });
            }

            // After Sales, two columns of labels share the space, so a wide picture gives it more.
            const places = last === 3 ? [0, 0.27, 0.67, 1] : last === 2 ? [0, narrow ? 0.5 : 0.4, 1] : [0, 1];
            const left = column => places[column] * (width - BAR);
            for (const node of nodes) {
                node.x = left(node.column);
                // The total in the middle has ribbons on both sides, so its label goes on top.
                node.side = node.column > 0 && node.column < last && (narrow || node === columns[1][0]) ? "above"
                    : node.column < 2 && node.column < last ? "right" : "left";
            }
            for (const node of nodes) {
                const beside = node.side === "left" ? node.column - 1 : node.column + 1;
                const facing = {left: "right", right: "left"}[node.side];
                const space = Math.abs(left(beside) - node.x) - BAR;
                const room = (columns[beside].some(other => other.side === facing) ? space / 2 : space) - PAD * 1.5;
                const amount = `${node.amount} ${node.share}`;
                node.lines = [
                    ...nameLines(node.label, room).map(text => ({text, className: ""})),
                    ...(fits(amount, room, "flow-amount")
                        ? [{text: node.amount, share: node.share, className: "flow-amount"}]
                        : [{text: node.amount, className: "flow-amount"}, {text: node.share, className: ""}])
                ];
                node.labelHeight = node.lines.length * LINE;
            }
            ruler.remove();

            const whole = Math.max(...columns.map(column => sum(column, node => node.cents)));
            // Every column starts level, under the total's own label when that sits above its bar.
            const head = Math.max(0, ...nodes.filter(node => node.side === "above").map(node => node.labelHeight + PAD));
            for (const node of nodes) {
                node.height = Math.max(MIN_BAR, node.cents / whole * FULL_HEIGHT);
                node.slot = node.side === "above" ? node.height : Math.max(node.height, node.labelHeight);
            }
            const tall = column => sum(column, node => node.slot) + GAP * (column.length - 1);
            const height = head + Math.max(...columns.map(tall));
            picture.setAttribute("height", height);
            host.style.minHeight = "0";

            columns.forEach((column, index) => {
                let top = head;
                if (index === 3) {
                    // The kinds of cost fan out level with their total.
                    const total = links.find(link => link.to === column[0]).from;
                    top = Math.max(0, Math.min(total.y + (total.height - tall(column)) / 2, height - tall(column)));
                }
                for (const node of column) {
                    node.y = top + (node.slot - node.height) / 2;
                    top += node.slot + GAP;
                }
            });

            function clear() {
                picture.classList.remove("is-lit");
                picture.querySelectorAll(".is-on").forEach(element => element.classList.remove("is-on"));
                tip.hidden = true;
            }

            function light(event, title, {amount, share}, elements) {
                clear();
                picture.classList.add("is-lit");
                for (const element of elements) element.classList.add("is-on");
                const figures = document.createElement("strong");
                figures.textContent = `${amount} (${share} of ${data.shareOf})`;
                tip.replaceChildren(title, figures);
                tip.hidden = false;
                const box = host.getBoundingClientRect();
                const x = event.clientX - box.left - tip.offsetWidth / 2;
                const y = event.clientY - box.top;
                tip.style.left = Math.max(0, Math.min(x, width - tip.offsetWidth)) + "px";
                tip.style.top = (y > tip.offsetHeight ? y - tip.offsetHeight - 14 : y + 22) + "px";
            }

            // A mouse lights what it points at; a finger lights what it taps, until it taps an empty spot.
            function listen(element, show) {
                element.addEventListener("pointermove", event => {
                    if (event.pointerType === "mouse") show(event);
                });
                element.addEventListener("click", show);
            }
            picture.addEventListener("pointerover", event => {
                if (event.target === picture) clear();
            });
            picture.addEventListener("pointerleave", event => {
                if (event.pointerType === "mouse") clear();
            });

            const colors = svg("defs", {}, picture);
            const used = new Map();
            /** The next free stretch of a node's bar, on the side where a link touches it. */
            function stretch(node, side, cents) {
                const key = nodes.indexOf(node) + side;
                const from = used.get(key) || 0;
                used.set(key, from + cents);
                return [from, from + cents].map(at => node.y + node.height * at / node.cents);
            }

            links.forEach((link, index) => {
                const x1 = link.from.x + BAR;
                const x2 = link.to.x;
                const bend = (x1 + x2) / 2;
                const [top1, bottom1] = stretch(link.from, "out", link.cents);
                const [top2, bottom2] = stretch(link.to, "in", link.cents);
                const fade = svg("linearGradient", {id: "flow-fade-" + index, gradientUnits: "userSpaceOnUse", x1, x2, y1: 0, y2: 0}, colors);
                svg("stop", {offset: "0"}, fade).style.stopColor = link.from.color;
                svg("stop", {offset: "0.5"}, fade).style.stopColor = link.to.color;
                link.element = svg("path", {
                    class: "flow-ribbon",
                    fill: `url(#flow-fade-${index})`,
                    d: `M${x1} ${top1}C${bend} ${top1} ${bend} ${top2} ${x2} ${top2}V${bottom2}C${bend} ${bottom2} ${bend} ${bottom1} ${x1} ${bottom1}Z`
                }, picture);
            });

            for (const node of nodes) {
                node.element = svg("g", {class: "flow-node"}, picture);
                svg("rect", {x: node.x, y: node.y, width: BAR, height: node.height}, node.element).style.fill = node.color;
                const x = {right: node.x + BAR + PAD, left: node.x - PAD, above: node.x + BAR / 2}[node.side];
                const top = node.side === "above" ? node.y - PAD - node.labelHeight : node.y + (node.height - node.labelHeight) / 2;
                const anchor = {right: "start", left: "end", above: "middle"}[node.side];
                const spill = node.side !== "above" && node.labelHeight > node.height ? " flow-spill" : "";
                node.lines.forEach((line, index) => {
                    const text = svg("text", {class: line.className + spill, x, y: top + LINE * index + 13, "text-anchor": anchor}, node.element);
                    text.textContent = line.text;
                    if (line.share) svg("tspan", {class: "flow-share", dx: 5}, text).textContent = line.share;
                });
            }

            const parts = link => [link.element, link.from.element, link.to.element];
            for (const link of links) {
                listen(link.element, event => light(event, `${link.from.label} → ${link.to.label}`, link, parts(link)));
            }
            for (const node of nodes) {
                const joined = links.filter(link => link.from === node || link.to === node);
                listen(node.element, event => light(event, node.label, node, joined.flatMap(parts)));
            }
        }

        // Drawing changes the height, so only a new width counts.
        new ResizeObserver(() => {
            if (host.clientWidth !== drawnWidth) draw();
        }).observe(host);
        // Labels are measured, so measure them again once the site's font is in.
        document.fonts.ready.then(draw);
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initFinanceFlow);
    } else {
        initFinanceFlow();
    }
    document.addEventListener("htmx:afterSettle", initFinanceFlow);
})();
