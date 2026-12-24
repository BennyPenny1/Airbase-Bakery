/* Draws the season behind the homepage hero (_SeasonScene.cshtml) and runs its on/off switch (_SeasonBorder.cshtml).
   Each motion gets the scene and returns a function that draws one frame. `seconds` is the time since the last frame. */
(() => {
    "use strict";

    const STORAGE_KEY = "season-effect";
    const TURN = Math.PI * 2;
    const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
    const between = (low, high) => low + Math.random() * (high - low);
    const pick = list => list[Math.floor(Math.random() * list.length)];
    const many = (count, create) => Array.from({ length: Math.round(count) }, (_, index) => create(index));

    // Storage can be blocked; the choice then lasts until the page is reloaded.
    let choice = null;
    try { choice = localStorage.getItem(STORAGE_KEY); } catch { /* keep the default */ }
    const isOn = () => choice ? choice === "on" : !reducedMotion.matches;

    /* Brings a piece back on the other side once it has left the band. */
    function wrap(piece, scene, margin) {
        const width = scene.width + margin * 2;
        piece.x = ((piece.x + margin) % width + width) % width - margin;
    }

    const motions = {
        /* Fine far flakes, a few soft near ones, and the odd crystal, all leaning with the same slow wind. */
        snow({ context, paper, area, amount, speed }, scene) {
            const flakes = many(Math.min(area / 6500, 130) * amount, index => {
                const near = Math.random() ** 2.2;
                return {
                    x: Math.random() * scene.width, y: Math.random() * scene.height, near,
                    crystal: index % 13 === 0, angle: between(0, TURN), phase: between(0, TURN)
                };
            });
            return (seconds, time) => {
                const wind = Math.sin(time * 0.17) * 16 + Math.sin(time * 0.43) * 7;
                context.fillStyle = context.strokeStyle = paper;
                for (const flake of flakes) {
                    flake.y += (13 + 34 * flake.near) * speed * seconds;
                    flake.x += (wind * (0.35 + flake.near) + Math.sin(time * 0.9 + flake.phase) * 7) * seconds;
                    if (flake.y > scene.height + 14) {
                        flake.y = -14;
                        flake.x = Math.random() * scene.width;
                    }
                    wrap(flake, scene, 14);
                    context.globalAlpha = 0.28 + 0.5 * flake.near;
                    if (flake.crystal) {
                        crystal(context, flake.x, flake.y, 5 + 5 * flake.near, flake.angle + time * 0.2);
                    } else {
                        context.beginPath();
                        context.arc(flake.x, flake.y, 0.8 + 2.4 * flake.near, 0, TURN);
                        context.fill();
                    }
                }
            };
        },

        /* Petals, leaves and paper: they swing from side to side and turn over as they fall. */
        tumble({ context, paper, brass, shapes, area, amount, speed, oneColor }, scene) {
            const pieces = many(Math.min(Math.max(area / 24000, 12), 44) * amount, () => {
                const near = Math.random();
                return {
                    x: Math.random() * scene.width, y: Math.random() * scene.height, near, shape: pick(shapes),
                    size: 0.5 + 0.85 * near, swing: between(0, TURN), rate: between(0.7, 1.15),
                    flip: between(0, TURN), flipRate: between(0.5, 1.3), tilt: between(0, TURN),
                    front: oneColor || Math.random() < 0.5 ? brass : paper
                };
            });
            return seconds => {
                for (const piece of pieces) {
                    piece.swing += piece.rate * speed * seconds;
                    piece.flip += piece.flipRate * speed * seconds;
                    // Falls fastest through the middle of each swing, as paper does.
                    piece.y += (12 + 22 * piece.near) * (0.65 + 0.7 * Math.cos(piece.swing) ** 2) * speed * seconds;
                    piece.x += Math.cos(piece.swing) * (22 + 20 * piece.near) * speed * seconds;
                    if (piece.y > scene.height + 20) {
                        piece.y = -20;
                        piece.x = Math.random() * scene.width;
                    }
                    wrap(piece, scene, 20);
                    const turned = Math.cos(piece.flip);
                    context.save();
                    context.translate(piece.x, piece.y);
                    context.rotate(piece.tilt + Math.sin(piece.swing) * 0.7);
                    context.scale(piece.size * (Math.abs(turned) * 0.88 + 0.12), piece.size);
                    context.globalAlpha = (0.3 + 0.45 * piece.near) * (turned > 0 ? 1 : 0.72);
                    context.fillStyle = piece.front;
                    context.fill(piece.shape);
                    context.restore();
                }
            };
        },

        /* Hearts float up, swaying, and fade before the top. */
        rise({ context, paper, brass, shapes, area, amount, speed }, scene) {
            const pieces = many(Math.min(Math.max(area / 30000, 10), 30) * amount, index => ({
                x: Math.random() * scene.width, y: Math.random() * scene.height, near: Math.random(),
                phase: between(0, TURN), shape: pick(shapes), color: index % 3 ? brass : paper, open: index % 4 === 0
            }));
            return (seconds, time) => {
                for (const piece of pieces) {
                    piece.y -= (10 + 18 * piece.near) * speed * seconds;
                    if (piece.y < -20) {
                        piece.y = scene.height + 20;
                        piece.x = Math.random() * scene.width;
                    }
                    const sway = Math.sin(time * 0.6 + piece.phase);
                    const size = 0.4 + 0.75 * piece.near;
                    context.save();
                    context.translate(piece.x + sway * 12, piece.y);
                    context.rotate(sway * 0.22);
                    context.scale(size, size);
                    context.globalAlpha = (0.3 + 0.45 * piece.near) * Math.min(1, Math.max(0, piece.y / scene.height * 3));
                    context.fillStyle = context.strokeStyle = piece.color;
                    context.lineWidth = 1.5 / size;
                    if (piece.open) context.stroke(piece.shape); else context.fill(piece.shape);
                    context.restore();
                }
            };
        },

        /* A spark climbs, opens, and its trails droop and burn out. */
        fireworks({ context, paper, brass, speed }, scene) {
            const rockets = [];
            const sparks = [];
            let wait = 0.3;
            const launch = () => rockets.push({
                x: between(0.08, 0.92) * scene.width, y: scene.height, top: between(0.14, 0.5) * scene.height,
                color: pick([brass, paper])
            });
            const open = rocket => {
                const size = between(150, 250);
                const count = 48;
                for (let i = 0; i < count; i++) {
                    const inner = i % 4 === 0;
                    const angle = i / count * TURN + between(-0.05, 0.05);
                    const push = size * (inner ? 0.5 : between(0.92, 1.05));
                    sparks.push({
                        x: rocket.x, y: rocket.y, vx: Math.cos(angle) * push, vy: Math.sin(angle) * push,
                        age: 0, life: between(1.5, 2.2), color: inner ? paper : rocket.color, trail: []
                    });
                }
            };
            return seconds => {
                wait -= seconds * speed;
                if (wait <= 0) {
                    launch();
                    wait = between(1.3, 2.8);
                }
                context.lineCap = "round";
                for (let i = rockets.length - 1; i >= 0; i--) {
                    const rocket = rockets[i];
                    rocket.y -= Math.max(60, (rocket.y - rocket.top) * 2.4) * seconds;
                    context.globalAlpha = 0.55;
                    context.strokeStyle = rocket.color;
                    context.lineWidth = 1.4;
                    context.beginPath();
                    context.moveTo(rocket.x, rocket.y);
                    context.lineTo(rocket.x, rocket.y + 16);
                    context.stroke();
                    if (rocket.y <= rocket.top) {
                        open(rocket);
                        rockets.splice(i, 1);
                    }
                }
                for (let i = sparks.length - 1; i >= 0; i--) {
                    const spark = sparks[i];
                    spark.age += seconds;
                    if (spark.age >= spark.life) {
                        sparks.splice(i, 1);
                        continue;
                    }
                    const drag = Math.exp(-2.1 * seconds);
                    spark.vx *= drag;
                    spark.vy = spark.vy * drag + 34 * seconds;
                    spark.trail.push([spark.x, spark.y]);
                    if (spark.trail.length > 26) spark.trail.shift();
                    spark.x += spark.vx * seconds;
                    spark.y += spark.vy * seconds;
                    context.globalAlpha = 0.95 * (1 - spark.age / spark.life);
                    context.strokeStyle = spark.color;
                    context.lineWidth = 1.8;
                    context.beginPath();
                    context.moveTo(...spark.trail[0]);
                    for (const point of spark.trail) context.lineTo(...point);
                    context.lineTo(spark.x, spark.y);
                    context.stroke();
                }
            };
        },

        /* Bats cross in a loose group, flapping, gliding and bobbing. */
        flight({ context, paper, brass, amount, speed }, scene) {
            const wing = new Path2D("M0-3L1.5-6.4L2.9-3.2C6-3.8 8-8 14-10C19-10.6 23-7.6 25-2C21-4 18.4-2.4 17.6 1.4C14.6-1.6 11-.6 9.6 3C7 1 4 2 0 8.4Z");
            const bats = many(Math.min(Math.max(scene.width / 95, 6), 14) * amount, index => {
                const near = Math.random();
                return {
                    x: Math.random() * scene.width, y: between(0.08, 0.85) * scene.height, near,
                    phase: between(0, TURN), beat: between(9, 13), way: index % 4 ? 1 : -1, color: index % 5 ? paper : brass
                };
            });
            return (seconds, time) => {
                for (const bat of bats) {
                    bat.x += bat.way * (24 + 44 * bat.near) * speed * seconds;
                    if (bat.x > scene.width + 40 || bat.x < -40) {
                        bat.x = bat.way > 0 ? -40 : scene.width + 40;
                        bat.y = between(0.08, 0.85) * scene.height;
                    }
                    const bob = time * 0.9 + bat.phase;
                    // Beats in bursts, then holds its wings out for a moment.
                    const effort = Math.min(1, Math.max(0, Math.sin(time * 0.8 + bat.phase * 2) * 2 + 1.1));
                    const flap = Math.sin(time * bat.beat + bat.phase) * effort;
                    const size = 0.35 + 0.65 * bat.near;
                    context.save();
                    context.translate(bat.x, bat.y + Math.sin(bob) * 16 - flap * 2.5 * size);
                    context.rotate(Math.cos(bob) * 0.16 * bat.way);
                    context.globalAlpha = 0.26 + 0.44 * bat.near;
                    context.fillStyle = bat.color;
                    for (const side of [1, -1]) {
                        context.save();
                        context.transform(side * size * (0.8 + 0.2 * flap), 0.34 * flap * size, 0, size, 0, 0);
                        context.fill(wing);
                        context.restore();
                    }
                    context.restore();
                }
            };
        },

        /* A night sky. Each star brightens in its own time, and the largest ones catch the light. */
        twinkle({ context, paper, brass, area, amount, speed }, scene) {
            const stars = many(Math.min(area / 8000, 95) * amount, index => ({
                x: Math.random() * scene.width, y: Math.random() * scene.height, size: Math.random() ** 3,
                phase: between(0, TURN), rate: between(0.35, 0.95), color: index % 5 ? paper : brass
            }));
            return (_, time) => {
                for (const star of stars) {
                    const glow = (Math.sin(time * star.rate * speed + star.phase) + 1) / 2;
                    context.globalAlpha = 0.16 + 0.6 * glow * (0.4 + 0.6 * star.size);
                    context.fillStyle = star.color;
                    context.beginPath();
                    if (star.size > 0.42) {
                        const long = (4 + 9 * star.size) * (0.55 + 0.45 * glow);
                        const short = long * 0.13;
                        for (let i = 0; i < 8; i++) {
                            const reach = i % 2 ? short : long;
                            context.lineTo(star.x + Math.cos(i * TURN / 8) * reach, star.y + Math.sin(i * TURN / 8) * reach);
                        }
                    } else {
                        context.arc(star.x, star.y, 0.7 + 1.9 * star.size, 0, TURN);
                    }
                    context.fill();
                }
            };
        },

        /* A train of gears along the bottom. Each one drives the next, so their teeth always mesh. */
        gears({ context, paper, brass, speed }, scene) {
            const PITCH = 6.2;
            const teeth = [26, 14, 34, 18, 12, 30, 16];
            const gears = [];
            const floor = scene.height - 30;
            for (let i = 0, x = -10, y = floor; x < scene.width + 130; i++) {
                const count = teeth[i % teeth.length];
                const radius = count * PITCH / 2;
                const previous = gears.at(-1);
                let from = 0;
                if (previous) {
                    // Alternates up and down along the line, as a real train is laid out.
                    const reach = previous.radius + radius;
                    from = Math.asin(Math.max(-0.8, Math.min(0.8, (floor - (i % 2 ? 62 : 0) - previous.y) / reach)));
                    x = previous.x + Math.cos(from) * reach;
                    y = previous.y + Math.sin(from) * reach;
                }
                gears.push({ x, y, count, radius, from, shape: gear(count, radius, PITCH), color: i % 2 ? paper : brass });
            }
            return (_, time) => {
                let angle = time * 0.09 * speed;
                gears.forEach((wheel, i) => {
                    if (i) {
                        const driver = gears[i - 1];
                        angle = wheel.from + Math.PI + (Math.PI - (angle - wheel.from) * driver.count) / wheel.count;
                    }
                    context.save();
                    context.translate(wheel.x, wheel.y);
                    context.rotate(angle);
                    context.strokeStyle = context.fillStyle = wheel.color;
                    context.lineWidth = 1.4;
                    context.globalAlpha = 0.09;
                    context.fill(wheel.shape, "evenodd");
                    context.globalAlpha = 0.34;
                    context.stroke(wheel.shape);
                    context.restore();
                });
            };
        }
    };

    /* A gear's outline, with its spokes' openings and center hole. */
    function gear(count, radius, pitch) {
        const path = new Path2D();
        const root = radius - pitch * 0.62;
        const tip = radius + pitch * 0.5;
        for (let i = 0; i < count; i++) {
            for (const [offset, reach] of [[-0.3, root], [-0.16, tip], [0.16, tip], [0.3, root]]) {
                const angle = (i + offset) * TURN / count;
                path.lineTo(Math.cos(angle) * reach, Math.sin(angle) * reach);
            }
        }
        path.closePath();
        const spokes = count > 20 ? 6 : 4;
        const outer = root - 8;
        const inner = radius * 0.3;
        for (let i = 0; outer - inner > 6 && i < spokes; i++) {
            const start = i * TURN / spokes;
            const end = start + TURN / spokes;
            const opening = new Path2D();
            opening.arc(0, 0, outer, start + 4 / outer, end - 4 / outer);
            opening.arc(0, 0, inner, end - 4 / inner, start + 4 / inner, true);
            opening.closePath();
            path.addPath(opening);
        }
        path.moveTo(radius * 0.14, 0);
        path.arc(0, 0, radius * 0.14, 0, TURN);
        return path;
    }

    function crystal(context, x, y, radius, angle) {
        context.save();
        context.translate(x, y);
        context.rotate(angle);
        context.lineWidth = 1;
        context.beginPath();
        for (let arm = 0; arm < 6; arm++) {
            context.rotate(TURN / 6);
            context.moveTo(0, 0);
            context.lineTo(0, -radius);
            context.moveTo(-radius * 0.28, -radius * 0.86);
            context.lineTo(0, -radius * 0.55);
            context.lineTo(radius * 0.28, -radius * 0.86);
        }
        context.stroke();
        context.restore();
    }

    function start(canvas) {
        const context = canvas.getContext("2d");
        const effect = JSON.parse(canvas.dataset.effect);
        const theme = getComputedStyle(document.documentElement);
        const shapes = effect.shapes.map(shape => new Path2D(shape));
        const scene = { width: 0, height: 0 };
        let draw = null;
        let frame = 0;
        let last = 0;
        let time = between(0, 60);
        let onScreen = false;

        function resize() {
            const { width, height } = canvas.getBoundingClientRect();
            if (!width || !height) return;
            const density = Math.min(window.devicePixelRatio || 1, 2);
            canvas.width = Math.round(width * density);
            canvas.height = Math.round(height * density);
            context.setTransform(density, 0, 0, density, 0, 0);
            // Small height changes, as when a font loads, keep the pieces where they are.
            const redraw = !draw || Math.abs(width - scene.width) > 40;
            Object.assign(scene, { width, height });
            if (!redraw) return;
            draw = motions[effect.motion]({
                context, shapes, area: width * height, amount: effect.amount, speed: effect.speed, oneColor: effect.oneColor,
                paper: theme.getPropertyValue("--color-surface").trim(), brass: theme.getPropertyValue("--color-secondary").trim()
            }, scene);
        }

        function step(now) {
            // After a pause, continue from here instead of jumping ahead.
            const seconds = Math.min((now - last) / 1000, 0.05);
            last = now;
            time += seconds;
            context.clearRect(0, 0, scene.width, scene.height);
            draw?.(seconds, time);
            frame = requestAnimationFrame(step);
        }

        function update() {
            cancelAnimationFrame(frame);
            if (onScreen && !document.hidden && isOn()) {
                last = performance.now();
                frame = requestAnimationFrame(step);
            } else if (!isOn()) {
                context.clearRect(0, 0, scene.width, scene.height);
            }
        }

        const sizes = new ResizeObserver(resize);
        const views = new IntersectionObserver(([entry]) => {
            onScreen = entry.isIntersecting;
            update();
        });
        resize();
        sizes.observe(canvas);
        views.observe(canvas);
        document.addEventListener("visibilitychange", update);
        return {
            canvas,
            update,
            stop() {
                cancelAnimationFrame(frame);
                sizes.disconnect();
                views.disconnect();
                document.removeEventListener("visibilitychange", update);
            }
        };
    }

    let running = null;

    function refresh() {
        const button = document.getElementById("season-switch");
        if (button) {
            button.textContent = `Turn ${isOn() ? "off" : "on"} ${button.dataset.effectName}`;
            button.hidden = false;
        }
        running?.update();
    }

    /* Runs again after htmx swaps the page. */
    function mount() {
        const canvas = document.getElementById("season-scene");
        if (running?.canvas !== canvas) {
            running?.stop();
            running = canvas ? start(canvas) : null;
        }
        refresh();
    }

    document.addEventListener("click", event => {
        if (!event.target.closest("#season-switch")) return;
        choice = isOn() ? "off" : "on";
        try { localStorage.setItem(STORAGE_KEY, choice); } catch { /* applies to this page only */ }
        refresh();
    });
    window.addEventListener("storage", event => {
        if (event.key !== STORAGE_KEY) return;
        choice = event.newValue;
        refresh();
    });
    reducedMotion.addEventListener("change", refresh);
    document.addEventListener("htmx:afterSettle", mount);
    document.addEventListener("htmx:historyRestore", mount);
    mount();
})();
