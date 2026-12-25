(function () {
    "use strict";

    // Colors are read from the theme itself, never from text on the page: contrast settings and dark mode extensions
    // recolor text, which turned the navy almost white.
    var pixel = document.createElement("canvas").getContext("2d", { willReadFrequently: true });

    /** Canvas can't read CSS variables, so an element works the color out. */
    function resolve(color) {
        var probe = document.createElement("i");
        probe.hidden = true;
        probe.style.color = color.startsWith("--") ? "var(" + color + ")" : color;
        probe.style.forcedColorAdjust = "none";
        document.body.append(probe);
        var found = getComputedStyle(probe).color;
        probe.remove();
        return found;
    }

    function themeColor(name, alpha) {
        pixel.clearRect(0, 0, 1, 1);
        pixel.fillStyle = resolve(name);
        pixel.fillRect(0, 0, 1, 1);
        var rgb = Array.from(pixel.getImageData(0, 0, 1, 1).data).slice(0, 3).join(", ");
        return "rgba(" + rgb + ", " + (alpha || 1) + ")";
    }

    /** The theme color mixed with paper or black, solid, so bars don't show what is behind them. */
    function shade(name, percent, other) {
        return themeColor("color-mix(in srgb, var(" + name + ") " + percent + "%, " + (other || "var(--color-surface)") + ")");
    }

    var usd = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });

    /** Axis amounts: $500, $4K, $12.5K. */
    function shortMoney(value) {
        var size = Math.abs(value);
        var text = size >= 1000 ? "$" + Number((size / 1000).toFixed(1)) + "K" : "$" + Number(size.toFixed(2));
        return value < 0 ? "−" + text : text;
    }

    function drawCharts(monthly) {
        var ink = themeColor("--color-primary");
        var paper = themeColor("--color-surface");
        var accent = themeColor("--color-secondary");
        var faint = themeColor("--color-primary", 0.1);

        Chart.defaults.font.family = getComputedStyle(document.documentElement).getPropertyValue("--font-2").trim() || "sans-serif";
        Chart.defaults.color = themeColor("--color-muted");
        Chart.defaults.animations.colors = false; // Bars grow in, but never fade in from see-through.
        if (matchMedia("(prefers-reduced-motion: reduce)").matches) Chart.defaults.animation = false;

        var alone = monthly.labels.length === 1; // One month sits in the middle, with room for its amounts.

        /** A thin line through the month being pointed at. */
        var guide = {
            id: "guide",
            beforeDatasetsDraw: function (chart) {
                var active = chart.getActiveElements()[0];
                if (!active) return;
                var area = chart.chartArea;
                chart.ctx.fillStyle = themeColor("--color-primary", 0.35);
                chart.ctx.fillRect(Math.round(active.element.x), area.top, 1, area.bottom - area.top);
            }
        };

        /** Writes the newest amount at the end of each line. */
        var endValues = {
            id: "endValues",
            afterDatasetsDraw: function (chart) {
                var ctx = chart.ctx;
                var lastY = null;
                chart.data.datasets.forEach(function (dataset, index) {
                    var point = chart.getDatasetMeta(index).data.at(-1);
                    if (!chart.isDatasetVisible(index) || !point || lastY !== null && Math.abs(point.y - lastY) < 34) return;
                    lastY = point.y;
                    ctx.save();
                    ctx.font = "700 12px " + Chart.defaults.font.family;
                    ctx.textAlign = alone ? "center" : "right";
                    ctx.lineWidth = 4;
                    ctx.lineJoin = "round";
                    ctx.strokeStyle = paper;
                    ctx.fillStyle = ink;
                    var text = usd.format(dataset.data.at(-1));
                    ctx.strokeText(text, point.x + (alone ? 0 : 4), point.y - 12);
                    ctx.fillText(text, point.x + (alone ? 0 : 4), point.y - 12);
                    ctx.restore();
                });
            }
        };

        function options(more) {
            return {
                responsive: true,
                maintainAspectRatio: false,
                interaction: { mode: "index", intersect: false },
                layout: { padding: { top: more.top || 0, right: 6 } },
                plugins: {
                    legend: {
                        position: "bottom",
                        labels: {
                            boxWidth: 10,
                            boxHeight: 10,
                            padding: 14,
                            generateLabels: function (chart) {
                                return chart.data.datasets.map(function (dataset, index) {
                                    return {
                                        text: dataset.label, datasetIndex: index, hidden: !chart.isDatasetVisible(index),
                                        fillStyle: dataset.key, strokeStyle: dataset.key, lineWidth: 0, fontColor: ink
                                    };
                                });
                            }
                        }
                    },
                    tooltip: {
                        backgroundColor: ink, titleColor: paper, bodyColor: paper, borderColor: paper, borderWidth: 1, cornerRadius: 0, padding: 12, bodySpacing: 5,
                        boxWidth: 9, boxHeight: 9, boxPadding: 6,
                        filter: function (item) { return Boolean(item.raw); },
                        callbacks: {
                            label: function (item) {
                                // Costs are drawn below the line, but a cost is still a plain amount.
                                return item.dataset.label + ": " + usd.format(item.dataset.isCost ? -item.raw : item.raw);
                            },
                            labelColor: function (item) {
                                return { backgroundColor: item.dataset.key, borderColor: paper, borderWidth: 1 };
                            }
                        }
                    }
                },
                scales: {
                    x: {
                        stacked: more.stacked,
                        offset: more.stacked || alone,
                        grid: { display: false },
                        border: { display: false },
                        ticks: {
                            maxRotation: 0,
                            autoSkipPadding: 8,
                            // "Jan 2026": the year only where it starts or changes.
                            callback: function (value, index) {
                                var parts = monthly.labels[value].split(" ");
                                return index === 0 || parts[0] === "Jan" ? parts : parts[0];
                            }
                        }
                    },
                    y: {
                        stacked: more.stacked,
                        border: { display: false },
                        grid: { color: function (line) { return line.tick.value === 0 ? themeColor("--color-primary", 0.45) : faint; } },
                        ticks: { maxTicksLimit: 7, padding: 6, callback: shortMoney }
                    }
                }
            };
        }

        function makeChart(id, config) {
            var canvas = document.getElementById(id);
            if (!canvas) return;
            var existing = Chart.getChart(canvas);
            if (existing) existing.destroy();
            new Chart(canvas, config);
        }

        function bar(label, amounts, color, isCost) {
            return {
                label: label,
                data: amounts.map(function (amount) { return !amount ? null : isCost ? -amount : amount; }),
                minBarLength: 5, // so a small cost can still be seen
                isCost: isCost,
                key: color,
                backgroundColor: color,
                hoverBackgroundColor: color,
                hoverBorderColor: paper,
                // A rim of paper keeps stacked parts apart.
                borderColor: paper,
                borderWidth: 1,
                borderSkipped: false,
                maxBarThickness: 26,
                categoryPercentage: 0.8,
                stack: "month",
                order: 2
            };
        }

        function line(label, amounts, color, more) {
            return Object.assign({
                type: "line",
                label: label,
                data: amounts,
                key: color,
                borderColor: color,
                borderWidth: 2.5,
                borderCapStyle: "round",
                borderJoinStyle: "round",
                pointBackgroundColor: color,
                pointBorderColor: paper,
                pointBorderWidth: 2,
                pointRadius: 5,
                pointHoverRadius: 6,
                tension: 0.25,
                order: 1
            }, more);
        }

        /** Only the newest month gets a dot, until another is pointed at. */
        var lastDot = { pointRadius: function (point) { return point.dataIndex === monthly.labels.length - 1 ? 5 : 0; } };

        /** A wash of the line's color that fades out toward the bottom. */
        function wash(name) {
            return {
                fill: "origin",
                backgroundColor: function (context) {
                    var area = context.chart.chartArea;
                    if (!area) return "transparent";
                    var fade = context.chart.ctx.createLinearGradient(0, area.top, 0, area.bottom);
                    fade.addColorStop(0, themeColor(name, 0.26));
                    fade.addColorStop(1, themeColor(name, 0.02));
                    return fade;
                }
            };
        }

        makeChart("chart-monthly-pnl", {
            type: "bar",
            data: {
                labels: monthly.labels,
                datasets: [
                    line("What you kept", monthly.netProfit, accent),
                    bar("Online sales", monthly.onlineSales, ink),
                    bar("Recorded payments", monthly.manualSales, shade("--color-primary", 62)),
                    bar("Baking and purchases", monthly.costs, shade("--color-primary", 34), true),
                    bar("Promos and gifts", monthly.promos, shade("--color-secondary", 55), true),
                    bar("Loyalty rewards", monthly.rewards, shade("--color-secondary", 72, "black"), true)
                ].filter(function (dataset) { return dataset.data.some(Boolean); })
            },
            options: options({ stacked: true }),
            plugins: [guide]
        });

        makeChart("chart-cumulative-growth", {
            type: "line",
            data: {
                labels: monthly.labels,
                datasets: [
                    line("Sales so far", monthly.cumulativeRevenue, ink, Object.assign(wash("--color-primary"), lastDot)),
                    line("Profit so far", monthly.cumulativeNet, accent, Object.assign(wash("--color-secondary"), lastDot))
                ]
            },
            options: options({ top: 24 }),
            plugins: [guide, endValues]
        });
    }

    function initFinancialCharts() {
        var dataEl = document.getElementById("financials-chart-data");
        if (!dataEl) return;

        var data = {};
        try {
            data = JSON.parse(dataEl.textContent || "{}");
        } catch (e) {}

        if (window.Chart && data.monthly && data.monthly.labels && data.monthly.labels.length > 0) {
            drawCharts(data.monthly);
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
