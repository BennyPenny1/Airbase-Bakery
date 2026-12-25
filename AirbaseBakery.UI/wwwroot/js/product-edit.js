// Product editor: photos join the list as soon as they are framed, the placeholder for the photo from above, and a
// warning when a roll costs more than it sells for.
(function () {
    var tdInput = document.getElementById("topdown-file-input");
    var tdPlaceholder = document.getElementById("topdown-placeholder");
    if (tdInput && tdPlaceholder) {
        tdInput.addEventListener("change", function () {
            if (tdInput.files && tdInput.files[0]) {
                tdPlaceholder.hidden = true;
            }
        });
    }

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
