// The recipe editor (_RecipeEditor): ingredient rows, new doughs and icings, filling them in from pasted text or a photo, and the cost box that
// goes with it on a bake's page, and filling in its allergens.
(function () {
    "use strict";

    function initRecipeIngredients() {
        var root = document.querySelector("[data-recipe-ingredients]");
        // A property, so a page brought back from history starts again.
        if (!root || root._recipeBound) return;
        root._recipeBound = true;

        var form = root.closest("form");
        var own = root.querySelector("[data-recipe-own]");
        var newParts = root.querySelector("[data-new-parts]");
        var links = root.querySelector("[data-recipe-links]");

        /* A group is one recipe: the bake's own ingredients, or a new dough, filling or icing. */
        function groups() {
            return [own].concat(newParts ? Array.from(newParts.children) : []);
        }

        function rows(group) {
            return Array.from(group.querySelectorAll("[data-ingredient-row]"));
        }

        function allRows() {
            return groups().flatMap(rows);
        }

        function makesOf(group) {
            return group.querySelector("[data-recipe-makes]");
        }

        function box(row, field) {
            return row.querySelector('[data-ri-field="' + field + '"]');
        }

        function isEmpty(row) {
            return !box(row, "Name").value.trim() && !box(row, "Quantity").value;
        }

        function label(input, labelElement, name) {
            input.name = name;
            input.id = name.replace(/[^\w]+/g, "-");
            if (labelElement) labelElement.htmlFor = input.id;
        }

        function reindex() {
            groups().forEach(function (group, index) {
                var prefix = group === own ? "Input" : "Input.NewParts[" + (index - 1) + "]";
                label(makesOf(group), group.querySelector("[data-recipe-makes-label]"), prefix + ".RecipeMakes");
                group.querySelectorAll("[data-new-part-field]").forEach(function (input) {
                    var field = input.getAttribute("data-new-part-field");
                    label(input, group.querySelector('[data-new-part-label="' + field + '"]'), prefix + "." + field);
                });
                rows(group).forEach(function (row, number) {
                    row.querySelectorAll("[data-ri-field]").forEach(function (input) {
                        var field = input.getAttribute("data-ri-field");
                        label(input, row.querySelector('[data-ri-label="' + field + '"]'), prefix + ".RecipeIngredients[" + number + "]." + field);
                    });
                });
            });
        }

        function addRow(group) {
            var list = group.querySelector("[data-ingredient-list]");
            list.appendChild(group.querySelector("[data-ingredient-template]").content.cloneNode(true));
            reindex();
            return rows(group).pop();
        }

        function addPart(kind, name) {
            newParts.appendChild(root.querySelector("[data-new-part-template]").content.cloneNode(true));
            var part = newParts.lastElementChild;
            part.querySelector('[data-new-part-field="Kind"]').value = kind;
            part.querySelector('[data-new-part-field="Name"]').value = name;
            reindex();
            return part;
        }

        /* A saved dough or filling is listed while the bake uses it, and waits in the dropdown while it doesn't. */
        var pick = root.querySelector("[data-part-pick]");

        function usePart(id, isUsed) {
            var row = root.querySelector('[data-part="' + id + '"]');
            var option = pick.querySelector('option[value="' + id + '"]');
            row.hidden = !isUsed;
            option.hidden = option.disabled = isUsed;
            var check = row.querySelector("[type=checkbox]");
            check.checked = isUsed;
            check.dispatchEvent(new Event("change", {bubbles: true}));
            return row;
        }

        if (pick) {
            pick.addEventListener("change", function () {
                if (!pick.value) return;
                var row = usePart(pick.value, true);
                pick.value = "";
                window.markUnsaved(form);
                row.querySelector(".made-with__note").focus();
            });
        }

        /* A known ingredient brings its unit and aisle, unless they were already chosen. */
        var known = new Map();
        root.querySelectorAll("#known-ingredients option").forEach(function (option) {
            known.set(option.value.toLowerCase(), option.dataset);
        });

        function setAisle(row, aisle) {
            var select = box(row, "Category");
            if (Array.from(select.options).some(function (option) { return option.value === aisle; })) select.value = aisle;
        }

        function keepChoices(row) {
            row._chosen = {Unit: true, Category: true};
        }

        allRows().forEach(function (row) {
            if (!isEmpty(row)) keepChoices(row);
        });
        root.addEventListener("input", function (event) {
            var row = event.target.closest("[data-ingredient-row]");
            var field = event.target.getAttribute("data-ri-field");
            if (!row || !field) return;
            row._chosen = row._chosen || {};
            if (field !== "Name") {
                row._chosen[field] = true;
                return;
            }
            var item = known.get(event.target.value.trim().toLowerCase());
            if (!item) return;
            if (!row._chosen.Unit) box(row, "Unit").value = item.unit;
            if (!row._chosen.Category) setAisle(row, item.aisle);
        });

        root.addEventListener("click", function (event) {
            if (event.target.closest("[data-ingredient-add]")) {
                box(addRow(event.target.closest("[data-new-part], [data-recipe-own]")), "Name").focus();
                return;
            }
            if (event.target.closest("[data-new-part-add]")) {
                var part = addPart("Dough", "");
                addRow(part);
                part.querySelector('[data-new-part-field="Kind"]').focus();
                return;
            }
            var unused = event.target.closest("[data-part-remove]");
            if (unused) {
                usePart(unused.closest("[data-part]").dataset.part, false);
                pick.focus();
                window.markUnsaved(form);
                return;
            }
            var remove = event.target.closest("[data-ingredient-remove], [data-new-part-remove]");
            if (!remove) return;
            remove.closest(remove.hasAttribute("data-new-part-remove") ? "[data-new-part]" : "[data-ingredient-row]").remove();
            reindex();
            window.markUnsaved(form);
        });

        /* Fill in from a recipe */
        var text = root.querySelector("[data-recipe-text]");
        var readButton = root.querySelector("[data-recipe-read]");
        var photo = root.querySelector("[data-recipe-photo]"); // only there when the AI helper is on
        var photoButton = photo && root.querySelector("[data-recipe-photo-button]");
        var attached = root.querySelector("[data-recipe-attached]");
        var file = null;
        var status = root.querySelector("[data-recipe-status]");
        var reading = false;

        function fillRows(group, lines, rolls) {
            var scale = 1;
            if (rolls > 0) {
                if (rows(group).every(isEmpty)) {
                    makesOf(group).value = rolls;
                } else {
                    scale = (Number(makesOf(group).value) || 12) / rolls;
                }
            }
            var empty = rows(group).filter(isEmpty);
            lines.forEach(function (line) {
                var row = empty.shift() || addRow(group);
                box(row, "Name").value = line.name;
                box(row, "Quantity").value = line.quantity > 0 ? Math.max(0.001, Math.round(line.quantity * scale * 1000) / 1000) : "";
                box(row, "Unit").value = line.unit || "";
                setAisle(row, line.category);
                keepChoices(row);
            });
        }

        function fillNewPart(part, rolls, name) {
            var bake = (form.querySelector("[name='Input.Name']") || {}).value || form.dataset.bakeName || "";
            fillRows(addPart(part.kind, name || (bake.trim() ? bake.trim() + " " + part.kind.toLowerCase() : part.kind)), part.lines, part.rolls || rolls);
        }

        /* A part she already has is added instead of typed in again, and she can still say it's a different one. */
        function link(part, rolls) {
            if (!document.getElementById("part-" + part.sameAs.id)) {
                fillNewPart(part, rolls, "");
                return;
            }
            usePart(part.sameAs.id, true);
            var item = document.createElement("li");
            item.append(part.kind + ": " + (part.differs
                ? "looks like your " + part.sameAs.name + ", but the amounts are different. Your saved one is added. "
                : "it's your " + part.sameAs.name + ", so that's added. "));
            if (part.lines.length > 0) {
                var button = document.createElement("button");
                button.type = "button";
                button.className = "btn btn-outline-primary btn-sm align-baseline";
                button.textContent = "Make a new one instead";
                button.addEventListener("click", function () {
                    usePart(part.sameAs.id, false);
                    item.remove();
                    fillNewPart(part, rolls, "");
                });
                item.append(button);
            }
            links.append(item);
        }

        function fill(recipe) {
            if (links) links.replaceChildren();
            recipe.parts.forEach(function (part) {
                if (part.sameAs) link(part, recipe.rolls);
                else fillNewPart(part, recipe.rolls, part.name);
            });
            if (recipe.lines.length > 0) fillRows(own, recipe.lines, recipe.rolls);
            window.markUnsaved(form);
        }

        function hasAllergens() {
            var allergens = form.querySelector("[name='Input.Allergens']");
            return !!allergens && allergens.value.trim() !== "";
        }

        /* What the AI says, then what the site found in its answer. */
        function showResult(answer, hadOwn, alsoAllergens) {
            var added = answer.parts.filter(function (part) { return !part.sameAs; });
            var count = added.reduce(function (sum, part) { return sum + part.lines.length; }, answer.lines.length);
            var linked = answer.parts.length - added.length;
            var usedAi = photo && !answer.problem;
            var title = document.createElement("strong");
            title.textContent = usedAi ? "Note from AI" : "Read without AI";
            var list = document.createElement("ul");
            [
                answer.problem,
                count > 0 && "Added " + count + (count === 1 ? " ingredient." : " ingredients."),
                linked > 0 && "Found " + linked + (linked === 1 ? " part" : " parts") + " you already have.",
                alsoAllergens && "The allergens and ingredients list get filled in too.",
                !alsoAllergens && hasAllergens() && "The allergens were not changed, so check that they still fit.",
                answer.skipped.length > 0 && "Not added, no clear amount: " + answer.skipped.join("; ") + ".",
                !answer.rolls && count > 0 && "The recipe doesn't say how many it makes, so check Makes.",
                hadOwn && answer.parts.length > 0 && "This bake already had ingredients under Only in this bake. Remove any that are now in twice.",
                "Check everything, then save."
            ].filter(Boolean).forEach(function (line) {
                var item = document.createElement("li");
                item.textContent = line;
                list.append(item);
            });
            status.replaceChildren(title);
            if (usedAi && answer.note) {
                var said = document.createElement("p");
                said.textContent = "“" + answer.note + "”";
                status.append(said);
            }
            status.append(list);
        }

        /* The photo waits here until it is sent with the message. */
        function attach(chosen) {
            file = chosen || null;
            if (file) status.replaceChildren();
            attached.hidden = !file;
            attached.querySelector("[data-recipe-attached-name]").textContent = file ? file.name : "";
        }

        async function read() {
            if (reading) return;
            if (!file && !text.value.trim()) {
                status.textContent = photo ? "Paste a recipe or add a photo first." : "Paste a recipe first.";
                text.focus();
                return;
            }
            reading = true;
            readButton.disabled = true;
            if (photoButton) photoButton.disabled = true;
            text.readOnly = true;
            status.textContent = "Reading…";
            var body = new FormData();
            body.append("__RequestVerificationToken", form.querySelector("[name=__RequestVerificationToken]").value);
            body.append("message", text.value);
            body.append("withParts", newParts ? "true" : "false");
            if (file) body.append("photo", file);
            try {
                var response = await fetch("/owner/read-recipe", {method: "POST", body: body});
                var answer = await response.json();
                if (response.ok) {
                    var hadOwn = rows(own).some(function (row) { return !isEmpty(row); });
                    fill(answer);
                    text.value = "";
                    attach(null);
                    var alsoAllergens = fillAllergens(!answer.problem);
                    showResult(answer, hadOwn, alsoAllergens);
                } else {
                    status.textContent = answer.error || "That didn't work. Try again.";
                }
            } catch {
                status.textContent = "That didn't work. Check your connection, then try again.";
            }
            reading = text.readOnly = false;
            readButton.disabled = false;
            if (photoButton) photoButton.disabled = false;
        }

        readButton.addEventListener("click", function () { read(); });
        if (photo) {
            photoButton.addEventListener("click", function () { photo.click(); });
            photo.addEventListener("change", function () {
                if (photo.files[0]) attach(photo.files[0]);
                photo.value = "";
                text.focus();
            });
            attached.querySelector("[data-recipe-attached-remove]").addEventListener("click", function () {
                attach(null);
                text.focus();
            });
            text.addEventListener("paste", function (event) {
                var image = Array.from(event.clipboardData.files).find(function (item) { return /^image\/(png|jpeg)$/.test(item.type); });
                if (!image) return;
                event.preventDefault();
                attach(image);
            });
        }

        /* "Work it out from the recipe" takes the place of a typed cost */
        var fromRecipe = form.querySelector("input[type=checkbox][name='Input.CostFromRecipe']");
        var cost = form.querySelector("[name='Input.UnitCost']");
        if (fromRecipe && cost) {
            fromRecipe.addEventListener("change", function () { cost.disabled = fromRecipe.checked; });
        }

        var fillAllergens = listenForDescribe(form, allRows, box);
        reindex();
    }

    /* "Fill in from the recipe" next to the allergens. Only fills the boxes; the owner checks and saves. Returns a function
       that does it for a recipe that was just read, unless something is written there already. */
    function listenForDescribe(form, allRows, box) {
        var button = form.querySelector("[data-recipe-describe=on]"); // grayed out while the AI helper is off
        if (!button) return function () { return false; };
        var status = form.querySelector("[data-recipe-describe-status]");
        var flagged = form.querySelector("[data-recipe-flagged]");
        var allergens = form.querySelector("[name='Input.Allergens']");
        var ingredients = form.querySelector("[name='Input.Ingredients']");

        var label = button.textContent;
        var filledFrom = null;
        var asking = false;

        function recipeNow() {
            return JSON.stringify(Array.from(askAbout().entries()).slice(1));
        }

        // Nothing to ask again until the recipe changes or the boxes are emptied.
        function refresh() {
            if (asking) return;
            var isDone = filledFrom !== null && filledFrom === recipeNow() && !isBlank();
            button.disabled = isDone;
            button.textContent = isDone ? "Filled in by AI" : label;
        }

        async function describe(body) {
            var asked = recipeNow();
            asking = true;
            flagged.hidden = true;
            button.disabled = allergens.readOnly = ingredients.readOnly = true;
            status.textContent = "Reading…";
            try {
                var response = await fetch("/owner/describe-recipe", {method: "POST", body: body});
                var answer = await response.json();
                if (response.ok) {
                    allergens.value = answer.allergens;
                    ingredients.value = answer.ingredients;
                    filledFrom = asked;
                    window.markUnsaved(form);
                    status.textContent = "Check this yourself before you save: customers with allergies rely on it.";
                    flagged.querySelector("[data-recipe-flagged-names]").textContent = answer.check.join(", ");
                    flagged.hidden = answer.check.length === 0;
                } else {
                    status.textContent = answer.error || "That didn't work. Try again.";
                }
            } catch {
                status.textContent = "That didn't work. Check your connection, then try again.";
            }
            allergens.readOnly = ingredients.readOnly = false;
            asking = false;
            refresh();
        }

        function askAbout() {
            var body = new FormData();
            body.append("__RequestVerificationToken", form.querySelector("[name=__RequestVerificationToken]").value);
            allRows().forEach(function (row) {
                var name = box(row, "Name").value.trim();
                if (name) body.append("names", name);
            });
            form.querySelectorAll("[name='Input.PartIds']:checked").forEach(function (part) {
                body.append("partIds", part.value);
            });
            return body;
        }

        function isBlank() {
            return !allergens.value.trim() && !ingredients.value.trim();
        }

        form.addEventListener("input", refresh);
        form.addEventListener("change", refresh);
        form.addEventListener("click", function () { setTimeout(refresh); }); // a row can be removed

        button.addEventListener("click", function () {
            var body = askAbout();
            if (!body.has("names") && !body.has("partIds")) {
                status.textContent = "Add the recipe's ingredients first.";
                return;
            }
            if (isBlank()) {
                describe(body);
                return;
            }
            window.askBakery({
                title: "Replace what's there?",
                text: "The allergens and the ingredients list are filled in again from the recipe.",
                actions: [{label: "Replace", primary: true, run: function () { describe(body); }}]
            });
        });

        return function (usedAi) {
            var isNeeded = usedAi && isBlank() && !asking;
            if (isNeeded) describe(askAbout());
            else refresh();
            return isNeeded;
        };
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", initRecipeIngredients);
    } else {
        initRecipeIngredients();
    }
    document.addEventListener("htmx:afterSettle", initRecipeIngredients);
})();
