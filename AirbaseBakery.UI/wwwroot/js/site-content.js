// Site content: hide the empty placeholder once a photo is chosen.
(function () {
    document.querySelectorAll('input[type="file"][data-slot-empty]').forEach(function (input) {
        input.addEventListener('change', function () {
            var empty = document.querySelector(input.dataset.slotEmpty);
            if (empty && input.files && input.files[0]) {
                empty.hidden = true;
            }
        });
    });
})();
