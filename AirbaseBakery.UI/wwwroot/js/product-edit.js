// Product editor: seasonal dates and photo placeholder.
(function () {
    var toggle = document.getElementById("seasonal-toggle");
    var dates = document.getElementById("seasonal-dates");
    if (toggle && dates) {
        toggle.addEventListener("change", function () {
            dates.hidden = !toggle.checked;
        });
    }
    var tdInput = document.getElementById("topdown-file-input");
    var tdPlaceholder = document.getElementById("topdown-placeholder");
    if (tdInput && tdPlaceholder) {
        tdInput.addEventListener("change", function () {
            if (tdInput.files && tdInput.files[0]) {
                tdPlaceholder.hidden = true;
            }
        });
    }
})();
