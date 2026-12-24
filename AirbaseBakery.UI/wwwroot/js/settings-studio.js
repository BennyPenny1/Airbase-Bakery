(function () {
    "use strict";

    var platformIcons = {
        "Facebook": "facebook",
        "Instagram": "instagram",
        "TikTok": "tiktok",
        "X": "x-social",
        "YouTube": "youtube",
        "Pinterest": "pinterest",
        "WhatsApp": "whatsapp",
        "Website": "globe"
    };

    function initSettingsStudio() {
        var form = document.getElementById("add-channel-form");
        if (!form || form.dataset.settingsBound) return;
        form.dataset.settingsBound = "true";

        var typeSelect = document.getElementById("ch-type");
        var platformWrap = document.getElementById("ch-platform-wrap");
        var platformSelect = document.getElementById("ch-platform");
        var nameInput = document.getElementById("ch-name");
        var subtitleInput = document.getElementById("ch-subtitle");
        var valueLabel = document.getElementById("ch-value-label");
        var valueInput = document.getElementById("ch-value");
        var prevIcon = document.getElementById("ch-prev-icon");
        var prevName = document.getElementById("ch-prev-name");
        var prevSub = document.getElementById("ch-prev-sub");
        var prevActions = document.getElementById("ch-prev-actions");

        function setIcon(iconName) {
            if (!prevIcon) return;
            var useEl = prevIcon.querySelector("use");
            if (useEl) {
                var href = useEl.getAttribute("href") || useEl.getAttribute("xlink:href") || "/img/icons.svg#mail";
                var base = href.split("#")[0];
                useEl.setAttribute("href", base + "#" + iconName);
            }
        }

        function update() {
            var type = typeSelect ? typeSelect.value : "Social";
            var isSocial = type === "Social";
            if (platformWrap) platformWrap.hidden = !isSocial;

            var iconName = "globe";
            if (type === "Email") {
                iconName = "mail";
                if (valueLabel) valueLabel.textContent = "Email address";
                if (valueInput) valueInput.placeholder = "hq@airbasebakery.com";
            } else if (type === "Phone") {
                iconName = "phone";
                if (valueLabel) valueLabel.textContent = "Phone number";
                if (valueInput) valueInput.placeholder = "+44 7700 900123 or (555) 123-4567";
            } else {
                var plat = platformSelect ? platformSelect.value : "Facebook";
                iconName = platformIcons[plat] || "globe";
                if (valueLabel) valueLabel.textContent = "Profile or website link (https://)";
                if (valueInput) valueInput.placeholder = "https://" + plat.toLowerCase() + ".com/airbasebakery";
            }
            setIcon(iconName);

            var fallbackName = type === "Social" ? (platformSelect ? platformSelect.value : "Social") : type;
            if (prevName) prevName.textContent = (nameInput && nameInput.value.trim()) || fallbackName;
            if (prevSub) prevSub.textContent = (subtitleInput && subtitleInput.value.trim()) || (valueInput && valueInput.value.trim()) || "Shown under the channel name";

            if (prevActions) {
                prevActions.replaceChildren();
                var btns = type === "Email"
                    ? [["Copy", "btn-outline-secondary"], ["Email", "btn-outline-primary"]]
                    : type === "Phone"
                        ? [["Copy", "btn-outline-secondary"], ["Call", "btn-outline-primary"], ["Text", "btn-outline-primary"]]
                        : [["Open", "btn-outline-primary"]];
                btns.forEach(function (pair) {
                    var s = document.createElement("span");
                    s.className = "btn " + pair[1] + " btn-sm pe-none";
                    s.textContent = pair[0];
                    prevActions.appendChild(s);
                });
            }
        }

        form.addEventListener("input", update);
        form.addEventListener("change", update);
        update();
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initSettingsStudio);
    } else {
        initSettingsStudio();
    }
    document.addEventListener("htmx:afterSettle", initSettingsStudio);
})();
