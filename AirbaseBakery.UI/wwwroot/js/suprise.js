(function () {
    "use strict";

    var GIFT_URL = "/";
    var HELLO_MS = 2200;
    var REDIRECT_MS = 2300;
    // Remembers the rick roll, so coming back or refreshing doesn't start the joke over.
    var ROLLED_KEY = "suprise_rick_rolled";

    function createSnow() {
        var layer = document.getElementById("snow-layer");
        if (!layer || window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
        for (var i = 0; i < 28; i++) {
            var flake = document.createElement("span");
            flake.className = "flake";
            var size = 3 + Math.random() * 5;
            flake.style.width = size + "px";
            flake.style.height = size + "px";
            flake.style.left = (Math.random() * 100) + "%";
            flake.style.animationDuration = (7 + Math.random() * 9) + "s";
            flake.style.animationDelay = (-Math.random() * 14) + "s";
            layer.appendChild(flake);
        }
    }

    function burstConfetti() {
        var layer = document.getElementById("sparkle-burst");
        if (!layer || window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;
        var originX = window.innerWidth / 2;
        var originY = window.innerHeight / 2;
        var colors = ["#b5232b", "#d9ae4c", "#1f6b4b", "#fffdf8", "#e8c468"];
        for (var i = 0; i < 34; i++) {
            var piece = document.createElement("span");
            piece.className = "confetti";
            var angle = (Math.PI * 2 * i) / 34 + (Math.random() - 0.5) * 0.3;
            var dist = 70 + Math.random() * 130;
            piece.style.left = originX + "px";
            piece.style.top = originY + "px";
            piece.style.background = colors[i % colors.length];
            piece.style.setProperty("--dx", Math.round(Math.cos(angle) * dist) + "px");
            piece.style.setProperty("--dy", Math.round(Math.sin(angle) * dist) + "px");
            piece.style.setProperty("--rot", Math.round((Math.random() - 0.5) * 540) + "deg");
            layer.appendChild(piece);
        }
    }

    function animateFill(el, durationMs) {
        if (!el) return;
        el.style.transition = "none";
        el.style.width = "0%";
        void el.offsetWidth;
        el.style.transition = "width " + durationMs + "ms linear";
        el.style.width = "100%";
    }

    function showScene(name) {
        document.querySelectorAll("[data-scene]").forEach(function (scene) {
            scene.hidden = scene.dataset.scene !== name;
        });
    }

    function judge(answer) {
        var name = answer.toLowerCase().replace(/[^a-z]+/g, " ").trim();
        if (name === "ben raines") return "";
        return name === "ben" ? "You need to be more specific than that." : "Wrong.";
    }

    function wasRolled() {
        try { return sessionStorage.getItem(ROLLED_KEY) === "1"; } catch (_) { return false; }
    }

    function init() {
        createSnow();

        if (wasRolled()) {
            showScene("rolled");
        } else {
            window.setTimeout(function () { showScene("gift"); }, HELLO_MS);
        }

        document.getElementById("rick-roll").addEventListener("click", function () {
            try { sessionStorage.setItem(ROLLED_KEY, "1"); } catch (_) { }
            // Let the link open first.
            window.setTimeout(function () { showScene("rolled"); }, 0);
        });

        var answer = document.getElementById("brother");
        document.getElementById("try-again").addEventListener("click", function () {
            showScene("question");
            answer.focus();
        });

        document.getElementById("brother-form").addEventListener("submit", function (event) {
            event.preventDefault();
            var reply = judge(answer.value);
            document.getElementById("reply").textContent = reply;
            if (reply) {
                answer.select();
                return;
            }

            showScene("correct");
            burstConfetti();
            animateFill(document.getElementById("redirect-fill"), REDIRECT_MS);
            window.setTimeout(function () { window.location.assign(GIFT_URL); }, REDIRECT_MS);
        });
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", init);
    } else {
        init();
    }
})();
