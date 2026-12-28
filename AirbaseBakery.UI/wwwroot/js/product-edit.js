// Product editor: photos join the list as soon as they are framed, the circle shows the main photo until it has its own, and a
// warning when a roll costs more than it sells for.
(function () {
    var price = document.querySelector("[name='Input.Price']");
    var cost = document.querySelector("[name='Input.UnitCost']");
    var warning = document.getElementById("cost-warning");
    if (!price || !cost || !warning) return;
    function compare() {
        warning.hidden = !(Number(cost.value) > 0 && Number(price.value) > 0 && Number(cost.value) > Number(price.value));
    }
    price.addEventListener("input", compare);
    cost.addEventListener("input", compare);
    compare();
})();

// "Add photo" in the framing popup is enough: the photo goes straight into the list below, without sending the rest of
// the form. "Try again" only shows when that fails.
(function () {
    var ID = "bake-photos";

    async function addNow(input) {
        var section = document.getElementById(ID);
        var form = input.form;
        var button = section.querySelector("[data-upload-button]");
        var status = document.getElementById("bake-photos-status");
        var before = section.querySelectorAll(".photo-tile").length;
        var body = new FormData(form);
        // Chosen in another box; it stays there until the bake is saved.
        body.delete("Input.TopDownPhoto");
        body.delete("Input.TopDownPhoto.Full");
        section.inert = true;
        button.hidden = true;
        status.textContent = "Adding…";
        try {
            var response = await fetch(button.formAction, {method: "POST", body: body});
            var page = new DOMParser().parseFromString(await response.text(), "text/html");
            var fresh = page.getElementById(ID);
            if (!response.ok || !fresh) throw new Error();
            section.replaceWith(document.adoptNode(fresh));
            document.dispatchEvent(new CustomEvent("part-replaced"));
            listen();
            window.markUnsaved(form);
            var added = fresh.querySelectorAll(".photo-tile").length - before;
            status.textContent = added < 1 ? ""
                : (added === 1 ? "Photo added." : added + " photos added.") + " Save the bake to keep " + (added === 1 ? "it." : "them.");
        } catch {
            section.inert = false;
            button.hidden = false;
            status.textContent = "That didn't upload. Check your connection, then try again.";
        }
    }

    function listen() {
        var input = document.querySelector("#" + ID + " input[type=file]");
        if (!input) return;
        document.querySelector("#" + ID + " [data-upload-button]").addEventListener("click", function (event) {
            event.preventDefault();
            if (input.files.length > 0) addNow(input);
        });
        input.addEventListener("change", function (event) {
            // After every other script has seen the framed photo.
            if (event.detail === "framed" && input.files.length > 0) setTimeout(function () { addNow(input); });
        });
    }

    listen();
})();

// The circle on the homepage: the main photo, whichever that is right now, until it gets a photo of its own.
(function () {
    var section = document.getElementById("topdown");
    if (!section) return;
    var input = document.getElementById("topdown-file-input");
    var shown = document.getElementById("topdown-preview-img");
    var isMain = document.getElementById("topdown-is-main");
    var fromMain = document.getElementById("topdown-from-main");
    var adjust = section.querySelector("[data-adjust-photo]");
    var useMain = section.querySelector("[type=checkbox]");
    var photos = document.getElementById("cat-photos-heading").parentElement;
    var ownPhoto = shown.getAttribute("src");
    var firstMain = mainKey();
    var framedKey = null; // the main photo that was framed for the circle, not saved yet

    function mainTile() {
        return Array.from(photos.querySelectorAll(".photo-tile")).find(function (tile) { return !tile.querySelector(".remove input").checked; });
    }

    function mainKey() {
        var tile = mainTile();
        return tile ? tile.querySelector("[name='Input.MediaOrder']").value : null;
    }

    function show() {
        var tile = mainTile();
        if (input.files.length > 0 && isMain.value === "true" && mainKey() !== framedKey) {
            input.value = "";
            input.dispatchEvent(new CustomEvent("change", {bubbles: true}));
            return;
        }

        var hasNew = input.files.length > 0;
        var follows = !hasNew && (section.dataset.has === "nothing" || (section.dataset.has === "main" && mainKey() !== firstMain) || (useMain !== null && useMain.checked));
        if (!hasNew) {
            isMain.value = "false";
            var source = !follows ? ownPhoto : tile ? tile.querySelector("img").getAttribute("src") : "";
            if (shown.getAttribute("src") !== source) shown.setAttribute("src", source);
            shown.hidden = !source;
        }

        document.getElementById("topdown-placeholder").hidden = !shown.hidden;
        document.getElementById("topdown-note").hidden = !follows || !tile;
        fromMain.hidden = !follows || !tile;
        fromMain.dataset.frameFrom = tile ? tile.querySelector("[data-adjust-photo]").dataset.adjustPhoto : "";
        if (useMain) useMain.closest("label").hidden = hasNew;
        if (adjust) {
            adjust.hidden = hasNew || follows;
            // Only a photo of its own is checked for cut-off edges.
            if (follows) delete adjust.dataset.adjustImage;
            else adjust.dataset.adjustImage = "#" + shown.id;
        }
    }

    input.addEventListener("change", function (event) {
        if (event.detail === "roll") {
            isMain.value = "true";
            framedKey = mainKey();
        } else if (event.detail !== "framed" && input.files.length > 0) {
            isMain.value = "false";
        }
        setTimeout(show); // after the framing popup has put back what was there
    });
    shown.addEventListener("photo-adjusted", function () { ownPhoto = shown.getAttribute("src"); });
    if (useMain) useMain.addEventListener("change", show);
    photos.addEventListener("change", show);
    photos.addEventListener("photo-adjusted", show, true);
    new MutationObserver(show).observe(photos, {childList: true, subtree: true});
    show();
})();
