/*
 * A long table, a page at a time: <section data-grid id="..."> with a table and a pager, and maybe a filter and a search.
 * Rows carry what they sort by as data-*, and what the filter matches in data-kind ("Purchase|Cost missing").
 * The search reads the row's text, or data-words when the row is made of boxes to type in.
 * A .data-grid__measure in a row is a bar that follows whatever the table is sorted by. DESIGN.md has the whole recipe.
 */
(function () {
    "use strict";

    function init() {
        document.querySelectorAll("[data-grid]:not([data-grid-ready])").forEach(function (grid) {
            var table = grid.querySelector("table[data-page-size]");
            if (table) setUp(grid, table);
        });
    }

    function setUp(grid, table) {
        grid.dataset.gridReady = "";
        var keptAs = "grid-" + grid.id;
        var smallest = Number(table.dataset.pageSize);
        var size = smallest;
        var sizeKey = "grid-size-" + grid.id;
        var body = table.tBodies[0];
        var filter = grid.querySelector("[data-grid-filter]");
        var search = grid.querySelector("[data-grid-search]");
        var pager = grid.querySelector("[data-grid-pager]");
        var sizes = pager.querySelector("[data-grid-size]");
        var older = grid.querySelector("[data-grid-older]");
        var rows = Array.from(body.rows).concat(Array.from(older.content.querySelector("tbody").rows));
        var chosen = table.querySelector("th[aria-sort]");
        var view = {kind: "", find: "", sort: chosen.querySelector("[data-sort]").dataset.sort, down: chosen.getAttribute("aria-sort") !== "ascending", page: 0};
        var found = rows;
        grid.gridRows = rows; // also the ones on other pages

        // How many she likes to see at once, kept for each table.
        try { sizes.value = localStorage.getItem(sizeKey) || smallest; } catch (_) { /* private mode */ }
        if (sizes.selectedIndex < 0) sizes.value = smallest;
        size = Number(sizes.value);

        // Saving or deleting something in the table loads the page again; it opens on the same view.
        var kept = JSON.parse(sessionStorage.getItem(keptAs) || "null");
        sessionStorage.removeItem(keptAs);
        if (kept && Date.now() - kept.at < 15000) {
            view = kept.view;
            if (filter) {
                filter.value = view.kind;
                if (filter.selectedIndex < 0) filter.value = view.kind = "";
            }
            if (search) search.value = view.find;
        }
        grid.addEventListener("submit", function () {
            sessionStorage.setItem(keptAs, JSON.stringify({at: Date.now(), view: view}));
        });

        // A form around the whole table sends every page of it, not only the one that shows.
        grid.addEventListener("submit", function (event) {
            if (!event.target.contains(table)) return;
            rows.forEach(function (row) {
                if (row.isConnected) return;
                row.hidden = true;
                body.append(row);
            });
        }, true);

        function wordsOf(row) {
            if (row.words === undefined) {
                row.words = (row.dataset.words || (row.dataset.date || "") + " " + Array.from(row.cells).map(function (cell) {
                    var fold = cell.querySelector("details");
                    return fold ? cell.textContent.replace(fold.textContent, "") : cell.textContent;
                }).join(" ")).toLowerCase();
            }
            return row.words;
        }

        // Numbers as numbers, the rest as words. What isn't known (blank) comes last either way.
        function compare(a, b) {
            var first = a.dataset[view.sort], second = b.dataset[view.sort];
            if (!first || !second) return !first - !second;
            var difference = Number(first) - Number(second);
            var result = Number.isNaN(difference) ? first.localeCompare(second) : difference;
            return view.down ? -result : result;
        }

        function arrange() {
            var words = view.find.trim().toLowerCase();
            found = rows.filter(function (row) {
                return (!view.kind || row.dataset.kind.split("|").includes(view.kind)) && (!words || wordsOf(row).includes(words));
            }).sort(compare);
            table.parentElement.style.minHeight = "";
            showBars();
            show();
        }

        function showBars() {
            var amounts = rows.map(function (row) { return Number(row.dataset[view.sort] || 0); });
            var most = Math.max.apply(null, amounts);
            grid.classList.toggle("has-no-measure", Number.isNaN(most));
            rows.forEach(function (row, place) {
                var bar = row.querySelector(".data-grid__measure");
                if (!bar) return;
                bar.style.width = (most > 0 ? Math.max(0, amounts[place]) * 100 / most : 0) + "%";
                bar.classList.toggle("is-most", most > 0 && amounts[place] === most);
            });
        }

        function show() {
            var last = Math.max(0, Math.ceil(found.length / size) - 1);
            view.page = Math.min(Math.max(view.page, 0), last);
            var start = view.page * size;
            rows.forEach(function (row) { row.hidden = false; });
            body.replaceChildren.apply(body, found.slice(start, start + size));
            pager.hidden = rows.length <= smallest && found.length > 0;
            sizes.parentElement.hidden = found.length <= smallest;
            pager.querySelector("[data-grid-count]").textContent = found.length
                ? (start + 1) + "–" + Math.min(start + size, found.length) + " of " + found.length.toLocaleString("en-US")
                : "Nothing matches.";
            pager.querySelector("[data-grid-page]").textContent = "Page " + (view.page + 1) + " of " + (last + 1);
            pager.querySelectorAll("[data-turn]").forEach(function (button) {
                button.setAttribute("aria-disabled", String(view.page === (button.classList.contains("is-back") ? 0 : last)));
                button.parentElement.hidden = last === 0;
            });
            table.querySelectorAll("[data-sort]").forEach(function (button) {
                var head = button.closest("th");
                if (button.dataset.sort === view.sort) head.setAttribute("aria-sort", view.down ? "descending" : "ascending");
                else head.removeAttribute("aria-sort");
            });
            var column = table.querySelector("[aria-sort]").cellIndex;
            Array.from(body.rows).forEach(function (row) {
                Array.from(row.cells).forEach(function (cell, place) { cell.classList.toggle("is-sorted", place === column); });
            });
        }

        function change(what) {
            Object.assign(view, what, {page: 0});
            arrange();
        }

        if (filter) filter.addEventListener("change", function () { change({kind: filter.value}); });
        if (search) search.addEventListener("input", function () { change({find: search.value}); });
        table.tHead.addEventListener("click", function (event) {
            var button = event.target.closest("[data-sort]");
            if (!button) return;
            var key = button.dataset.sort;
            change({sort: key, down: view.sort === key ? !view.down : button.dataset.first === "biggest"});
        });
        // In a table with boxes to type in, this isn't something to save.
        sizes.addEventListener("input", function (event) { event.stopPropagation(); });
        sizes.addEventListener("change", function (event) {
            event.stopPropagation();
            var first = view.page * size;
            size = Number(sizes.value);
            view.page = Math.floor(first / size); // the row at the top stays in sight
            table.parentElement.style.minHeight = "";
            try { localStorage.setItem(sizeKey, sizes.value); } catch (_) { /* private mode: only until the page closes */ }
            show();
        });
        pager.addEventListener("click", function (event) {
            var button = event.target.closest("[data-turn]");
            if (!button || button.getAttribute("aria-disabled") === "true") return;
            // A short last page keeps the height, so the buttons stay under the pointer.
            table.parentElement.style.minHeight = table.parentElement.offsetHeight + "px";
            view.page += button.dataset.turn === "back" ? -1 : 1;
            show();
        });
        document.querySelectorAll("[data-grid-show][href='#" + grid.id + "']").forEach(function (link) {
            link.addEventListener("click", function () {
                filter.value = link.dataset.gridShow;
                if (search) search.value = "";
                change({kind: filter.value, find: ""});
            });
        });

        // Something typed wrong may be on another page than the first.
        function isWrong(row) { return row.querySelector(".field-validation-error") !== null; }
        var hasWrong = rows.some(isWrong);
        if (hasWrong) {
            view.kind = view.find = "";
            if (filter) filter.value = "";
            if (search) search.value = "";
        }

        arrange();
        if (hasWrong) {
            view.page = Math.floor(found.findIndex(isWrong) / size);
            show();
        }

        // A link to one row (#order-12) opens the page it is on.
        function openLinked() {
            var name = CSS.escape(location.hash.slice(1));
            var place = name ? found.findIndex(function (row) { return row.matches("#" + name) || row.querySelector("#" + name); }) : -1;
            if (place < 0) return;
            view.page = Math.floor(place / size);
            show();
            found[place].scrollIntoView({block: "center"});
        }

        if (!kept) openLinked();
        window.addEventListener("hashchange", openLinked);
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", init);
    else init();
    document.addEventListener("htmx:afterSettle", init);
})();
