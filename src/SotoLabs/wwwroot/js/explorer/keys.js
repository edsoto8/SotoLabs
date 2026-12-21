// Keyboard and UI plumbing for File Explorer.
//
// .NET owns the command list and the binding table; this module only matches key events against
// that table synchronously (so it can call preventDefault before the browser acts) and then asks
// .NET to run the command. Context comes from the focused region: the closest [data-region]
// ancestor of the event target ("list", "sidebar", "preview", "quicklook", "palette", "dialog").
//
// Rules:
//  * Ordinary typing in inputs is never intercepted: inside a text field only bindings marked
//    allowInInputs fire (Ctrl+K, Ctrl+P, F-keys...).
//  * A binding for the focused region wins over a global binding with the same combo.
//  * In "palette" and "dialog" regions only their own bindings (and allowInInputs globals) apply.
//  * Unmatched printable keys in the file list become type-to-find.
//  * Key repeats are dropped while two commands are still in flight, so holding an arrow key
//    never leaves a backlog after release.
//  * After a command that moves focus into a text field (search, address bar, palette), letters
//    typed before the focus arrives are held and then put into that field, in order, instead of
//    leaking into type-to-find. They are released when focus lands, when the command finishes, or
//    after a second at most.

const state = {
    dotnet: null,
    isMac: false,
    bindings: new Map(),  // combo -> [{ command, context, allowInInputs }]
    prefixes: new Set(),  // first steps of sequences ("g")
    pending: null,        // { combo, timer }
    inflight: 0,
    held: null,           // { chars, timer } while a focus-moving command runs
    root: null,
    savedFocus: null,
    disposers: [],
};

export function init(root, dotnet) {
    dispose();
    state.root = root;
    state.dotnet = dotnet;
    state.isMac = /Mac|iPhone|iPad|iPod/.test(navigator.platform || navigator.userAgent || "");
    listen(window, "keydown", onKeyDown, true);
    listen(document, "focusin", e => {
        if (state.held && isTextInput(e.target)) queueMicrotask(releaseHeld); // after focus() + select()
    }, true);
    const media = window.matchMedia?.("(prefers-color-scheme: dark)");
    if (media) {
        const onTheme = () => dotnet.invokeMethodAsync("OnSystemThemeChanged", media.matches);
        listen(media, "change", onTheme);
    }
    listen(document, "fullscreenchange", () => {
        const on = !!document.fullscreenElement;
        if (!on) navigator.keyboard?.unlock?.();
        dotnet.invokeMethodAsync("OnFullscreenChanged", on);
    });
    listen(window, "pagehide", () => dotnet.invokeMethodAsync("OnPageHide"));
    return { isMac: state.isMac, darkSystem: !!media?.matches };
}

function listen(target, type, handler, capture) {
    target.addEventListener(type, handler, capture);
    state.disposers.push(() => target.removeEventListener(type, handler, capture));
}

export function dispose() {
    state.disposers.splice(0).forEach(d => d());
    clearPending();
    if (state.held) clearTimeout(state.held.timer);
    state.held = null;
    state.dotnet = null;
}

/** bindings: [{ combo, command, context, allowInInputs, focusesInput }] */
export function setBindings(bindings) {
    state.bindings.clear();
    state.prefixes.clear();
    for (const b of bindings) {
        const list = state.bindings.get(b.combo) ?? [];
        list.push(b);
        state.bindings.set(b.combo, list);
        const space = b.combo.indexOf(" ");
        if (space > 0) state.prefixes.add(b.combo.slice(0, space));
    }
}

// ---- combo from event ----------------------------------------------------------------------

const CODE_KEYS = /^(Key[A-Z]|Digit[0-9])$/;

