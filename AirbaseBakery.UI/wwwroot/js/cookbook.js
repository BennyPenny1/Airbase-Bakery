// Cookbook: shows only the recipes that have what was typed in their name or ingredients.
// Sections with a match open while searching, and so does the one a link leads into.
(function () {
    "use strict";

    function openLinked() {
        var card = document.querySelector("[data-cookbook-search]") && location.hash && document.getElementById(location.hash.slice(1));
        var fold = card && card.closest("[data-cookbook-fold]");
        if (!fold || fold.open) return;
        fold.open = true;
        card.scrollIntoView();
    }

    function initCookbook() {
        var search = document.querySelector("[data-cookbook-search]");
        if (!search || search._cookbookBound) return;
        search._cookbookBound = true;
        var none = document.querySelector("[data-cookbook-none]");
        var cards = Array.from(document.querySelectorAll("[data-cookbook-card]"));
        var folds = Array.from(document.querySelectorAll("[data-cookbook-fold]"));
        var openBefore = null; // what was open before the search

        function filter() {
            var words = search.value.trim().toLowerCase().split(/\s+/);
            cards.forEach(function (card) {
                var text = card.textContent.toLowerCase();
                card.hidden = !words.every(function (word) { return text.includes(word); });
            });
            var isSearching = search.value.trim() !== "";
            document.querySelectorAll("[data-cookbook-section]").forEach(function (section) {
                section.hidden = isSearching && !section.querySelector("[data-cookbook-card]:not([hidden])");
            });
            if (isSearching) {
                openBefore = openBefore || folds.filter(function (fold) { return fold.open; });
                folds.forEach(function (fold) { fold.open = !!fold.querySelector("[data-cookbook-card]:not([hidden])"); });
            } else if (openBefore) {
                folds.forEach(function (fold) { fold.open = openBefore.includes(fold); });
                openBefore = null;
            }
            none.textContent = isSearching && cards.every(function (card) { return card.hidden; }) ? "No recipe has that." : "";
        }

        search.addEventListener("input", filter);
        openLinked();
        filter(); // the browser can bring back what was typed
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initCookbook);
    } else {
        initCookbook();
    }
    document.addEventListener("htmx:afterSettle", initCookbook);
    window.addEventListener("hashchange", openLinked);
})();
