// A private pickup the owner makes herself: finds the customer while she types and shows what they will get.
(function () {
    "use strict";
    const form = document.getElementById("private-pickup");
    if (!form) return;
    const name = form.querySelector('[data-customer="name"]');
    const email = form.querySelector('[data-customer="email"]');
    const results = form.querySelector("[data-customer-results]");
    const account = form.querySelector("[data-customer-account]");
    let wait = null;
    let latest = 0;

    async function find(words) {
        const answer = await fetch("/Owner/Promos?handler=SearchUsers&q=" + encodeURIComponent(words));
        return answer.ok ? answer.json() : [];
    }

    // Whether this exact address has an account. The server looks it up again when it is sent.
    async function showAccount() {
        const typed = email.value.trim().toLowerCase();
        const mine = ++latest;
        const isWhole = email.validity.valid && typed.length > 0;
        const has = isWhole && (await find(typed)).find(user => user.email.toLowerCase() === typed);
        if (mine !== latest) return;
        account.textContent = !isWhole ? "" : has?.confirmed ? "Shows in their account too." : has ? "They haven't confirmed their email, so it shows in their account once they open the link." : "No account with this email, so they only get the email.";
    }

    function choose(user) {
        name.value = user.name || name.value;
        email.value = user.email;
        results.hidden = true;
        email.dispatchEvent(new Event("change", {bubbles: true}));
        showAccount();
    }

    async function suggest(box) {
        const words = box.value.trim();
        const users = words.length < 2 ? [] : (await find(words)).filter(user => user.email.toLowerCase() !== email.value.trim().toLowerCase()).slice(0, 5);
        if (box.value.trim() !== words) return;
        results.replaceChildren(...users.map(user => {
            const button = document.createElement("button");
            button.type = "button";
            button.className = "list-group-item list-group-item-action small text-start text-break";
            button.textContent = user.name ? `${user.name} \u2014 ${user.email}` : user.email;
            button.addEventListener("click", () => choose(user));
            return button;
        }));
        results.hidden = users.length === 0;
    }

    [name, email].forEach(box => box.addEventListener("input", () => {
        clearTimeout(wait);
        wait = setTimeout(() => {
            suggest(box).catch(() => { results.hidden = true; });
            showAccount().catch(() => { account.textContent = ""; });
        }, 200);
    }));

    showAccount().catch(() => {});
    window.emailPreview(form, () => true);
})();
