(function () {
    "use strict";

    const canvas = document.getElementById("finance-flow");
    if (!canvas) return;

    const context = canvas.getContext("2d");
    if (!context) return;

    function nodes(id) {
        return Array.from(document.querySelectorAll("#" + id + " [data-cents]"), function (item) {
            item.style.borderInlineStart = "4px solid " + item.dataset.color;
            item.style.paddingInlineStart = ".5rem";
            return { amount: Number(item.dataset.cents), color: item.dataset.color };
        }).filter(node => node.amount > 0);
    }

    const inputs = nodes("finance-in");
    const outputs = nodes("finance-out");
    const total = inputs.reduce((sum, node) => sum + node.amount, 0);

    function draw() {
        const width = canvas.clientWidth;
        const height = canvas.clientHeight;
        if (!width || !height || !total) return;
        const ratio = window.devicePixelRatio || 1;
        canvas.width = width * ratio;
        canvas.height = height * ratio;
        context.scale(ratio, ratio);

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
            context.globalAlpha = 0.45;
            context.fill();
            context.globalAlpha = 1;
        }

        function render(nodes, right) {
            let edgeY = (height - flowHeight - gap * (nodes.length - 1)) / 2;
            let middleY = (height - flowHeight) / 2;
            for (const node of nodes) {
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
})();
