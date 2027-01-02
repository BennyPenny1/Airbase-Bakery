// The site as an app: adding it to a phone's home screen, and notifications. Nothing here is needed to use the shop.
(function () {
    "use strict";

    var agent = navigator.userAgent;
    var isApple = /iPhone|iPad|iPod/.test(agent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
    var isPhone = isApple || /Android/.test(agent);
    var isApp = matchMedia("(display-mode: standalone)").matches || navigator.standalone === true;
    // The browsers inside these apps can't add anything to the home screen.
    var isInsideAnotherApp = /FBAN|FBAV|FB_IAB|Instagram|Messenger|; wv\)/.test(agent);
    var canAdd = isPhone && !isApp && !isInsideAnotherApp;
    var offer = null; // Android's own "Install" question, once the browser is ready to ask it

    function remember(key, value) {
        try {
            if (value === null) localStorage.removeItem(key);
            else localStorage.setItem(key, value);
        } catch (_) { /* storage switched off */ }
    }
    function remembered(key) {
        try { return localStorage.getItem(key); } catch (_) { return null; }
    }

    var worker = "serviceWorker" in navigator
        ? navigator.serviceWorker.register("/sw.js").then(function () { return navigator.serviceWorker.ready; }).catch(function () { return null; })
        : Promise.resolve(null);

    /* ---- Add to the home screen ---- */
    window.addEventListener("beforeinstallprompt", function (event) {
        if (!canAdd) return;
        event.preventDefault();
        offer = event;
    });
    window.addEventListener("appinstalled", function () {
        canAdd = false;
        closeBar();
        showWaysToAdd();
    });

    // One answer is enough, yes or no. The account remembers it; this browser only does until the account has it.
    function closeBar() {
        remember("app-bar-closed", "yes");
        saveAnswer();
    }

    // The bar is only on the page for someone signed in who hasn't answered yet.
    function saveAnswer() {
        var bar = document.getElementById("app-bar");
        if (!bar) return;
        bar.remove();
        fetch("/phone-offer/close", {method: "POST", keepalive: true, headers: {"RequestVerificationToken": bar.dataset.token}})
            .then(function (answer) { if (answer.ok && !answer.redirected) remember("app-bar-closed", null); })
            .catch(function () { /* sent again on the next page with the bar */ });
    }

    function showWaysToAdd() {
        document.querySelectorAll("[data-add-to-phone-spot]").forEach(function (spot) { spot.hidden = !canAdd; });
        var bar = document.getElementById("app-bar");
        if (bar) bar.hidden = !canAdd;
    }

    document.addEventListener("click", function (event) {
        if (event.target.closest("[data-close-app-bar]")) closeBar();
        if (event.target.closest("[data-close-dialog]")) event.target.closest("dialog").close();
        if (!event.target.closest("[data-add-to-phone]")) return;
        closeBar(); // iPhones never say whether it was added. The menu still has the link.
        if (offer) {
            offer.prompt();
            offer = null; // It can only be asked once. After that the steps are shown.
            return;
        }
        var steps = document.getElementById("app-steps");
        steps.querySelectorAll("[data-steps-for]").forEach(function (list) {
            list.hidden = list.dataset.stepsFor !== (isApple ? "apple" : "android");
        });
        steps.showModal();
    });

    /* ---- Notifications ---- */
    var account = document.querySelector('meta[name="push-key"]'); // only there for someone signed in
    var canNotify = "Notification" in window && "PushManager" in window && "serviceWorker" in navigator;

    function send(path, body) {
        return fetch(path, {
            method: "POST",
            headers: {"Content-Type": "application/json", "RequestVerificationToken": account.dataset.token},
            body: JSON.stringify(body || {})
        });
    }

    function keyBytes() {
        var text = atob(account.content.replace(/-/g, "+").replace(/_/g, "/"));
        return Uint8Array.from(text, function (letter) { return letter.charCodeAt(0); });
    }

    // Signs this device up with the browser's maker, then tells the site where to send.
    async function turnOn() {
        var ready = await worker;
        if (!ready) throw new Error("no worker");
        var wanted = keyBytes();
        var signup = await ready.pushManager.getSubscription();
        var used = signup && signup.options.applicationServerKey && new Uint8Array(signup.options.applicationServerKey);
        if (used && (used.length !== wanted.length || used.some(function (b, i) { return b !== wanted[i]; }))) {
            await signup.unsubscribe();
            signup = null;
        }
        signup = signup || await ready.pushManager.subscribe({userVisibleOnly: true, applicationServerKey: wanted});
        var details = signup.toJSON();
        var answer = await send("/push/on", {endpoint: details.endpoint, publicKey: details.keys.p256dh, secret: details.keys.auth});
        if (!answer.ok) throw new Error("refused");
        remember("push-for", account.dataset.user);
    }

    async function turnOff() {
        var ready = await worker;
        var signup = ready && await ready.pushManager.getSubscription();
        remember("push-for", null);
        var answer = await send("/push/off");
        if (!answer.ok) throw new Error("refused");
        if (signup) await signup.unsubscribe();
    }

    function show(box, state, problem) {
        box.querySelectorAll("[data-push-when]").forEach(function (part) {
            part.hidden = part.dataset.pushWhen.split(" ").indexOf(state) < 0;
        });
        var elsewhere = box.querySelector("[data-push-desktop]");
        if (elsewhere) elsewhere.hidden = isPhone;
        var note = box.querySelector("[data-push-problem]");
        note.textContent = problem || "";
        note.hidden = !problem;
    }

    function stateOf(box) {
        var on = canNotify && box.dataset.pushKnown === "true" && Notification.permission === "granted";
        if (canAdd && !on) return "add-first"; // one rule for every phone: from the home screen
        if (!canNotify) return "unsupported";
        if (Notification.permission === "denied") return "blocked";
        return on ? "on" : "off";
    }

    document.addEventListener("click", async function (event) {
        var button = event.target.closest("[data-push-on], [data-push-off], [data-push-test]");
        if (!button || button.disabled) return;
        var box = button.closest("[data-push]");
        button.disabled = true;
        try {
            if (button.matches("[data-push-test]")) {
                var sent = await send("/push/test");
                if (!sent.ok) throw new Error("not sent");
                button.textContent = "Sent. Check your screen";
                setTimeout(function () { button.textContent = "Send a test"; button.disabled = false; }, 4000);
                return;
            }
            if (button.matches("[data-push-off]")) await turnOff();
            else if (await Notification.requestPermission() !== "granted") {
                button.disabled = false;
                show(box, stateOf(box));
                return;
            }
            else await turnOn();
            location.reload();
        } catch (_) {
            button.disabled = false;
            show(box, stateOf(box), button.matches("[data-push-test]")
                ? "The test didn't go out. Turn notifications off and on again, then try once more."
                : "That didn't work. Check your connection and try again. Some private browser windows don't allow notifications.");
        }
    });

    // Phones change their address now and then, and a new password needs a fresh sign-up. Only for whoever turned it on here.
    async function refresh() {
        if (!account || !canNotify || Notification.permission !== "granted" || remembered("push-for") !== account.dataset.user) return;
        try {
            if (sessionStorage.getItem("push-fresh") === account.dataset.session) return;
            await turnOn();
            sessionStorage.setItem("push-fresh", account.dataset.session);
        } catch (_) { /* tried again on the next visit */ }
    }

    // Moving between pages without a connection would do nothing at all. This shows the offline page instead.
    document.addEventListener("htmx:sendError", function (event) {
        if (event.detail.boosted && event.detail.requestConfig.verb === "get") location.assign(event.detail.requestConfig.path);
    });

    function initialize() {
        if (remembered("app-bar-closed") === "yes") saveAnswer(); // closed before signing in, or without a connection
        showWaysToAdd();
        document.querySelectorAll("[data-push]").forEach(function (box) { show(box, stateOf(box)); });
        // An app that forgets who you are each time it closes isn't much of an app.
        var stay = document.querySelector('input[type=checkbox][name="Input.RememberMe"]');
        if (isApp && stay) stay.checked = true;
    }

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", initialize);
    else initialize();
    document.addEventListener("htmx:afterSettle", function (event) {
        if (event.detail.elt.id === "page-shell") initialize();
    });
    document.addEventListener("htmx:historyRestore", initialize);
    refresh();
})();
