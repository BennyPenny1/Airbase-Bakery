// Product editor: photo placeholder, and a warning when a roll costs more than it sells for.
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
