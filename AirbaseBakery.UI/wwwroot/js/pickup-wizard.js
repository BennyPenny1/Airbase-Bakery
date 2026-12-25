// The "add a pickup date" page: picks the day, keeps the summary current, and previews the email.
(function () {
    "use strict";

    const money = new Intl.NumberFormat("en-US", {style: "currency", currency: "USD"});
    const pad = (n) => String(n).padStart(2, "0");
    const toIso = (d) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
    const toDate = (iso) => {
        const [year, month, day] = iso.split("-").map(Number);
        return new Date(year, month - 1, day);
    };
    const daysBetween = (from, to) => Math.round((toDate(to) - toDate(from)) / 864e5);
    const addDays = (iso, days) => {
        const date = toDate(iso);
        date.setDate(date.getDate() + days);
        return toIso(date);
    };
    const words = (iso, options) => toDate(iso).toLocaleDateString("en-US", options);
    const plural = (n, one, many) => `${n} ${n === 1 ? one : many || one + "s"}`;
    const wholeNumber = (input) => parseInt(input?.value, 10) || null;
    const list = (text) => (text || "").split(" ").filter(Boolean);

    function start() {
        const form = document.getElementById("pickup-wizard-form");
        if (!form || form.dataset.ready) return;
        form.dataset.ready = "true";

        const byId = (id) => document.getElementById(id);
        const board = byId("wizard-calendar");
        const dateInput = byId("wiz-date");
        const totalInput = byId("wiz-max-rolls");
        const cards = [...form.querySelectorAll("[data-wiz-product]")];
        const today = board.dataset.today;
        const editing = board.dataset.editing === "true";
        const taken = new Set(list(board.dataset.taken));
        const takenIds = list(board.dataset.takenIds);
        const daysOff = new Set(list(board.dataset.off));
        const seasons = list(board.dataset.seasons).map((range) => range.split("/"));
        const buttonText = byId("wiz-submit-label").textContent;

        // The browser ignores <noscript>, but a page swapped in by htmx can still hold its date field.
        board.querySelector("noscript")?.remove();
        dateInput.name = "Input.Date";

        // Wording that follows the chosen day for as long as it still says what the site wrote.
        const longDay = (iso) => words(iso, {weekday: "long", month: "long", day: "numeric"});
        const wording = {
            "wiz-email-subject": (iso) => `Fresh cinnamon rolls open for pickup — ${longDay(iso)}!`,
            "wiz-email-headline": (iso) => `${longDay(iso)} Bake Is Open`
        };
        if (!editing) wording["wiz-title"] = (iso) => `${words(iso, {weekday: "long"})} Bake`;

        // The deadlines keep their distance from the pickup day until the owner sets one.
        const typed = new Set();
        form.addEventListener("input", (event) => typed.add(event.target.id));
        const gaps = {};
        for (const id of ["wiz-cutoff", "wiz-refund-deadline"]) {
            if (dateInput.value && byId(id).value) gaps[id] = Math.max(0, daysBetween(byId(id).value, dateInput.value));
        }

        // The last day to cancel stays the last day to order until the owner sets it apart.
        const cutoff = byId("wiz-cutoff"), cancelBy = byId("wiz-refund-deadline");
        const isSameDay = cutoff.value === cancelBy.value;
        function followCutoff() {
            if (isSameDay && !typed.has(cancelBy.id)) cancelBy.value = cutoff.value;
        }
        cutoff.addEventListener("input", followCutoff);

        const canPick = (iso) => (editing || iso >= today) && !taken.has(iso) && !daysOff.has(iso);

        function chooseDate(iso) {
            if (taken.has(iso)) {
                window.askBakery({
                    title: "You already have a pickup that day.",
                    text: "You can edit it, or pick another day.",
                    actions: [{label: "Edit that one", href: "/Owner/PickupDateWizard/" + takenIds[[...taken].indexOf(iso)]}],
                    cancel: "Pick another day"
                });
            }
            if (!canPick(iso)) return;
            const previous = dateInput.value;
            dateInput.value = iso;
            for (const [id, write] of Object.entries(wording)) {
                if (byId(id).value === (previous ? write(previous) : "")) byId(id).value = write(iso);
            }
            for (const [id, gap] of Object.entries(gaps)) {
                if (typed.has(id)) continue;
                const moved = addDays(iso, -gap);
                byId(id).value = moved < today ? today : moved;
            }
            followCutoff();
            followSeason(iso, false);
            refresh();
            window.markUnsaved(form);
        }

        // A bake steps aside when it isn't in season that day, and comes back if the day changes again. The owner can
        // still tick it, and then it stays.
        function followSeason(iso, isFirst) {
            const season = seasons.find(([from, to]) => iso >= from && iso <= to)?.[2];
            for (const card of cards) {
                const keys = list(card.dataset.seasons);
                const box = card.querySelector("[data-wiz-select]");
                if (box.disabled) continue; // It has no photos yet.
                const keeps = card.dataset.onLineup === "true" && iso === board.dataset.saved;
                const unseen = keys.length > 0 && !keys.includes(season);
                if (isFirst && unseen && box.checked) card.dataset.byHand = "true";
                const out = unseen && !keeps && card.dataset.byHand !== "true";
                if (out && box.checked) card.dataset.wanted = "true";
                box.checked = !out && (box.checked || card.dataset.wanted === "true");
                if (!out) delete card.dataset.wanted;
                card.dataset.offSeason = String(unseen);
                card.querySelector("[data-wiz-off-season]").hidden = !unseen;
            }
        }

        for (const card of cards) {
            card.querySelector("[data-wiz-select]").addEventListener("change", (event) => {
                if (card.dataset.offSeason !== "true") return;
                card.dataset.byHand = String(event.target.checked);
                delete card.dataset.wanted;
            });
        }

        // Hidden fields are switched off, so a forgotten number in one can't block saving.
        function show(element, visible) {
            element.hidden = !visible;
            element.querySelectorAll("input").forEach((input) => input.disabled = !visible);
        }

        function readCard(card) {
            const find = (name) => card.querySelector(`[data-wiz-${name}]`);
            const selected = find("select").checked;
            const onSale = find("sale-toggle").checked;
            const regular = Number(card.dataset.regularCents);
            const total = wholeNumber(totalInput);
            const limit = wholeNumber(find("stock"));
            const sale = Math.round(Number(find("sale-price").value) * 100);
            const goodSale = onSale && sale > 0 && sale < regular;

            card.classList.toggle("is-selected", selected);
            show(find("config"), selected);
            if (selected) {
                show(find("sale-fields"), onSale);
                show(find("vol-fields"), card.querySelector("[data-wiz-vol-mode]:checked")?.value === "custom");
            }
            find("sale-savings").textContent = goodSale
                ? `${money.format((regular - sale) / 100)} off`
                : sale >= regular ? `Must be under ${money.format(regular / 100)}` : "";
            const tooMany = Boolean(total && limit > total);
            find("cap-warning").hidden = !tooMany;
            find("cap-warning").textContent = tooMany ? `You can only make ${total} that day, so ${total} is the most this can sell.` : "";
            find("note").textContent = [limit && `${limit} max`, goodSale && `${money.format(sale / 100)} sale`].filter(Boolean).join(" · ");
            return {selected, limit, name: card.dataset.productName, regular, price: goodSale ? sale : regular, most: wholeNumber(find("max"))};
        }

        function refresh() {
            const iso = dateInput.value;
            const lineup = cards.map(readCard).filter((bake) => bake.selected);
            const total = wholeNumber(totalInput);
            const shown = byId("wiz-published").checked;
            const emailing = byId("wiz-send-email").checked && byId("wiz-send-email").dataset.ready === "true";
            const hours = ["wiz-start-time", "wiz-end-time"].map((id) => byId(id).selectedOptions[0]?.textContent).join(" – ");
            const weeks = Number(form.elements["Input.RepeatWeeks"]?.value || 0) + 1;

            byId("wiz-selected-date-label").textContent = iso
                ? words(iso, {weekday: "long", month: "long", day: "numeric", year: "numeric"}) : "Pick a day";
            byId("wizard-capacity-summary").textContent = plural(lineup.length, "bake") + " chosen";
            byId("wiz-refund-box").hidden = !byId("wiz-allow-refunds").checked;
            byId("wiz-refund-deadline").disabled = !byId("wiz-allow-refunds").checked;
            byId("wiz-email-builder").hidden = !byId("wiz-send-email").checked;
            byId("wiz-send-email").disabled = !shown;
            byId("wiz-summary").textContent = !iso ? "Pick a day to start."
                : lineup.length === 0 ? "Tap at least one bake."
                : [
                    words(iso, {weekday: "short", month: "short", day: "numeric"}) + (weeks > 1 ? ` and the ${plural(weeks - 1, "week")} after` : ""),
                    hours,
                    plural(lineup.length, "bake"),
                    total ? `up to ${total} rolls` : "no roll limit",
                    shown ? emailing && "email goes out now" : "hidden from customers"
                ].filter(Boolean).join(" · ");
            byId("wiz-submit-label").textContent = shown || editing ? buttonText : "Save for later";
            form.querySelectorAll("[data-pick-date]").forEach((chip) => chip.setAttribute("aria-pressed", chip.dataset.pickDate === iso));
            form.querySelectorAll("[data-total]").forEach((chip) => chip.setAttribute("aria-pressed", chip.dataset.total === totalInput.value));
            paintDays();
            previewEmail(iso, hours, lineup);
        }

        function previewEmail(iso, hours, lineup) {
            byId("preview-subject").textContent = byId("wiz-email-subject").value || "(No subject)";
            byId("preview-headline").textContent = byId("wiz-email-headline").value || byId("wiz-email-subject").value;
            byId("preview-body").textContent = byId("wiz-email-body").value;
            byId("preview-cta").textContent = byId("wiz-email-cta").value || "Reserve your rolls";
            byId("preview-pickup-box").hidden = !byId("wiz-inc-info").checked;
            byId("preview-date-line").textContent = byId("wiz-selected-date-label").textContent;
            byId("preview-window-line").textContent = hours;
            byId("preview-menu-block").hidden = !byId("wiz-inc-menu").checked || lineup.length === 0;
            byId("preview-menu-list").replaceChildren(...lineup.map((bake) => {
                const row = document.createElement("div");
                row.className = "d-flex justify-content-between py-1 border-bottom";
                const name = document.createElement("strong");
                name.textContent = bake.name + (bake.most ? ` (up to ${bake.most} each)` : "");
                const price = document.createElement("span");
                price.textContent = money.format(bake.price / 100) + (bake.price < bake.regular ? " · on sale" : "");
                row.append(name, price);
                return row;
            }));
        }

        function paintDays() {
            board.querySelectorAll(".fc-daygrid-day").forEach((cell) => {
                const iso = cell.dataset.date;
                const free = canPick(iso);
                cell.classList.toggle("is-chosen", iso === dateInput.value);
                cell.classList.toggle("is-pickable", free);
                if (free) cell.tabIndex = 0;
            });
        }

        function showPhoto(url) {
            const photo = byId("preview-hero-img");
            photo.hidden = !url;
            if (url) photo.src = url;
            else photo.removeAttribute("src");
        }

        form.addEventListener("click", (event) => {
            const day = event.target.closest("[data-pick-date]");
            if (day) {
                chooseDate(day.dataset.pickDate);
                calendar?.gotoDate(day.dataset.pickDate);
            }
            const amount = event.target.closest("[data-total]");
            if (amount) {
                totalInput.value = amount.dataset.total;
                refresh();
                window.markUnsaved(form);
            }
            const photo = event.target.closest("[data-hero-pick]");
            if (photo) {
                byId("wiz-hero-selected").value = photo.dataset.heroPick;
                form.querySelectorAll("[data-hero-pick]").forEach((b) => b.classList.toggle("is-active", b === photo));
                // An uploaded photo would otherwise still be the one that's sent.
                byId("wiz-hero-upload").value = "";
                byId("wiz-hero-upload").dispatchEvent(new CustomEvent("photo-cleared", {bubbles: true}));
                showPhoto(photo.dataset.heroUrl);
            }
        });
        byId("wiz-hero-upload").addEventListener("change", (event) => {
            if (!event.target.files[0]) return;
            showPhoto(URL.createObjectURL(event.target.files[0]));
            form.querySelectorAll("[data-hero-pick]").forEach((b) => b.classList.remove("is-active"));
        });
        board.addEventListener("keydown", (event) => {
            const cell = event.target.closest(".fc-daygrid-day");
            if (cell && (event.key === "Enter" || event.key === " ")) {
                event.preventDefault();
                chooseDate(cell.dataset.date);
            }
        });
        form.addEventListener("input", refresh);
        form.addEventListener("change", refresh);

        // The browser can't point at a mistake inside a closed section, so open it first.
        form.addEventListener("invalid", (event) => {
            for (let box = event.target.closest("details"); box; box = box.parentElement.closest("details")) box.open = true;
        }, true);

        const calendar = window.FullCalendar && new FullCalendar.Calendar(board, {
            initialView: "dayGridMonth",
            initialDate: dateInput.value || today,
            height: "auto",
            fixedWeekCount: false,
            headerToolbar: {left: "title", center: "", right: "prev,next"},
            events: [...taken].map((d) => ({start: d, title: "Pickup", display: "background"}))
                .concat([...daysOff].map((d) => ({start: d, title: "Off", display: "background"}))),
            datesSet: paintDays,
            dateClick: (info) => chooseDate(info.dateStr)
        });
        calendar?.render();
        if (dateInput.value) followSeason(dateInput.value, true);
        refresh();
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", start);
    else start();
    document.addEventListener("htmx:afterSettle", start);
})();
