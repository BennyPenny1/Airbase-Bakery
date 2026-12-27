// Pickup page: reads the QR code on a customer's pass with the phone's camera, then opens their order.
(function () {
    "use strict";

    if (window._pickupScan) return; // htmx loads this again with each order
    window._pickupScan = true;

    var stream = null;
    var turn = 0; // goes up whenever scanning starts or stops, so an old one never carries on

    function init() {
        var box = document.querySelector("[data-pickup-scan]");
        if (!box || box._ready) return;
        box._ready = true;
        var start = box.querySelector("[data-scan-start]");
        start.addEventListener("click", function () { scan(box); });
        box.querySelector("[data-scan-stop]").addEventListener("click", function () { stop(); show(box, false); start.focus(); });
        var found = document.querySelector("[data-pickup-found]");
        if (found && start.offsetParent) setTimeout(function () { found.scrollIntoView({block: "start"}); }, 60); // after the page went to its top
        // Straight on to the next customer. Hidden on a computer, where there is no button to press either.
        if (box.dataset.pickupScan === "true" && start.offsetParent) scan(box);
    }

    function show(box, scanning) {
        box.querySelector("[data-scan-view]").hidden = !scanning;
        box.querySelector("[data-scan-start]").hidden = scanning;
        if (scanning) say(box, "");
    }

    function say(box, words) { box.querySelector("[data-scan-message]").textContent = words; }

    function stop() {
        turn++;
        if (stream) stream.getTracks().forEach(function (track) { track.stop(); });
        stream = null;
    }

    function loadReader() {
        if (window.jsQR) return Promise.resolve();
        return new Promise(function (resolve, reject) {
            var script = document.createElement("script");
            script.src = document.querySelector("[data-pickup-scan]").dataset.reader;
            script.onload = resolve;
            script.onerror = reject;
            document.head.append(script);
        });
    }

    async function scan(box) {
        stop();
        var mine = turn;
        show(box, true);
        try {
            var opened = await navigator.mediaDevices.getUserMedia({video: {facingMode: "environment"}, audio: false});
            if (mine !== turn) {
                opened.getTracks().forEach(function (track) { track.stop(); });
                return;
            }
            stream = opened;
            var video = box.querySelector("video");
            video.srcObject = stream;
            await Promise.all([video.play(), loadReader()]);
            if (mine === turn) look(box, video, mine);
        } catch (error) {
            if (mine !== turn) return;
            stop();
            show(box, false);
            say(box, error && error.name === "NotAllowedError"
                ? "The camera is blocked. Allow it for this site in your browser's settings, or type the code."
                : "The camera didn't open. Type the code instead.");
        }
    }

    function look(box, video, mine) {
        var canvas = document.createElement("canvas");
        var pen = canvas.getContext("2d", {willReadFrequently: true});
        (function next() {
            if (mine !== turn) return;
            if (video.videoWidth) {
                var scale = Math.min(1, 640 / Math.max(video.videoWidth, video.videoHeight));
                canvas.width = Math.round(video.videoWidth * scale);
                canvas.height = Math.round(video.videoHeight * scale);
                pen.drawImage(video, 0, 0, canvas.width, canvas.height);
                var found = window.jsQR(pen.getImageData(0, 0, canvas.width, canvas.height).data, canvas.width, canvas.height, {inversionAttempts: "dontInvert"});
                if (found && found.data && open(box, found.data)) return;
            }
            setTimeout(next, 120);
        })();
    }

    // Only the order's number and signature are taken from the code. It never decides which page opens.
    function open(box, text) {
        var pass = null;
        try { pass = new URL(text, location.origin); } catch (_) { /* not a link */ }
        var id = pass && pass.searchParams.get("id"), sig = pass && pass.searchParams.get("sig");
        if (!/^\d+$/.test(id || "") || !sig) {
            say(box, "That isn't a pickup pass.");
            return false;
        }
        stop();
        if (navigator.vibrate) navigator.vibrate(60);
        var form = box.querySelector("[data-scan-form]");
        form.elements.id.value = id;
        form.elements.sig.value = sig;
        form.requestSubmit();
        return true;
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", init);
    else init();
    document.addEventListener("htmx:afterSettle", init);
    document.addEventListener("htmx:beforeSwap", stop);
    window.addEventListener("pagehide", stop);
    window.addEventListener("popstate", stop);
    document.addEventListener("visibilitychange", function () {
        var box = document.querySelector("[data-pickup-scan]");
        if (document.hidden && stream && box) { stop(); show(box, false); }
    });
})();