export function comboOf(e) {
    const parts = [];
    const mod = state.isMac ? e.metaKey : e.ctrlKey;
    if (mod) parts.push("mod");
    if (state.isMac && e.ctrlKey) parts.push("ctrl");
    if (e.altKey) parts.push("alt");
    let key = e.key ?? "";
    // Alt/Option and Ctrl combinations can produce other characters (macOS Option+T = "†",
    // AltGr layouts); use the physical key for letters and digits in that case.
    if ((e.altKey || mod) && CODE_KEYS.test(e.code ?? "") && !/^[a-z0-9]$/i.test(key)) {
        key = e.code.startsWith("Key") ? e.code.slice(3) : e.code.slice(5);
    }
    if (key === " ") key = "space";
    else if (key === "Spacebar") key = "space";
    else if (key === "Esc") key = "escape";
    key = key.toLowerCase();
    const symbol = key.length === 1 && !/[a-z0-9]/.test(key);
    if (e.shiftKey && !symbol) parts.push("shift");
    parts.push(key);
    return parts.join("+");
}

function isTextInput(el) {
    if (!el) return false;
    if (el.isContentEditable) return true;
    const tag = el.tagName;
    if (tag === "TEXTAREA" || tag === "SELECT") return true;
    if (tag !== "INPUT") return false;
    const type = (el.type || "text").toLowerCase();
    return !["checkbox", "radio", "button", "submit", "reset", "range", "color", "file"].includes(type);
}

function regionOf(el) {
    const region = el?.closest?.("[data-region]");
    return {
        name: region?.dataset.region ?? "global",
        pane: region?.dataset.pane !== undefined ? Number(region.dataset.pane) : -1,
    };
}

function pick(combo, region, inInput) {
    const list = state.bindings.get(combo);
    if (!list) return null;
    const usable = b => !inInput || b.allowInInputs;
    const own = list.find(b => b.context === region && usable(b));
    if (own) return own;
    // Palette and dialogs handle their own keys.
    if (region === "palette" || region === "dialog") return null;
    // Inside Quick Look only its own bindings and allowInInputs globals (e.g. Ctrl+K) apply.
    if (region === "quicklook") return list.find(b => b.context === "global" && b.allowInInputs) ?? null;
    return list.find(b => b.context === "global" && usable(b)) ?? null;
}

function clearPending() {
    if (state.pending) clearTimeout(state.pending.timer);
    state.pending = null;
}

function onKeyDown(e) {
    if (!state.dotnet || e.isComposing || e.keyCode === 229) return;
    if (e.key === "Shift" || e.key === "Control" || e.key === "Alt" || e.key === "Meta") return;
    const target = e.target;
    if (state.root && !state.root.contains(target) && target !== document.body) return;
    const inInput = isTextInput(target);
    const region = regionOf(target);
    let combo = comboOf(e);

    if (state.held) {
        if (!inInput && e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) {
            e.preventDefault();
            e.stopPropagation();
            state.held.chars += e.key;
            return;
        }
        releaseHeld(); // any other key: deliver what is held first so order is kept
    }

    // Sequences (Vim "g g", "g h"): only outside text fields.
    if (!inInput && state.pending) {
        const sequence = `${state.pending.combo} ${combo}`;
        clearPending();
        const binding = pick(sequence, region.name, false);
        if (binding) {
            run(e, binding, region);
            return;
        }
    }
    if (!inInput && state.prefixes.has(combo) && !pick(combo, region.name, false)) {
        e.preventDefault();
        clearPending();
        state.pending = { combo, timer: setTimeout(clearPending, 900) };
        return;
    }

    const binding = pick(combo, region.name, inInput);
    if (binding) {
        run(e, binding, region);
        return;
    }

    // Type-to-find in the file list and the sidebar.
    if (!inInput && (region.name === "list" || region.name === "sidebar") && !e.ctrlKey && !e.metaKey && !e.altKey
        && e.key.length === 1 && e.key !== " ") {
        e.preventDefault();
        state.dotnet.invokeMethodAsync("OnTypeAhead", e.key, region.name, region.pane);
    }
}

