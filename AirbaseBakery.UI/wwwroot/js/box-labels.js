// Box labels: chooses which to print, and splits an order over boxes by dragging or with the buttons.
(function () {
    "use strict";

    function initLabels() {
        var printButton = document.querySelector("[data-labels-print]");
        if (!printButton || printButton._labelsBound) return;
        printButton._labelsBound = true;

        var picks = Array.from(document.querySelectorAll("[data-label-pick]"));
        var all = document.querySelector("[data-labels-all]");

        function countPicks() {
            var count = picks.filter(function (pick) { return pick.checked; }).length;
            picks.forEach(function (pick) { pick.closest("li").classList.toggle("is-off", !pick.checked); });
            printButton.textContent = "Print " + count + (count === 1 ? " label" : " labels");
            // A label printed halfway through splitting would be the old one.
            var isSplitting = document.querySelector("[data-packer]:not([hidden])") !== null;
            printButton.disabled = count === 0 || isSplitting;
            printButton.title = isSplitting ? "Save the boxes first" : "";
            all.textContent = count === 0 ? "Tick all" : "Untick all";
        }

        picks.forEach(function (pick) { pick.addEventListener("change", countPicks); });
        all.addEventListener("click", function () {
            var on = picks.every(function (pick) { return !pick.checked; });
            picks.forEach(function (pick) { pick.checked = on; });
            countPicks();
        });
        countPicks();
        document.querySelectorAll("[data-box-order]").forEach(function (order) { initPacker(order, countPicks); });

        // From "Print all labels" on a pickup date's orders. Taken out of the address, so going back or refreshing doesn't print again.
        if (printButton.dataset.printNow === "true") {
            printButton.dataset.printNow = "false";
            var address = new URL(location.href);
            address.searchParams.delete("print");
            history.replaceState(history.state, "", address);
            document.fonts.ready.then(function () { if (!printButton.disabled) window.print(); });
        }
    }

    function initPacker(order, updatePrint) {
        var open = order.querySelector("[data-boxes-open]");
        var form = order.querySelector("[data-packer]");
        if (!open) return;
        var labels = order.querySelector("[data-labels]");
        var pile = form.querySelector("[data-pile] [data-drop]");
        var shelf = form.querySelector("[data-packer-boxes]");
        var status = form.querySelector("[data-packer-status]");
        var items = JSON.parse(form.dataset.items);
        var boxes = []; // for each box, how many of each item are in it: {itemId: quantity}

        function reset() {
            boxes = JSON.parse(form.dataset.boxes).map(function (box) {
                return Object.fromEntries(box.map(function (item) { return [item.id, item.quantity]; }));
            });
            while (boxes.length < 2) boxes.push({});
        }

        function left(item) {
            return boxes.reduce(function (sum, box) { return sum - (box[item.id] || 0); }, item.quantity);
        }

        function put(box, id, quantity) {
            box[id] = (box[id] || 0) + quantity;
            if (box[id] <= 0) delete box[id];
        }

        function changed() {
            window.markUnsaved(form);
            render();
        }

        function button(text, key, run) {
            var made = document.createElement("button");
            made.type = "button";
            made.className = "btn btn-outline-primary btn-sm";
            made.textContent = text;
            made.dataset.key = key;
            made.addEventListener("click", run);
            return made;
        }

        function itemRow(item, quantity, box, index) {
            var row = document.getElementById("pack-item").content.firstElementChild.cloneNode(true);
            row.dataset.item = item.id;
            row.querySelector("[data-item-name]").textContent = item.name;
            row.querySelector("[data-item-count]").textContent = quantity;
            row.querySelector("[data-item-steps]").hidden = !box;
            if (!box) return row;
            [["[data-less]", -1, "One less "], ["[data-more]", 1, "One more "]].forEach(function (step) {
                var control = row.querySelector(step[0]);
                control.dataset.key = index + step[0] + item.id;
                control.setAttribute("aria-label", step[2] + item.name + " in box " + (index + 1));
                control.disabled = step[1] > 0 && left(item) === 0;
                control.addEventListener("click", function () {
                    put(box, item.id, step[1]);
                    changed();
                });
            });
            return row;
        }

        function boxCard(box, index) {
            var card = document.getElementById("pack-box").content.firstElementChild.cloneNode(true);
            card.querySelector("[data-box-name]").textContent = "Box " + (index + 1);
            var remove = card.querySelector("[data-box-remove]");
            remove.setAttribute("aria-label", "Remove box " + (index + 1));
            remove.hidden = boxes.length === 1;
            remove.addEventListener("click", function () {
                boxes.splice(index, 1);
                changed();
                form.querySelector("[data-box-add]").focus();
            });
            var list = card.querySelector("[data-drop]");
            var adds = card.querySelector("[data-box-adds]");
            items.forEach(function (item) {
                if (box[item.id]) {
                    list.append(itemRow(item, box[item.id], box, index));
                } else if (left(item) > 0) {
                    adds.append(button("+ " + item.name, index + "add" + item.id, function () {
                        put(box, item.id, 1);
                        changed();
                    }));
                }
            });
            if (items.some(function (item) { return left(item) > 0; })) {
                adds.append(button("Put the rest here", index + "rest", function () {
                    items.forEach(function (item) { put(box, item.id, left(item)); });
                    changed();
                }));
            }
            makeDroppable(list, box);
            return card;
        }

        function render() {
            var focused = form.contains(document.activeElement) ? document.activeElement.dataset.key : null;
            pile.replaceChildren.apply(pile, items.filter(function (item) { return left(item) > 0; }).map(function (item) { return itemRow(item, left(item)); }));
            shelf.replaceChildren.apply(shelf, boxes.map(boxCard));
            status.textContent = pile.children.length === 0 ? "\u2713 Everything is in a box." : "";
            // The buttons are made again each time, so the one just pressed gets its focus back.
            var again = focused && Array.from(form.querySelectorAll("[data-key]")).find(function (control) { return control.dataset.key === focused && !control.disabled; });
            if (again) again.focus();
        }

        /* Dragging takes all of a flavor along. The minus and plus then share it out. */
        function makeDroppable(list, box) {
            list._box = box;
            if (!window.Sortable || window.Sortable.get(list)) return;
            window.Sortable.create(list, {
                group: form.action,
                sort: false,
                animation: 120,
                draggable: "[data-item]",
                filter: "button",
                preventOnFilter: false,
                delay: 150,
                delayOnTouchOnly: true,
                ghostClass: "sorting-ghost",
                onStart: function () { form.classList.add("is-dragging"); },
                onEnd: function (event) {
                    form.classList.remove("is-dragging");
                    if (event.from === event.to) return;
                    var item = items.find(function (one) { return String(one.id) === event.item.dataset.item; });
                    var quantity = event.from._box ? event.from._box[item.id] : left(item);
                    if (event.from._box) put(event.from._box, item.id, -quantity);
                    if (event.to._box) put(event.to._box, item.id, quantity);
                    event.item.remove();
                    changed();
                }
            });
        }

        function show(isOpen) {
            form.hidden = !isOpen;
            labels.hidden = isOpen;
            open.hidden = isOpen;
            open.setAttribute("aria-expanded", String(isOpen));
            updatePrint();
        }

        makeDroppable(pile, null);
        open.addEventListener("click", function () {
            reset();
            render();
            show(true);
        });
        form.querySelector("[data-boxes-cancel]").addEventListener("click", function () {
            form._unsaved = false;
            show(false);
            open.focus();
        });
        form.querySelector("[data-box-add]").addEventListener("click", function () {
            boxes.push({});
            changed();
        });
        var clear = form.querySelector("[data-boxes-clear]");
        if (clear) {
            clear.addEventListener("click", function () {
                boxes = [];
                form.requestSubmit();
            });
        }
        form.addEventListener("submit", function () {
            form.elements.boxes.value = JSON.stringify(boxes.map(function (box) {
                return Object.keys(box).map(function (id) { return {id: Number(id), quantity: box[id]}; });
            }));
        });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initLabels);
    } else {
        initLabels();
    }
    document.addEventListener("htmx:afterSettle", initLabels);
})();
