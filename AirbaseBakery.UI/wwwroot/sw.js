// Runs in the background on phones that added the site: shows notifications, and a page of our own when there is no
// connection. It never keeps shop pages, so prices and stock are always fresh.
"use strict";

const OFFLINE_PAGE = "/Offline";
const STORE = "offline-1";
let isFresh = false;

// Again now and then, because the owner may have changed the colors.
function keepOfflinePage() {
    if (isFresh) return Promise.resolve();
    isFresh = true;
    return caches.open(STORE).then((store) => store.add(OFFLINE_PAGE)).catch(() => { isFresh = false; });
}

self.addEventListener("install", (event) => {
    self.skipWaiting();
    event.waitUntil(keepOfflinePage());
});

self.addEventListener("activate", (event) => {
    event.waitUntil(self.clients.claim());
});

self.addEventListener("fetch", (event) => {
    if (event.request.mode !== "navigate" || event.request.method !== "GET") return;
    const page = fetch(event.request);
    event.respondWith(page.catch(() => caches.match(OFFLINE_PAGE).then((offline) => offline || Response.error())));
    event.waitUntil(page.then(keepOfflinePage, () => {}));
});

self.addEventListener("push", (event) => {
    let notice = {};
    try {
        notice = event.data.json();
    } catch (_) { /* still shown below: phones take the permission away from sites that stay silent */ }
    const options = {
        body: notice.body || "",
        icon: "/brand/app-192.png",
        badge: "/brand/badge.png",
        data: {url: notice.url || "/"}
    };
    if (notice.tag) options.tag = notice.tag;
    event.waitUntil(self.registration.showNotification(notice.title || "Airbase Bakery", options));
});

self.addEventListener("notificationclick", (event) => {
    event.notification.close();
    const page = new URL(event.notification.data.url, self.location.origin);
    if (page.origin !== self.location.origin) return;
    event.waitUntil(self.clients.matchAll({type: "window"}).then(async (windows) => {
        const open = windows.find((w) => w.visibilityState === "visible") || windows[0];
        if (!open) return self.clients.openWindow(page.href);
        try {
            const shown = await open.focus();
            return await shown.navigate(page.href);
        } catch (_) {
            return self.clients.openWindow(page.href);
        }
    }));
});