function run(e, binding, region) {
    e.preventDefault();
    e.stopPropagation();
    if (e.repeat && state.inflight > 1) return;
    state.inflight++;
    const hold = binding.focusesInput && !isTextInput(e.target);
    if (hold) {
        if (state.held) releaseHeld();
        state.held = { chars: "", timer: setTimeout(releaseHeld, 1000) };
    }
    state.dotnet.invokeMethodAsync("OnCommand", binding.command, region.name, region.pane)
        .catch(() => { })
        .finally(() => {
            state.inflight--;
            if (hold) setTimeout(releaseHeld, 0);
        });
}

/** Delivers letters held during a focus-moving command to wherever focus is now. */
function releaseHeld() {
    const held = state.held;
    if (!held) return;
    state.held = null;
    clearTimeout(held.timer);
    if (!held.chars) return;
    const el = document.activeElement;
    if (isTextInput(el) && el.tagName !== "SELECT" && !el.isContentEditable) {
        try {
            el.setRangeText(held.chars, el.selectionStart ?? el.value.length, el.selectionEnd ?? el.value.length, "end");
        } catch {
            el.value += held.chars;
        }
        el.dispatchEvent(new Event("input", { bubbles: true }));
        return;
    }
    const region = regionOf(el);
    if (state.dotnet && (region.name === "list" || region.name === "sidebar")) {
        for (const ch of held.chars) state.dotnet.invokeMethodAsync("OnTypeAhead", ch, region.name, region.pane);
    }
}

// ---- focus ---------------------------------------------------------------------------------

/** Focuses a region: its [data-focus-target] child, else the region element itself. */
export function focusRegion(name, pane) {
    const selector = pane >= 0 ? `[data-region="${name}"][data-pane="${pane}"]` : `[data-region="${name}"]`;
    const region = state.root?.querySelector(selector);
    if (!region) return false;
    const target = region.querySelector("[data-focus-target]") ?? region;
    target.focus({ preventScroll: true });
    return document.activeElement === target;
}

/** The region and pane that currently has focus. */
export function activeRegion() {
    const r = regionOf(document.activeElement);
    return { name: r.name, pane: r.pane };
}

/** F6 / Shift+F6: cycles through visible regions in document order. */
export function cycleRegion(direction) {
    const regions = [...(state.root?.querySelectorAll("[data-region][data-cycle]") ?? [])]
        .filter(r => r.offsetParent !== null || r === document.activeElement);
    if (!regions.length) return null;
    const current = regions.findIndex(r => r.contains(document.activeElement));
    const next = regions[(current + direction + regions.length) % regions.length];
    (next.querySelector("[data-focus-target]") ?? next).focus({ preventScroll: true });
    return { name: next.dataset.region, pane: next.dataset.pane !== undefined ? Number(next.dataset.pane) : -1 };
}

export function saveFocus() {
    state.savedFocus = document.activeElement;
}

export function restoreFocus() {
    const el = state.savedFocus;
    state.savedFocus = null;
    if (el && el.isConnected) {
        el.focus({ preventScroll: true });
        return true;
    }
    return false;
}

export function focusElement(el, select) {
    if (!el) return;
    el.focus({ preventScroll: true });
    if (select && typeof el.select === "function") el.select();
}

export function focusSelector(selector) {
    const el = state.root?.querySelector(selector);
    if (el) el.focus({ preventScroll: true });
    return !!el;
}

/**
 * For combobox-style inputs (address bar, palette): stops the browser's default for the keys the
 * component handles itself. Tab is only taken while the suggestion list is open
 * (aria-expanded="true") so it still moves focus otherwise.
 */
export function guardKeys(element) {
    if (!element) return null;
    const onKey = e => {
        if (e.isComposing) return;
        if (e.key === "ArrowUp" || e.key === "ArrowDown" || e.key === "Enter" || e.key === "Escape"
            || e.key === "PageUp" || e.key === "PageDown"
            || (e.key === "Tab" && !e.shiftKey && element.getAttribute("aria-expanded") === "true")
            || ((e.ctrlKey || e.metaKey) && /^[kpl]$/i.test(e.key))) {
            e.preventDefault();
        }
    };
    element.addEventListener("keydown", onKey);
    return { dispose: () => element.removeEventListener("keydown", onKey) };
}

