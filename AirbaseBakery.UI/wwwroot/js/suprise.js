(function () {
    "use strict";

    // Swap this URL anytime to change where "No" on "would you like to see it?" redirects!
    var REJECT_REDIRECT_URL = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
    var GIFT_URL = "/";
    var TIMEOUT_SECONDS = 120;
    var LESSON_PROMPT_DELAY_SECONDS = 25;
    var TIMEOUT_STORAGE_KEY = "carmen_timeout_until";

    var timeoutSayings = [
        "Yup, you\u2019re just going to sit here and reflect upon your actions.",
        "Maybe don\u2019t make fun of the guy that has control over what the website does.",
        "And yes, it was my idea to commission you a logo too. Think about that.",
        "Look how mature I am \u2014 only two minutes. Could\u2019ve made it an hour.",
        "Hope you\u2019re enjoying the snow while you think about what you\u2019ve done."
    ];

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

    function formatClock(totalSeconds) {
        var s = Math.max(0, Math.ceil(totalSeconds));
        var mins = Math.floor(s / 60);
        var secs = s % 60;
        return String(mins).padStart(2, "0") + ":" + String(secs).padStart(2, "0");
    }

    function animateFill(el, durationMs) {
        if (!el) return;
        el.style.transition = "none";
        el.style.width = "0%";
        void el.offsetWidth;
        el.style.transition = "width " + durationMs + "ms linear";
        el.style.width = "100%";
    }

    function init() {
        createSnow();

        var scenes = {
            welcome: document.getElementById("scene-welcome"),
            askSee: document.getElementById("scene-ask-see"),
            refused: document.getElementById("scene-refused"),
            growUp: document.getElementById("scene-grow-up"),
            forgive: document.getElementById("scene-forgive"),
            timeout: document.getElementById("scene-timeout"),
            timeoutDone: document.getElementById("scene-timeout-done")
        };

        var btnStart = document.getElementById("btn-start");
        var btnSeeYes = document.getElementById("btn-see-yes");
        var btnSeeNo = document.getElementById("btn-see-no");
        var btnGiftYes = document.getElementById("btn-gift-yes");
        var btnGiftNo = document.getElementById("btn-gift-no");
        var btnLessonYes = document.getElementById("btn-lesson-yes");
        var btnLessonNo = document.getElementById("btn-lesson-no");

        var clockEl = document.getElementById("timeout-clock");
        var fillEl = document.getElementById("timeout-fill");
        var sayingEl = document.getElementById("timeout-saying");
        var lessonBox = document.getElementById("lesson-box");
        var waitNote = document.getElementById("wait-note");

        if (!btnStart) return;

        function showScene(name) {
            Object.keys(scenes).forEach(function (k) {
                if (scenes[k]) scenes[k].hidden = (k !== name);
            });
        }

        function redirectWithBar(sceneName, fillId, url, delayMs, withConfetti) {
            showScene(sceneName);
            if (withConfetti) burstConfetti();
            animateFill(document.getElementById(fillId), delayMs);
            window.setTimeout(function () {
                window.location.assign(url);
            }, delayMs);
        }

        var timerInterval = null;
        var sayingInterval = null;

        function clearTimeoutTimers() {
            if (timerInterval) { window.clearInterval(timerInterval); timerInterval = null; }
            if (sayingInterval) { window.clearInterval(sayingInterval); sayingInterval = null; }
            try { sessionStorage.removeItem(TIMEOUT_STORAGE_KEY); } catch (_) { }
        }

        function startTimeout(existingEndMs) {
            showScene("timeout");
            if (sayingEl) sayingEl.hidden = false;
            if (lessonBox) lessonBox.hidden = true;
            if (waitNote) waitNote.hidden = true;

            var now = Date.now();
            var endMs = existingEndMs && existingEndMs > now ? existingEndMs : now + TIMEOUT_SECONDS * 1000;
            var startMs = endMs - TIMEOUT_SECONDS * 1000;
            try { sessionStorage.setItem(TIMEOUT_STORAGE_KEY, String(endMs)); } catch (_) { }

            var lessonPrompted = false;
            var lessonRejected = false;
            var sayingIdx = 0;

            function showSaying(idx) {
                if (!sayingEl) return;
                sayingEl.textContent = timeoutSayings[idx % timeoutSayings.length];
                sayingEl.style.animation = "none";
                void sayingEl.offsetWidth;
                sayingEl.style.animation = "";
            }

            showSaying(0);
            sayingInterval = window.setInterval(function () {
                if (lessonRejected) return;
                sayingIdx = (sayingIdx + 1) % timeoutSayings.length;
                showSaying(sayingIdx);
            }, 8500);

            function tick() {
                var remainingSec = Math.max(0, (endMs - Date.now()) / 1000);
                var elapsedSec = Math.max(0, (Date.now() - startMs) / 1000);
                var pct = Math.min(100, Math.max(0, (elapsedSec / TIMEOUT_SECONDS) * 100));

                if (clockEl) clockEl.textContent = formatClock(remainingSec);
                if (fillEl) fillEl.style.width = pct.toFixed(1) + "%";

                if (!lessonPrompted && !lessonRejected && elapsedSec >= LESSON_PROMPT_DELAY_SECONDS && remainingSec > 5) {
                    lessonPrompted = true;
                    if (lessonBox) lessonBox.hidden = false;
                }

                if (remainingSec <= 0) {
                    clearTimeoutTimers();
                    redirectWithBar("timeoutDone", "begrudging-fill", GIFT_URL, 2600, true);
                }
            }

            tick();
            timerInterval = window.setInterval(tick, 250);

            if (btnLessonYes) {
                btnLessonYes.onclick = function () {
                    clearTimeoutTimers();
                    burstConfetti();
                    window.setTimeout(function () {
                        window.location.assign(GIFT_URL);
                    }, 450);
                };
            }

            if (btnLessonNo) {
                btnLessonNo.onclick = function () {
                    lessonRejected = true;
                    if (lessonBox) lessonBox.hidden = true;
                    if (sayingEl) sayingEl.hidden = true;
                    if (waitNote) waitNote.hidden = false;
                };
            }
        }

        // If she tried refreshing in the middle of timeout, keep her right in timeout!
        try {
            var savedEnd = Number(sessionStorage.getItem(TIMEOUT_STORAGE_KEY));
            if (savedEnd && savedEnd > Date.now()) {
                startTimeout(savedEnd);
                return;
            }
        } catch (_) { }

        btnStart.addEventListener("click", function () {
            showScene("askSee");
        });

        if (btnSeeYes) {
            btnSeeYes.addEventListener("click", function () {
                showScene("growUp");
            });
        }

        if (btnSeeNo) {
            btnSeeNo.addEventListener("click", function () {
                redirectWithBar("refused", "refused-fill", REJECT_REDIRECT_URL, 2500, false);
            });
        }

        if (btnGiftYes) {
            btnGiftYes.addEventListener("click", function () {
                redirectWithBar("forgive", "forgive-fill", GIFT_URL, 2300, true);
            });
        }

        if (btnGiftNo) {
            btnGiftNo.addEventListener("click", function () {
                startTimeout(null);
            });
        }
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", init);
    } else {
        init();
    }
})();
