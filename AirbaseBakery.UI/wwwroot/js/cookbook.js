// Cookbook: shows only the recipes that have what was typed in their name or ingredients.
(function () {
    "use strict";

    function initCookbook() {
        var search = document.querySelector("[data-cookbook-search]");
        if (!search || search._cookbookBound) return;
        search._cookbookBound = true;
        var none = document.querySelector("[data-cookbook-none]");
        var cards = Array.from(document.querySelectorAll("[data-cookbook-card]"));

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
            none.textContent = isSearching && cards.every(function (card) { return card.hidden; }) ? "No recipe has that." : "";
        }

        search.addEventListener("input", filter);
        filter(); // the browser can bring back what was typed
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initCookbook);
    } else {
        initCookbook();
    }
    document.addEventListener("htmx:afterSettle", initCookbook);
})();
