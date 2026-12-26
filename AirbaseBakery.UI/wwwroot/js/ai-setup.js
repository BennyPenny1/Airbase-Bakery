// AI helper setup: shows the boxes and the key link that go with the chosen service.
(function () {
    "use strict";

    function initSetup(form) {
        if (form.dataset.bound) return;
        form.dataset.bound = "true";

        var provider = form.querySelector("[data-ai-provider]");
        var key = form.querySelector("[data-ai-key]");
        var keySaved = form.querySelector("[data-ai-key-saved]");
        var keyPage = form.querySelector("[data-ai-key-page]");
        var address = form.querySelector("[data-ai-address]");
        var addressBox = address.querySelector("input");
        var model = form.querySelector("[data-ai-model]");
        var modelHelp = form.querySelector("[data-ai-model-help]");

        provider.addEventListener("change", function () {
            var option = provider.selectedOptions[0];
            var isOther = option.value === "other";
            var hasKey = option.value === form.dataset.savedProvider;

            // A key and a model belong to one service.
            key.value = "";
            key.required = !hasKey;
            keySaved.hidden = !hasKey;
            model.value = "";
            model.placeholder = option.dataset.model || "";
            model.required = isOther;
            modelHelp.hidden = isOther;

            keyPage.hidden = !option.dataset.keyPage;
            if (option.dataset.keyPage) keyPage.href = option.dataset.keyPage;

            address.hidden = !isOther;
            addressBox.disabled = !isOther;
            addressBox.required = isOther;
            if (isOther) form.querySelector("[data-ai-more]").open = true;
        });
    }

    function init() {
        document.querySelectorAll("[data-ai-setup]").forEach(initSetup);
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", init);
    } else {
        init();
    }
    document.addEventListener("htmx:afterSettle", init);
})();
