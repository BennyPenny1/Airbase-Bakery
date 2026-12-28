/* Custom Little Drum calendar popover for all input[type="date"] fields.
   Keeps the underlying ISO yyyy-MM-dd value synced and fires input/change events. */
(function () {
    "use strict";

    var MONTH_NAMES = [
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December"
    ];
    var DAY_LABELS = ["Su", "Mo", "Tu", "We", "Th", "Fr", "Sa"];
    var activePopover = null;
    var activeInput = null;

    function pad(n) { return String(n).padStart(2, "0"); }

    function toIso(d) {
        return d.getFullYear() + "-" + pad(d.getMonth() + 1) + "-" + pad(d.getDate());
    }

    function parseIso(iso) {
        if (!iso || !/^\d{4}-\d{2}-\d{2}$/.test(iso)) return null;
        var p = iso.split("-").map(Number);
        return new Date(p[0], p[1] - 1, p[2]);
    }

    function formatDisplay(iso) {
        var d = parseIso(iso);
        if (!d) return "";
        return pad(d.getMonth() + 1) + "/" + pad(d.getDate()) + "/" + d.getFullYear();
    }

    function closePopover(returnFocus) {
        if (returnFocus && activeInput) activeInput._ldDateTrigger.focus({preventScroll: true});
        if (activePopover && activePopover.parentNode) {
            activePopover.parentNode.removeChild(activePopover);
        }
        activePopover = null;
        activeInput = null;
    }

    function syncDisplay(input) {
        var btn = input._ldDateTrigger;
        if (!btn) return;
        var label = btn.querySelector(".ld-dp-value");
        if (label) {
            var disp = formatDisplay(input.value);
            label.textContent = disp || "mm/dd/yyyy";
            label.classList.toggle("is-placeholder", !disp);
        }
        btn.disabled = !!input.disabled;
    }

    function openPopover(input, trigger) {
        if (activeInput === input) {
            closePopover();
            return;
        }
        closePopover();

        var selected = parseIso(input.value);
        var today = new Date();
        today.setHours(0, 0, 0, 0);
        var viewYear = (selected || today).getFullYear();
        var viewMonth = (selected || today).getMonth();
        var minIso = input.getAttribute("min") || "";
        var maxIso = input.getAttribute("max") || "";

        var pop = document.createElement("div");
        pop.className = "ld-date-picker";
        pop.setAttribute("role", "dialog");
        pop.setAttribute("aria-label", "Choose a date");

        function render() {
            pop.replaceChildren();

            var head = document.createElement("div");
            head.className = "ld-dp-head";

            var title = document.createElement("strong");
            title.className = "ld-dp-title";
            title.textContent = MONTH_NAMES[viewMonth] + " " + viewYear;

            var nav = document.createElement("div");
            nav.className = "ld-dp-nav";

            var prev = document.createElement("button");
            prev.type = "button";
            prev.className = "ld-dp-nav-btn";
            prev.setAttribute("aria-label", "Previous month");
            prev.textContent = "\u2190";
            prev.addEventListener("click", function (e) {
                e.stopPropagation();
                viewMonth--;
                if (viewMonth < 0) { viewMonth = 11; viewYear--; }
                render();
                pop.querySelectorAll(".ld-dp-nav-btn")[0].focus();
            });

            var next = document.createElement("button");
            next.type = "button";
            next.className = "ld-dp-nav-btn";
            next.setAttribute("aria-label", "Next month");
            next.textContent = "\u2192";
            next.addEventListener("click", function (e) {
                e.stopPropagation();
                viewMonth++;
                if (viewMonth > 11) { viewMonth = 0; viewYear++; }
                render();
                pop.querySelectorAll(".ld-dp-nav-btn")[1].focus();
            });

            nav.appendChild(prev);
            nav.appendChild(next);
            head.appendChild(title);
            head.appendChild(nav);
            pop.appendChild(head);

            var dow = document.createElement("div");
            dow.className = "ld-dp-grid ld-dp-dow";
            DAY_LABELS.forEach(function (l) {
                var s = document.createElement("span");
                s.textContent = l;
                dow.appendChild(s);
            });
            pop.appendChild(dow);

            var grid = document.createElement("div");
            grid.className = "ld-dp-grid";

            var firstDay = new Date(viewYear, viewMonth, 1).getDay();
            var daysInMonth = new Date(viewYear, viewMonth + 1, 0).getDate();
            var prevDays = new Date(viewYear, viewMonth, 0).getDate();

            for (var i = 0; i < 42; i++) {
                var cellDate;
                var outside = false;
                if (i < firstDay) {
                    cellDate = new Date(viewYear, viewMonth - 1, prevDays - firstDay + 1 + i);
                    outside = true;
                } else if (i >= firstDay + daysInMonth) {
                    cellDate = new Date(viewYear, viewMonth + 1, i - (firstDay + daysInMonth) + 1);
                    outside = true;
                } else {
                    cellDate = new Date(viewYear, viewMonth, i - firstDay + 1);
                }

                var iso = toIso(cellDate);
                var btn = document.createElement("button");
                btn.type = "button";
                btn.className = "ld-dp-day";
                btn.textContent = String(cellDate.getDate());
                if (outside) btn.classList.add("is-outside");
                if (iso === input.value) btn.classList.add("is-selected");
                if (iso === toIso(today)) btn.classList.add("is-today");

                var disabled = (minIso && iso < minIso) || (maxIso && iso > maxIso);
                btn.disabled = !!disabled;

                (function (pickedIso) {
                    btn.addEventListener("click", function (e) {
                        e.stopPropagation();
                        input.value = pickedIso;
                        input.dispatchEvent(new Event("input", { bubbles: true }));
                        input.dispatchEvent(new Event("change", { bubbles: true }));
                        syncDisplay(input);
                        closePopover(true);
                    });
                })(iso);

                grid.appendChild(btn);
            }
            pop.appendChild(grid);

            var foot = document.createElement("div");
            foot.className = "ld-dp-foot";

            var clearBtn = document.createElement("button");
            clearBtn.type = "button";
            clearBtn.className = "m-link ld-dp-action";
            clearBtn.textContent = "Clear";
            clearBtn.addEventListener("click", function (e) {
                e.stopPropagation();
                input.value = "";
                input.dispatchEvent(new Event("input", { bubbles: true }));
                input.dispatchEvent(new Event("change", { bubbles: true }));
                syncDisplay(input);
                closePopover(true);
            });

            var todayBtn = document.createElement("button");
            todayBtn.type = "button";
            todayBtn.className = "m-link ld-dp-action";
            todayBtn.textContent = "Today";
            todayBtn.addEventListener("click", function (e) {
                e.stopPropagation();
                var todayIso = toIso(today);
                if ((minIso && todayIso < minIso) || (maxIso && todayIso > maxIso)) return;
                input.value = todayIso;
                input.dispatchEvent(new Event("input", { bubbles: true }));
                input.dispatchEvent(new Event("change", { bubbles: true }));
                syncDisplay(input);
                closePopover(true);
            });

            foot.appendChild(clearBtn);
            foot.appendChild(todayBtn);
            pop.appendChild(foot);
        }

        render();
        document.body.appendChild(pop);

        var rect = trigger.getBoundingClientRect();
        var popW = pop.offsetWidth || 276;
        var popH = pop.offsetHeight || 310;
        var top = rect.bottom + window.scrollY + 4;
        var left = rect.left + window.scrollX;
        if (left + popW > window.scrollX + window.innerWidth - 12) {
            left = Math.max(12, window.scrollX + window.innerWidth - popW - 12);
        }
        if (rect.bottom + popH + 8 > window.innerHeight && rect.top > popH + 8) {
            top = rect.top + window.scrollY - popH - 4;
        }
        pop.style.top = top + "px";
        pop.style.left = left + "px";

        activePopover = pop;
        activeInput = input;

        // Arrow keys walk the days, and Tab stays in the calendar until it closes.
        pop.addEventListener("keydown", function (e) {
            var days = Array.from(pop.querySelectorAll(".ld-dp-day"));
            var step = {ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7}[e.key];
            var at = days.indexOf(document.activeElement);
            if (step && at >= 0) {
                e.preventDefault();
                var next = at + step;
                while (days[next] && days[next].disabled) next += step;
                if (days[next]) days[next].focus();
            } else if (e.key === "Tab") {
                var all = Array.from(pop.querySelectorAll("button:not(:disabled)"));
                var edge = e.shiftKey ? all[0] : all[all.length - 1];
                if (document.activeElement !== edge) return;
                e.preventDefault();
                (e.shiftKey ? all[all.length - 1] : all[0]).focus();
            }
        });
        var start = pop.querySelector(".is-selected:not(:disabled)") || pop.querySelector(".is-today:not(:disabled)") ||
            pop.querySelector(".ld-dp-day:not(:disabled)") || pop.querySelector("button");
        start.focus({preventScroll: true});
    }

    var labelCount = 0;

    function enhanceInput(input) {
        if (input.dataset.ldDateBound === "true" || input.dataset.nativeDate === "true") return;
        input.dataset.ldDateBound = "true";

        var wrap = document.createElement("div");
        wrap.className = "ld-dp-wrap";
        if (input.classList.contains("form-control-sm")) wrap.classList.add("is-sm");

        var trigger = document.createElement("button");
        trigger.type = "button";
        trigger.className = "ld-dp-trigger form-control" + (input.classList.contains("form-control-sm") ? " form-control-sm" : "");
        trigger.setAttribute("aria-haspopup", "dialog");

        var valSpan = document.createElement("span");
        valSpan.className = "ld-dp-value tabular-nums";

        var iconSpan = document.createElement("span");
        iconSpan.className = "ld-dp-icon";
        iconSpan.setAttribute("aria-hidden", "true");
        iconSpan.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="square"><rect x="3" y="5" width="18" height="16"/><path d="M16 3v4M8 3v4M3 10h18"/></svg>';

        trigger.appendChild(valSpan);
        trigger.appendChild(iconSpan);

        input.parentNode.insertBefore(wrap, input);
        wrap.appendChild(input);
        wrap.appendChild(trigger);

        input.classList.add("ld-dp-native");
        input.tabIndex = -1;
        input._ldDateTrigger = trigger;

        trigger.addEventListener("click", function (e) {
            e.preventDefault();
            e.stopPropagation();
            if (!input.disabled) openPopover(input, trigger);
        });

        input.addEventListener("input", function () { syncDisplay(input); });
        input.addEventListener("change", function () { syncDisplay(input); });

        // Setting input.value from script fires no event, so redraw the visible date whenever it is assigned.
        var nativeValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value");
        Object.defineProperty(input, "value", {
            configurable: true,
            get: function () { return nativeValue.get.call(input); },
            set: function (v) { nativeValue.set.call(input, v); syncDisplay(input); }
        });

        // Observe programmatic disabled attribute toggles (e.g. refund switch)
        if (typeof MutationObserver === "function") {
            var mo = new MutationObserver(function () { syncDisplay(input); });
            mo.observe(input, { attributes: true, attributeFilter: ["disabled", "value"] });
        }

        // Sync label association so clicking <label for="..."> opens our trigger cleanly
        if (input.id) {
            var label = document.querySelector('label[for="' + CSS.escape(input.id) + '"]');
            if (label && !label.dataset.ldDateLabelBound) {
                label.dataset.ldDateLabelBound = "true";
                label.addEventListener("click", function (e) {
                    if (!input.disabled) {
                        e.preventDefault();
                        trigger.focus();
                        openPopover(input, trigger);
                    }
                });
            }
        }

        // The button stands in for the field, so it needs the field's name as well as the date.
        var named = input.labels && input.labels[0];
        if (named) {
            if (!named.id) named.id = "ld-dp-label-" + (++labelCount);
            valSpan.id = named.id + "-value";
            trigger.setAttribute("aria-labelledby", named.id + " " + valSpan.id);
        }

        syncDisplay(input);
    }

    function boot() {
        document.querySelectorAll('input[type="date"]').forEach(enhanceInput);
    }

    document.addEventListener("click", function (e) {
        if (activePopover && !activePopover.contains(e.target) && (!activeInput || !activeInput._ldDateTrigger.contains(e.target))) {
            closePopover();
        }
    });
    document.addEventListener("keydown", function (e) {
        if (e.key === "Escape") closePopover(true);
    });

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", boot);
    } else {
        boot();
    }
    document.addEventListener("htmx:afterSettle", boot);
})();