// ---- scrolling for virtualized lists -------------------------------------------------------

/** Scrolls so row `index` (fixed height) is visible below a sticky header. Returns the new scrollTop. */
export function ensureRowVisible(container, index, rowHeight, headerHeight) {
    if (!container || index < 0) return container?.scrollTop ?? 0;
    const top = index * rowHeight;
    const viewport = container.clientHeight - headerHeight;
    if (top < container.scrollTop) container.scrollTop = top;
    else if (top + rowHeight > container.scrollTop + viewport) container.scrollTop = top + rowHeight - viewport;
    return container.scrollTop;
}

export function pageRows(container, rowHeight, headerHeight) {
    if (!container) return 10;
    return Math.max(1, Math.floor((container.clientHeight - headerHeight) / rowHeight) - 1);
}

export function getScrollTop(container) {
    return container?.scrollTop ?? 0;
}

export function setScrollTop(container, value) {
    if (container) container.scrollTop = value;
}

export function scrollIntoView(selector) {
    const el = state.root?.querySelector(selector);
    el?.scrollIntoView({ block: "nearest", inline: "nearest" });
}

export function scrollToEnd(el) {
    if (el) el.scrollLeft = el.scrollWidth;
}

export function elementWidth(el) {
    return el?.clientWidth ?? 0;
}

/** Reports width changes of an element (grid view column count). */
export function observeWidth(el, dotnet, method) {
    if (!el || typeof ResizeObserver === "undefined") return null;
    let last = -1;
    const ro = new ResizeObserver(() => {
        const w = el.clientWidth;
        if (Math.abs(w - last) < 4) return;
        last = w;
        dotnet.invokeMethodAsync(method, w).catch(() => ro.disconnect());
    });
    ro.observe(el);
    return { dispose: () => ro.disconnect() };
}

// ---- resizable splitters and columns -------------------------------------------------------

/**
 * Makes `handle` resize something horizontally. Pointer drag or Left/Right arrows (Shift = 40 px)
 * while the splitter has focus. Reports the final width to .NET via `method(id, width)`.
 */
export function initResizer(handle, dotnet, method, id, getWidth, invert) {
    if (!handle) return null;
    let startX = 0;
    let startWidth = 0;
    let width = 0;
    const apply = w => {
        width = Math.round(w);
        handle.dispatchEvent(new CustomEvent("sx-resize", { detail: width }));
        dotnet.invokeMethodAsync(method, id, width, false);
    };
    const onMove = e => apply(startWidth + (invert ? startX - e.clientX : e.clientX - startX));
    const onUp = () => {
        window.removeEventListener("pointermove", onMove);
        window.removeEventListener("pointerup", onUp);
        document.body.classList.remove("sx-resizing");
        dotnet.invokeMethodAsync(method, id, width, true);
    };
    const onDown = e => {
        if (e.button !== 0) return;
        e.preventDefault();
        startX = e.clientX;
        startWidth = width = Number(handle.dataset.width) || 0;
        document.body.classList.add("sx-resizing");
        window.addEventListener("pointermove", onMove);
        window.addEventListener("pointerup", onUp);
    };
    const onKey = e => {
        if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
        e.preventDefault();
        e.stopPropagation();
        const step = e.shiftKey ? 40 : 10;
        const current = Number(handle.dataset.width) || 0;
        const delta = (e.key === "ArrowRight" ? step : -step) * (invert ? -1 : 1);
        dotnet.invokeMethodAsync(method, id, current + delta, true);
    };
    handle.addEventListener("pointerdown", onDown);
    handle.addEventListener("keydown", onKey);
    return {
        dispose() {
            handle.removeEventListener("pointerdown", onDown);
            handle.removeEventListener("keydown", onKey);
        },
    };
}

