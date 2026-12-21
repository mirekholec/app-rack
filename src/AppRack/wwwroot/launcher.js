// Launcher: app tiles in a grid of 5 columns and 2 rows (more rows when there are more apps) that can be dragged to any cell.
// The layout is saved as data of its own app "launcher" (document launcher/layout/default) through app-storage.js.
(function(window) {
    "use strict";

    const LAYOUT_TYPE = "layout";
    const LAYOUT_VERSION = 1;
    const COLUMNS = 5;
    const ROWS = 2;
    const DRAG_THRESHOLD = 6;
    const LONG_PRESS_MS = 350;

    function cellCount(appCount) {
        return Math.max(COLUMNS * ROWS, Math.ceil(appCount / COLUMNS) * COLUMNS);
    }

    // Returns an array of cells (app ID or null). A saved position counts only when it is inside the grid and free;
    // other apps (new ones, invalid positions) get the first free cells in the order of the HTML.
    function resolveLayout(appIds, saved) {
        const cells = new Array(cellCount(appIds.length)).fill(null);
        const positions = saved && saved.version === LAYOUT_VERSION && saved.cells && typeof saved.cells === "object" ? saved.cells : {};
        const pending = [];
        for (const id of appIds) {
            const cell = Object.hasOwn(positions, id) ? positions[id] : undefined;
            if (Number.isInteger(cell) && cell >= 0 && cell < cells.length && cells[cell] === null) cells[cell] = id;
            else pending.push(id);
        }
        for (const id of pending) cells[cells.indexOf(null)] = id;
        return cells;
    }

    // Moves an app to the target cell; an occupied cell is swapped.
    function moveApp(cells, from, to) {
        const next = cells.slice();
        next[to] = cells[from];
        next[from] = cells[to];
        return next;
    }

    // Number of completely empty rows at the end of the grid; at least one row stays.
    function emptyTrailingRows(cells) {
        const rows = Math.ceil(cells.length / COLUMNS);
        let empty = 0;
        while (empty < rows - 1 && cells.slice((rows - empty - 1) * COLUMNS, (rows - empty) * COLUMNS).every((id) => !id)) empty++;
        return empty;
    }

    function serialize(cells) {
        const positions = {};
        cells.forEach((id, index) => {
            if (id) positions[id] = index;
        });
        return { version: LAYOUT_VERSION, cells: positions };
    }

    // Stored document text: null = no layout yet, broken JSON throws.
    function parse(text) {
        return text === null || text === undefined ? null : JSON.parse(text);
    }

    function appId(tile) {
        return tile.getAttribute("href").replaceAll("/", "");
    }

    function init(list) {
        const document = list.ownerDocument;
        const tiles = Array.from(list.querySelectorAll(".tile"));
        const byId = new Map(tiles.map((tile) => [appId(tile), tile]));
        const appIds = Array.from(byId.keys());
        const errorBox = document.getElementById("launcher-error");
        // No dragging until the layout is loaded (or after a read error or conflict), so a save never overwrites unknown data.
        let storage = null;
        let cells = resolveLayout(appIds, null);
        const slots = cells.map(() => {
            const slot = document.createElement("li");
            slot.className = "cell";
            return slot;
        });
        // On a narrow screen tiles just flow in cell order and dragging is off.
        const narrow = window.matchMedia("(max-width: 680px)");
        const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
        let drag = null;
        let suppressClick = false;

        function render() {
            slots.forEach((slot, index) => {
                const tile = cells[index] ? byId.get(cells[index]) : null;
                if (tile && tile.parentElement !== slot) slot.replaceChildren(tile);
                if (!tile) slot.replaceChildren();
                slot.classList.toggle("empty", !tile);
                if (tile) slot.removeAttribute("role");
                else slot.setAttribute("role", "none");
            });
            list.style.setProperty("--empty-rows", String(emptyTrailingRows(cells)));
        }

        function showError(message) {
            if (!errorBox) return;
            errorBox.textContent = message;
            errorBox.hidden = !message;
        }

        // app-storage.js queues the saves; a conflict (another window changed the layout) stops further dragging.
        function persist() {
            const layoutDoc = storage;
            if (!layoutDoc) return Promise.resolve(false);
            return layoutDoc.save(JSON.stringify(serialize(cells))).then(() => {
                showError("");
                return true;
            }, (error) => {
                console.error(error);
                if (error.conflict) {
                    storage = null;
                    showError(error.message);
                } else if (!error.loginRequired) {
                    showError("The layout could not be saved. " + error.message);
                }
                return false;
            });
        }

        async function load() {
            const layoutDoc = window.AppRackStorage.create("launcher").doc(LAYOUT_TYPE);
            let saved;
            try {
                saved = parse(await layoutDoc.load());
            } catch (error) {
                if (error.loginRequired) throw error;
                console.error(error);
                showError("The layout cannot be loaded, dragging is off. Try reloading the page.");
                return;
            }

            cells = resolveLayout(appIds, saved);
            render();
            storage = layoutDoc;
        }

        function cellAt(x, y) {
            const bounds = list.getBoundingClientRect();
            const margin = 40;
            if (x < bounds.left - margin || x > bounds.right + margin || y < bounds.top - margin || y > bounds.bottom + margin) return -1;
            let nearest = -1;
            let best = Infinity;
            slots.forEach((slot, index) => {
                const rect = slot.getBoundingClientRect();
                const distance = Math.hypot(x - (rect.left + rect.width / 2), y - (rect.top + rect.height / 2));
                if (distance < best) {
                    best = distance;
                    nearest = index;
                }
            });
            return nearest;
        }

        function setTarget(index) {
            if (index === drag.target) return;
            if (drag.target >= 0) slots[drag.target].classList.remove("drop-target");
            drag.target = index;
            if (index >= 0 && index !== drag.from) slots[index].classList.add("drop-target");
        }

        function start() {
            clearTimeout(drag.timer);
            drag.active = true;
            drag.tile.classList.add("dragging");
            list.classList.add("is-dragging");
        }

        function animateFrom(tile, before) {
            if (reducedMotion.matches || typeof tile.animate !== "function") return;
            const after = tile.getBoundingClientRect();
            const dx = before.left - after.left;
            const dy = before.top - after.top;
            if (!dx && !dy) return;
            tile.animate([{ transform: `translate(${dx}px, ${dy}px)` }, { transform: "none" }], { duration: 220, easing: "cubic-bezier(0.2, 0.8, 0.2, 1)" });
        }

        function finish(drop) {
            const { tile, from, target, active } = drag;
            clearTimeout(drag.timer);
            drag = null;
            if (!active) return;
            suppressClick = true;
            setTimeout(() => {
                suppressClick = false;
            });
            const to = drop && target >= 0 && target !== from ? target : -1;
            const other = to >= 0 ? slots[to].querySelector(".tile") : null;
            const moving = [tile].concat(other ? [other] : []);
            const before = moving.map((item) => item.getBoundingClientRect());
            if (to >= 0) {
                cells = moveApp(cells, from, to);
                // After a move the change of empty rows animates; on page load it does not.
                list.classList.add("rows-changed");
                render();
                persist();
            }
            if (target >= 0) slots[target].classList.remove("drop-target");
            // Reset the offset while the tile still has the dragging class (no transition), otherwise the CSS
            // transition would start from the original cell and override the animation to the new one.
            tile.style.transform = "";
            tile.getBoundingClientRect();
            moving.forEach((item, index) => animateFrom(item, before[index]));
            tile.classList.remove("dragging");
            list.classList.remove("is-dragging");
        }

        list.addEventListener("pointerdown", (event) => {
            if (drag || !event.isPrimary || event.button !== 0 || narrow.matches || !storage) return;
            const tile = event.target.closest(".tile");
            if (!tile) return;
            drag = {
                tile,
                pointerId: event.pointerId,
                startX: event.clientX,
                startY: event.clientY,
                from: slots.indexOf(tile.parentElement),
                target: -1,
                active: false,
                touch: event.pointerType !== "mouse",
                timer: 0
            };
            // Touch drags start after a long press, so a normal swipe still scrolls the page.
            if (drag.touch) drag.timer = setTimeout(start, LONG_PRESS_MS);
        });

        window.addEventListener("pointermove", (event) => {
            if (!drag || event.pointerId !== drag.pointerId) return;
            const dx = event.clientX - drag.startX;
            const dy = event.clientY - drag.startY;
            if (!drag.active) {
                if (Math.hypot(dx, dy) < DRAG_THRESHOLD) return;
                if (drag.touch) {
                    finish(false);
                    return;
                }
                start();
            }
            drag.tile.style.transform = `translate(${dx}px, ${dy}px)`;
            setTarget(cellAt(event.clientX, event.clientY));
        });

        window.addEventListener("pointerup", (event) => {
            if (drag && event.pointerId === drag.pointerId) finish(true);
        });

        window.addEventListener("pointercancel", (event) => {
            if (drag && event.pointerId === drag.pointerId) finish(false);
        });

        window.addEventListener("keydown", (event) => {
            if (drag && drag.active && event.key === "Escape") finish(false);
        });

        list.addEventListener("touchmove", (event) => {
            if (drag && drag.active) event.preventDefault();
        }, { passive: false });

        list.addEventListener("contextmenu", (event) => {
            if (drag && drag.touch) event.preventDefault();
        });

        list.addEventListener("dragstart", (event) => event.preventDefault());

        // A dropped tile must not open the app.
        list.addEventListener("click", (event) => {
            if (!suppressClick) return;
            event.preventDefault();
            event.stopPropagation();
            suppressClick = false;
        }, true);

        render();
        list.replaceChildren(...slots);
        return { load };
    }

    let controller = null;

    // Loads the layout and enables dragging; a login error (401) is passed to the page.
    function load() {
        return controller ? controller.load() : Promise.resolve();
    }

    window.AppRackLauncher = { LAYOUT_TYPE, resolveLayout, moveApp, emptyTrailingRows, serialize, parse, init, load };

    if (typeof document !== "undefined") {
        const list = document.querySelector(".apps");
        if (list) controller = init(list);
    }
})(window);
