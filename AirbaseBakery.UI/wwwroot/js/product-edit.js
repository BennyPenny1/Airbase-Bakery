// Product editor: photo placeholder.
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
})();