/**
 * Column resizing in Details view: delegated on the header so re-rendered cells need no setup.
 * Handles carry data-col (column name) and data-width (current width).
 */
export function initColumnResize(header, dotnet) {
    if (!header) return null;
    const onDown = e => {
        const handle = e.target.closest?.("[data-col]");
        if (!handle || e.button !== 0) return;
        e.preventDefault();
        e.stopPropagation();
        const column = handle.dataset.col;
        const startX = e.clientX;
        const startWidth = Number(handle.dataset.width) || 100;
        let width = startWidth;
        const list = header.closest(".sx-list");
        const onMove = ev => {
            width = Math.max(48, Math.round(startWidth + ev.clientX - startX));
            list?.style.setProperty(`--sx-col-${column}`, `${width}px`);
        };
        const onUp = () => {
            window.removeEventListener("pointermove", onMove);
            window.removeEventListener("pointerup", onUp);
            document.body.classList.remove("sx-resizing");
            dotnet.invokeMethodAsync("OnColumnResized", column, width);
        };
        document.body.classList.add("sx-resizing");
        window.addEventListener("pointermove", onMove);
        window.addEventListener("pointerup", onUp);
    };
    header.addEventListener("pointerdown", onDown);
    return { dispose: () => header.removeEventListener("pointerdown", onDown) };
}

// ---- clipboard -----------------------------------------------------------------------------

export async function copyText(text) {
    try {
        if (navigator.clipboard?.writeText) {
            await navigator.clipboard.writeText(text);
            return true;
        }
    } catch {
        // fall through
    }
    const ta = document.createElement("textarea");
    ta.value = text;
    ta.setAttribute("readonly", "");
    ta.style.position = "fixed";
    ta.style.opacity = "0";
    document.body.appendChild(ta);
    const active = document.activeElement;
    ta.select();
    let ok = false;
    try {
        ok = document.execCommand("copy");
    } catch {
        ok = false;
    }
    ta.remove();
    active?.focus?.({ preventScroll: true });
    return ok;
}

// ---- full screen ---------------------------------------------------------------------------

/**
 * Full-screen workspace. Where the Keyboard Lock API exists (Chromium), browser shortcuts such as
 * Ctrl+T, Ctrl+W and Ctrl+Tab are delivered to the page while in full screen, so the "where
 * supported" tab shortcuts work there.
 */
export async function toggleFullscreen(element) {
    try {
        if (document.fullscreenElement) {
            await document.exitFullscreen();
            return false;
        }
        await (element ?? document.documentElement).requestFullscreen({ navigationUI: "hide" });
        try {
            await navigator.keyboard?.lock?.(["KeyT", "KeyW", "KeyN", "Tab", "PageUp", "PageDown", "Digit1", "Digit2", "Digit3"]);
        } catch {
            // Keyboard Lock unavailable: ordinary full screen.
        }
        return true;
    } catch {
        return !!document.fullscreenElement;
    }
}

// ---- Notepad hand-off ----------------------------------------------------------------------

/**
 * Opens a copy of a file in Notepad (new browser tab). The file is handed over as a File object
 * WITHOUT its handle, so Notepad treats it as an unsaved copy and can never write back to it.
 */
export async function openInNotepad(file) {
    const storage = await import("../notepad/storage.js");
    const key = storage.newWindowKey();
    const ok = await storage.putTransfer(key, [{ handle: null, file }]);
    if (!ok) return false;
    const url = new URL("notepad", document.baseURI);
    url.searchParams.set("window", key);
    url.searchParams.set("transfer", "1");
    // With "noopener" window.open always returns null, so a blocked popup can't be detected here;
    // the browser shows its own blocked-popup indicator in that case.
    window.open(url.href, "_blank", "noopener");
    return true;
}

export function isMac() {
    return state.isMac;
}
