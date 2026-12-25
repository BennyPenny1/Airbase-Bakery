(function () {
    "use strict";

    function resolveCssColor(raw) {
        const rootStyle = getComputedStyle(document.documentElement);
        let value = (raw || "").trim();
        if (!value) {
            return rootStyle.getPropertyValue("--color-primary").trim() || "CanvasText";
        }
        if (value.startsWith("--")) {
            value = "var(" + value + ")";
        }
        // The canvas can't read variables, alone or inside a mix, so the browser works them out first.
        if (value.includes("var(")) {
            const match = value.match(/^var\(\s*(--[^,\s)]+)/);
            if (match) {
                const direct = rootStyle.getPropertyValue(match[1]).trim();
                if (direct && !direct.startsWith("var(") && direct.indexOf("color-mix(") === -1) {
                    return direct;
                }
            }
            const probe = document.createElement("span");
            probe.style.display = "none";
            probe.style.color = value;
            document.body.appendChild(probe);
            const computed = getComputedStyle(probe).color;
            probe.remove();
            if (computed) return computed;
        }
        return value;
    }

    function initFinanceFlow() {
        const canvas = document.getElementById("finance-flow");
        if (!canvas || canvas.dataset.flowBound) return;
        canvas.dataset.flowBound = "true";

        const context = canvas.getContext("2d");
        if (!context) return;

        function nodes(id) {
            return Array.from(document.querySelectorAll("#" + id + " [data-cents]"), function (item) {
                return {
                    amount: Number(item.dataset.cents),
                    color: resolveCssColor(item.dataset.color)
                };
            }).filter(node => node.amount > 0);
        }

        function draw() {
            const inputs = nodes("finance-in");
            const outputs = nodes("finance-out");
            const total = inputs.reduce((sum, node) => sum + node.amount, 0);
            const width = canvas.clientWidth;
            const height = canvas.clientHeight;
            if (!width || !height || !total) return;

            const ratio = window.devicePixelRatio || 1;
            canvas.width = width * ratio;
            canvas.height = height * ratio;
            context.setTransform(ratio, 0, 0, ratio, 0, 0);

            const gap = 8;
            const bar = 6;
            const flowHeight = height - gap * (Math.max(inputs.length, outputs.length) - 1);
            const scale = flowHeight / total;
            const middle = width / 2;

            function ribbon(x1, x2, y1, y2, thickness, color) {
                const bend = (x1 + x2) / 2;
                context.beginPath();
                context.moveTo(x1, y1);
                context.bezierCurveTo(bend, y1, bend, y2, x2, y2);
                context.lineTo(x2, y2 + thickness);
                context.bezierCurveTo(bend, y2 + thickness, bend, y1 + thickness, x1, y1 + thickness);
                context.closePath();
                context.fillStyle = color;
                context.globalAlpha = 0.48;
                context.fill();
                context.globalAlpha = 1;
            }

            function render(list, right) {
                let edgeY = (height - flowHeight - gap * (list.length - 1)) / 2;
                let middleY = (height - flowHeight) / 2;
                for (const node of list) {
                    const size = node.amount * scale;
                    if (right) {
                        ribbon(middle, width - bar, middleY, edgeY, size, node.color);
                    } else {
                        ribbon(bar, middle, edgeY, middleY, size, node.color);
                    }
                    context.fillStyle = node.color;
                    context.fillRect(right ? width - bar : 0, edgeY, bar, size);
                    edgeY += size + gap;
                    middleY += size;
                }
            }

            render(inputs, false);
            render(outputs, true);
        }

        new ResizeObserver(draw).observe(canvas);
        draw();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initFinanceFlow);
    } else {
        initFinanceFlow();
    }
    document.addEventListener("htmx:afterSettle", initFinanceFlow);
})();
