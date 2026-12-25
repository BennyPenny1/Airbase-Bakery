// Content & photos: show the photo picked for each spot, whether it's a new file or one of the roll photos.
(function () {
    // The browser can't point at a mistake inside a closed part, so open it first.
    document.querySelectorAll(".copy-part").forEach(function (part) {
        part.addEventListener("invalid", function () {
            part.open = true;
        }, true);
    });

    document.querySelectorAll("[data-photo-slot]").forEach(function (slot) {
        var file = slot.querySelector("input[type=file]");
        var pick = slot.querySelector("select");
        var remove = slot.querySelector("input[type=checkbox]");
        var preview = slot.querySelector("img");
        var empty = slot.querySelector("[data-slot-empty]");
        var current = preview.getAttribute("src");

        preview.addEventListener("photo-adjusted", function () {
            current = preview.getAttribute("src");
        });

        function show(url) {
            preview.hidden = !url;
            empty.hidden = !!url;
            if (url) preview.src = url;
        }

        // site.js shows the chosen file itself (data-preview).
        file.addEventListener("change", function (event) {
            var chosen = file.files.length > 0;
            // A roll photo arrives here once it is framed (photo-framer.js), so its name stays chosen.
            if (pick && (!chosen || !event.detail)) pick.value = "";
            if (chosen && remove) remove.checked = false;
            if (chosen) empty.hidden = true;
            else show(current);
        });

        if (pick) pick.addEventListener("change", function () {
            file.value = "";
            file.dispatchEvent(new CustomEvent("photo-cleared", {bubbles: true}));
            if (pick.value && remove) remove.checked = false;
            show(pick.selectedOptions[0].dataset.photoUrl || current);
        });
    });
})();
