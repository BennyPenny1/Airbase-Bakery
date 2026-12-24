(function () {
    "use strict";

    function resolveCssColor(varName) {
        var rootStyle = getComputedStyle(document.documentElement);
        var raw = rootStyle.getPropertyValue(varName).trim();
        if (raw && raw.indexOf("var(") === -1 && raw.indexOf("color-mix(") === -1) {
            return raw;
        }
        var probe = document.createElement("span");
        probe.style.display = "none";
        probe.style.color = "var(" + varName + ")";
        document.body.appendChild(probe);
        var computed = getComputedStyle(probe).color;
        probe.remove();
        return computed || raw || "CanvasText";
    }

    function withAlpha(cssColor, alpha) {
        var probe = document.createElement("span");
        probe.style.display = "none";
        probe.style.color = cssColor;
        document.body.appendChild(probe);
        var rgb = getComputedStyle(probe).color;
        probe.remove();
        var match = rgb && rgb.match(/rgba?\(\s*([\d.]+)\s*,\s*([\d.]+)\s*,\s*([\d.]+)/);
        if (match) {
            return "rgba(" + match[1] + ", " + match[2] + ", " + match[3] + ", " + alpha + ")";
        }
        return cssColor;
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

            var primary = resolveCssColor("--color-6");
            var tertiary = resolveCssColor("--color-11");
            var cyan = resolveCssColor("--color-9");
            var orange = resolveCssColor("--color-5");
            var wine = resolveCssColor("--color-12");
            var ink = resolveCssColor("--color-2");
            var muted = resolveCssColor("--ok-muted");
            var success = resolveCssColor("--ok-success");

            Chart.defaults.font.family = fontFamily;
            Chart.defaults.color = muted;

            var palette = {
                primary: primary,
                tertiary: tertiary,
                cyan: cyan,
                orange: orange,
                wine: wine,
                wineBar: withAlpha(wine, 0.78),
                success: success,
                primaryFill: withAlpha(primary, 0.14),
                cyanFill: withAlpha(cyan, 0.24),
                grid: withAlpha(ink, 0.10),
                ink: ink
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
                        { label: "Online sales", data: data.monthly.onlineSales, backgroundColor: palette.primary, borderRadius: 6, stack: "sales" },
                        { label: "Recorded payments", data: data.monthly.manualSales, backgroundColor: palette.tertiary, borderRadius: 6, stack: "sales" },
                        { label: "Total costs", data: data.monthly.costs, backgroundColor: palette.wineBar, borderRadius: 6, stack: "costs" },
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
                            label: "Cumulative sales",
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
                            label: "Cumulative net profit",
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

            function applyLedgerFilter() {
                var selectedType = typeFilter ? typeFilter.value : "all";
                var q = searchInput ? searchInput.value.trim().toLowerCase() : "";
                var isFiltering = selectedType !== "all" || q.length > 0;
                var visibleMatches = 0;
                var totalMatches = 0;

                table.querySelectorAll("[data-ledger-row]").forEach(function (row) {
                    var typeOk = selectedType === "all" || row.dataset.ledgerType === selectedType;
                    var textOk = !q || (row.dataset.ledgerSearch || "").indexOf(q) !== -1;
                    if (typeOk && textOk) {
                        totalMatches++;
                        var shouldShow = isFiltering || expanded || totalMatches <= limit;
                        row.hidden = !shouldShow;
                        if (shouldShow) visibleMatches++;
                    } else {
                        row.hidden = true;
                    }
                });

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
