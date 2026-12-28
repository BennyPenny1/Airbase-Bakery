// Suggests real addresses under a pickup place box (input[data-address-search]). It stays a normal text box: anything
// typed can be saved, so a place the map doesn't know still works.
(function () {
    if (window.addressPickerReady) return; // Pages swap in place, so this can load again.
    window.addressPickerReady = true;

    var open = null; // { input, list, options, current }
    var timer = 0;
    var request = null;

    function statusOf(input) {
        return input.parentElement.querySelector("[data-address-status]");
    }

    function say(input, text) {
        var status = statusOf(input);
        if (status) status.textContent = text;
    }

    function close() {
        clearTimeout(timer);
        if (request) request.abort();
        request = null;
        if (!open) return;
        open.list.remove();
        open.input.setAttribute("aria-expanded", "false");
        open.input.removeAttribute("aria-activedescendant");
        open.input.removeAttribute("aria-controls");
        open = null;
    }

    function showOnMap(input) {
        var link = input.parentElement.querySelector("[data-address-map]");
        if (!link) return;
        var place = input.value.trim();
        link.hidden = place === "";
        link.href = "https://www.google.com/maps/search/?api=1&query=" + encodeURIComponent(place);
    }

    function choose(address) {
        var input = open.input;
        close();
        input.value = address;
        input.dispatchEvent(new Event("change", { bubbles: true }));
        showOnMap(input);
        say(input, "");
        input.focus();
    }

    function highlight(index) {
        open.current = index;
        open.options.forEach(function (option, i) { option.setAttribute("aria-selected", String(i === index)); });
        if (index < 0) open.input.removeAttribute("aria-activedescendant");
        else open.input.setAttribute("aria-activedescendant", open.options[index].id);
    }

    function show(input, addresses) {
        close();
        say(input, addresses.length ? "" : "No address found. You can keep what you typed.");
        if (!addresses.length) return;
        var list = document.createElement("ul");
        list.className = "address-options";
        list.id = input.id + "-options";
        list.setAttribute("role", "listbox");
        list.setAttribute("aria-label", "Addresses");
        var options = addresses.map(function (address, i) {
            var option = document.createElement("li");
            option.id = list.id + "-" + i;
            option.setAttribute("role", "option");
            option.setAttribute("aria-selected", "false");
            option.textContent = address;
            option.addEventListener("click", function () { choose(address); });
            list.append(option);
            return option;
        });
        // Pressing on the list must not take the focus out of the box, which would close it first.
        list.addEventListener("mousedown", function (event) { event.preventDefault(); });
        input.after(list);
        input.setAttribute("aria-expanded", "true");
        input.setAttribute("aria-controls", list.id);
        open = { input: input, list: list, options: options, current: -1 };
        // A bar can be stuck to the bottom of the screen, on top of the list.
        var bar = document.querySelector(".finish-bar, .save-bar");
        var hidden = list.getBoundingClientRect().bottom - (bar ? bar.getBoundingClientRect().top : window.innerHeight) + 12;
        if (hidden > 0) window.scrollBy({ top: hidden, behavior: "instant" });
    }

    async function search(input) {
        var typed = input.value.trim();
        var mine = request = new AbortController();
        try {
            var response = await fetch(input.dataset.addressSearch + "?q=" + encodeURIComponent(typed), { signal: mine.signal });
            if (!response.ok) throw new Error(String(response.status));
            var addresses = await response.json();
            if (!mine.signal.aborted && document.activeElement === input) show(input, addresses);
        } catch {
            if (mine.signal.aborted) return;
            close();
            say(input, "Address search isn't working right now. You can still type the place.");
        }
    }

    document.addEventListener("input", function (event) {
        var input = event.target;
        if (!input.matches || !input.matches("[data-address-search]")) return;
        close();
        say(input, "");
        showOnMap(input);
        if (input.value.trim().length >= 3) timer = setTimeout(function () { search(input); }, 250);
    });

    // A place without a postcode gets no map link, so say so once they're done typing, and stop as soon as it has one.
    ["input", "change"].forEach(function (name) {
        document.addEventListener(name, function (event) {
            var input = event.target;
            var warning = input.matches && input.matches("input") && input.parentElement.querySelector("[data-address-warning]");
            if (!warning) return;
            var fine = input.value.trim() === "" || new RegExp(warning.dataset.addressWarning, "i").test(input.value);
            if (fine || name === "change") warning.hidden = fine;
        });
    });

    document.addEventListener("keydown", function (event) {
        if (!open || event.target !== open.input) return;
        var last = open.options.length - 1;
        if (event.key === "ArrowDown") highlight(open.current >= last ? 0 : open.current + 1);
        else if (event.key === "ArrowUp") highlight(open.current <= 0 ? last : open.current - 1);
        else if (event.key === "Enter" && open.current >= 0) choose(open.options[open.current].textContent);
        else if (event.key === "Escape") close();
        else return;
        event.preventDefault();
    });

    document.addEventListener("focusout", function (event) {
        if (event.target.matches && event.target.matches("[data-address-search]")) close();
    });
})();
