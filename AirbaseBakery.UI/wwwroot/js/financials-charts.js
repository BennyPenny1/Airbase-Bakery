(function () {
    "use strict";

    // Colors are read from the theme itself, never from text on the page: contrast settings and dark mode extensions
    // recolor text, which turned the navy almost white.
    var pixel = document.createElement("canvas").getContext("2d", { willReadFrequently: true });

    function themeColor(name, alpha) {
        pixel.clearRect(0, 0, 1, 1);
        pixel.fillStyle = getComputedStyle(document.documentElement).getPropertyValue(name).trim();
        pixel.fillRect(0, 0, 1, 1);
        var rgb = Array.from(pixel.getImageData(0, 0, 1, 1).data).slice(0, 3).join(", ");
        return "rgba(" + rgb + ", " + (alpha || 1) + ")";
    }

    function initFinancialCharts() {
        var dataEl = document.getElementById("financials-chart-data");
        if (!dataEl) return;

        var data = {};
        try {
            data = JSON.parse(dataEl.textContent || "{}");
        } catch (e) {}

        if (window.Chart && data.monthly && data.monthly.labels && data.monthly.labels.length > 0) {
            var usd = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });
            var rootStyle = getComputedStyle(document.documentElement);
            var fontFamily = rootStyle.getPropertyValue("--font-2").trim() || getComputedStyle(document.body).fontFamily || "sans-serif";

            var primary = themeColor("--color-primary");
            var secondary = themeColor("--color-secondary");

            Chart.defaults.font.family = fontFamily;
            Chart.defaults.color = themeColor("--color-muted");
            Chart.defaults.animations.colors = false; // Bars grow in, but never fade in from see-through.

            var palette = {
                primary: primary,
                tertiary: themeColor("--color-primary", 0.55),
                cyan: secondary,
                wineBar: themeColor("--color-error", 0.72),
                promos: themeColor("--color-error", 0.35),
                rewards: themeColor("--color-secondary", 0.5),
                success: secondary,
                primaryFill: themeColor("--color-primary", 0.12),
                cyanFill: themeColor("--color-secondary", 0.16),
                grid: themeColor("--color-primary", 0.14),
                ink: primary
            };

            function makeChart(id, config) {
                var canvas = document.getElementById(id);
                if (!canvas) return;
                var existing = Chart.getChart(canvas);
                if (existing) existing.destroy();
                new Chart(canvas, config);
            }

            makeChart("chart-monthly-pnl", {
                type: "bar",
                data: {
                    labels: data.monthly.labels,
                    datasets: [
                        { label: "Online sales", data: data.monthly.onlineSales, backgroundColor: palette.primary, stack: "sales" },
                        { label: "Recorded payments", data: data.monthly.manualSales, backgroundColor: palette.tertiary, stack: "sales" },
                        { label: "Total costs", data: data.monthly.costs, backgroundColor: palette.wineBar, stack: "costs" },
                        ...(data.monthly.promos.some(Boolean) ? [{ label: "Promos and gifts", data: data.monthly.promos, backgroundColor: palette.promos, stack: "costs" }] : []),
                        ...(data.monthly.rewards.some(Boolean) ? [{ label: "Loyalty rewards", data: data.monthly.rewards, backgroundColor: palette.rewards, stack: "costs" }] : []),
                        {
                            type: "line",
                            label: "Net profit",
                            data: data.monthly.netProfit,
                            borderColor: palette.success,
                            backgroundColor: palette.cyan,
                            pointBackgroundColor: palette.cyan,
                            pointBorderColor: palette.ink,
                            pointBorderWidth: 1.5,
                            borderWidth: 2.5,
                            pointRadius: 4,
                            pointHoverRadius: 6,
                            tension: 0.25
                        }
                    ]
                },
                options: {
                    responsive: true,
                    maintainAspectRatio: false,
                    interaction: { mode: "index", intersect: false },
                    plugins: {
                        legend: { position: "bottom", labels: { boxWidth: 10, usePointStyle: true, padding: 14, color: palette.ink } },
                        tooltip: { callbacks: { label: function (ctx) { return ctx.dataset.label + ": " + usd.format(ctx.parsed.y); } } }
                    },
                    scales: {
                        x: { grid: { display: false } },
                        y: { grid: { color: palette.grid }, ticks: { callback: function (v) { return usd.format(v); } } }
                    }
                }
            });

            makeChart("chart-cumulative-growth", {
                type: "line",
                data: {
                    labels: data.monthly.labels,
                    datasets: [
                        {
                            label: "Sales so far",
                            data: data.monthly.cumulativeRevenue,
                            borderColor: palette.primary,
                            backgroundColor: palette.primaryFill,
                            pointBackgroundColor: palette.primary,
                            pointBorderColor: palette.ink,
                            pointBorderWidth: 1.5,
                            fill: true,
                            borderWidth: 2.5,
                            pointRadius: 3.5,
                            tension: 0.28
                        },
                        {
                            label: "Profit so far",
                            data: data.monthly.cumulativeNet,
                            borderColor: palette.success,
                            backgroundColor: palette.cyanFill,
                            pointBackgroundColor: palette.cyan,
                            pointBorderColor: palette.ink,
                            pointBorderWidth: 1.5,
                            fill: true,
                            borderWidth: 2.5,
                            pointRadius: 3.5,
                            tension: 0.28
                        }
                    ]
                },
                options: {
                    responsive: true,
                    maintainAspectRatio: false,
                    interaction: { mode: "index", intersect: false },
                    plugins: {
                        legend: { position: "bottom", labels: { boxWidth: 10, usePointStyle: true, padding: 14, color: palette.ink } },
                        tooltip: { callbacks: { label: function (ctx) { return ctx.dataset.label + ": " + usd.format(ctx.parsed.y); } } }
                    },
                    scales: {
                        x: { grid: { display: false } },
                        y: { grid: { color: palette.grid }, ticks: { callback: function (v) { return usd.format(v); } } }
                    }
                }
            });
        }

        // Most popular bakes: how many to show
        var popularCount = document.getElementById("popular-count");
        if (popularCount) {
            popularCount.onchange = function () {
                document.querySelectorAll(".popular-bakes li").forEach(function (bake, place) {
                    bake.hidden = place >= Number(popularCount.value);
                });
            };
            popularCount.onchange();
        }

        // Ledger filter + truncation ("Show 15" / "Show all")
        var typeFilter = document.getElementById("ledger-type-filter");
        var searchInput = document.getElementById("ledger-search");
        var table = document.getElementById("ledger-table");
        var toggleBtn = document.getElementById("ledger-toggle-all");
        var countLabel = document.getElementById("ledger-showing-count");
        var truncateBar = document.getElementById("ledger-truncate-bar");

        if (table && !table.dataset.ledgerBound) {
            table.dataset.ledgerBound = "true";
            var limit = Number(table.dataset.initialLimit || 15);
            var expanded = false;
            var older = document.getElementById("ledger-older");

            function applyLedgerFilter() {
                var selectedType = typeFilter ? typeFilter.value : "all";
                var q = searchInput ? searchInput.value.trim().toLowerCase() : "";
                var isFiltering = selectedType !== "all" || q.length > 0;
                if (older && (isFiltering || expanded)) {
                    table.tBodies[0].append(...older.content.querySelectorAll("[data-ledger-row]"));
                    older = null;
                }

                var visibleMatches = 0;
                var totalMatches = 0;

                table.querySelectorAll("[data-ledger-row]").forEach(function (row) {
                    var typeOk = selectedType === "all" || row.dataset.ledgerType === selectedType;
                    var textOk = !q || (row.dataset.ledgerDate + " " + row.textContent.toLowerCase()).indexOf(q) !== -1;
                    if (typeOk && textOk) {
                        totalMatches++;
                        var shouldShow = isFiltering || expanded || totalMatches <= limit;
                        row.hidden = !shouldShow;
                        if (shouldShow) visibleMatches++;
                    } else {
                        row.hidden = true;
                    }
                });

                var nothing = document.getElementById("ledger-nothing");
                if (nothing) nothing.hidden = totalMatches > 0;
                if (truncateBar) {
                    truncateBar.hidden = isFiltering || totalMatches <= limit;
                    if (countLabel) {
                        countLabel.textContent = "Showing " + visibleMatches + " of " + totalMatches + " entries";
                    }
                    if (toggleBtn) {
                        toggleBtn.textContent = expanded ? "Show recent " + limit : "Show all " + totalMatches + " entries";
                    }
                }
            }

            if (typeFilter) typeFilter.addEventListener("change", applyLedgerFilter);
            if (searchInput) searchInput.addEventListener("input", applyLedgerFilter);
            if (toggleBtn) {
                toggleBtn.addEventListener("click", function () {
                    expanded = !expanded;
                    applyLedgerFilter();
                });
            }
        }
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initFinancialCharts);
    } else {
        initFinancialCharts();
    }
    document.addEventListener("htmx:afterSettle", initFinancialCharts);
})();
