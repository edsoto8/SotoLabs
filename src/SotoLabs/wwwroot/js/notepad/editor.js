// Editing surface for Notepad.
//
// Every open document gets its own <textarea>; only the active one is visible. This keeps IME
// composition, spell checking, selection and scroll position per document for free, and means
// the text never has to be copied through .NET while typing.
//
// Undo/redo is managed here rather than by the browser: Chromium's execCommand("insertText")
// takes seconds to minutes for large multi-line edits (e.g. Replace All in a 1 MB file), and
// programmatic changes made any other way are not undoable natively. Each document keeps its
// own history of edits recorded from "input" events (a cheap localized diff), and every
// programmatic edit is applied with setRangeText and recorded the same way.
//
// .NET is notified with small messages only: caret/selection/length changes (throttled to one
// per animation frame), modified-state transitions, commands from keyboard shortcuts, and
// context-menu requests. Text crosses the boundary only when .NET asks for it (save, search).

import * as storage from "./storage.js";

const LARGE_DOCUMENT = 1_000_000;

const state = {
    host: null,
    dotnet: null,
    docs: new Map(),
    activeId: null,
    session: "main",
    persist: false,
    unloadGuard: false,
    storageFailed: false,
    modal: false,
    isMac: false,
    shortcuts: new Map(),
    options: {},
    lastPointerType: "mouse",
    statusFrame: 0,
    lastStatusKey: "",
    mirror: null,
    highlight: null,
    listeners: [],
    tabDrag: null,
};

// ---- Text transport --------------------------------------------------------------------

// .NET sends text as raw UTF-16 code units, which preserves unpaired surrogates exactly.
function bytesToString(bytes) {
    if (!bytes || bytes.length < 2) return "";
    let units;
    if (bytes.byteOffset % 2 === 0) {
        units = new Uint16Array(bytes.buffer, bytes.byteOffset, bytes.length >> 1);
    } else {
        units = new Uint16Array(bytes.slice(0, bytes.length & ~1).buffer);
    }
    const chunk = 0x4000;
    const parts = [];
    for (let i = 0; i < units.length; i += chunk) {
        parts.push(String.fromCharCode.apply(null, units.subarray(i, i + chunk)));
    }
    return parts.join("");
}

// First 4 bytes: text version (little-endian int32), then UTF-16 code units.
function stringToBytes(text, version) {
    const bytes = new Uint8Array(4 + text.length * 2);
    new DataView(bytes.buffer).setInt32(0, version, true);
    const units = new Uint16Array(bytes.buffer, 4, text.length);
    for (let i = 0; i < text.length; i++) units[i] = text.charCodeAt(i);
    return bytes;
}

// ---- Initialization --------------------------------------------------------------------

function detectMac() {
    const platform = navigator.userAgentData?.platform ?? navigator.platform ?? "";
    return /mac|iphone|ipad|ipod/i.test(platform);
}

function listen(target, type, handler, options) {
    target.addEventListener(type, handler, options);
    state.listeners.push(() => target.removeEventListener(type, handler, options));
}

export async function init(host, dotnet, options, shortcuts, requestedSession) {
    state.host = host;
    state.dotnet = dotnet;
    state.isMac = detectMac();
    state.shortcuts = new Map(shortcuts.map(s => [s.combo, s]));
    state.storageFailed = false;

    storage.setErrorHandler(message => {
        state.storageFailed = true;
        dotnet.invokeMethodAsync("OnStorageError", message);
    });

    state.session = await storage.acquireSession(requestedSession || "main");
    if (state.session !== requestedSession) {
        // Another tab owns the requested session: remember ours in the URL so a refresh restores it.
        const url = new URL(location.href);
        url.searchParams.set("window", state.session);
        url.searchParams.delete("transfer");
        history.replaceState(history.state, "", url.href);
    }

    applyOptions(options);

    listen(window, "keydown", onKeyDown, true);
    listen(document, "selectionchange", scheduleStatus);
    listen(window, "focus", () => dotnet.invokeMethodAsync("OnWindowFocus"));
    listen(window, "beforeunload", onBeforeUnload);
    listen(window, "pagehide", flushAll);
    listen(document, "visibilitychange", () => { if (document.visibilityState === "hidden") flushAll(); });
    listen(window, "pointerdown", e => { state.lastPointerType = e.pointerType || "mouse"; }, true);
    listen(host, "contextmenu", onContextMenu);
    listen(host, "wheel", onWheel, { passive: false });
    listen(window, "resize", () => { if (state.highlight) renderHighlight(); });

    const storageAvailable = await storage.isAvailable();
    if (!storageAvailable) state.storageFailed = true;

    return {
        isMac: state.isMac,
        session: state.session,
        isSecondary: state.session !== "main",
        storageAvailable,
    };
}

export function dispose() {
    flushAll();
    for (const remove of state.listeners) remove();
    state.listeners = [];
    state.tabDrag?.();
    for (const doc of state.docs.values()) doc.ta.remove();
    state.docs.clear();
    state.mirror?.remove();
    state.mirror = null;
    state.dotnet = null;
    closedCache.clear();
    typeAhead = null;
    storage.setErrorHandler(null);
    storage.releaseSessions();
}

// ---- Options ---------------------------------------------------------------------------

export function applyOptions(options) {
    state.options = { ...state.options, ...options };
    const o = state.options;
    const wasPersisting = state.persist;
    state.persist = !!o.persist;
    state.unloadGuard = !!o.unloadGuard;

    const host = state.host;
    if (host) {
        host.style.setProperty("--np-editor-font", o.fontCss ?? "Consolas, monospace");
        host.style.setProperty("--np-editor-size", `${o.fontSizePt ?? 11}pt`);
        host.style.setProperty("--np-editor-weight", o.fontWeight ?? "400");
        host.style.setProperty("--np-editor-style", o.fontStyle ?? "normal");
        host.style.setProperty("--np-tab-size", String(o.tabWidth ?? 8));
        host.classList.toggle("np-nowrap", !o.wordWrap);
    }
    for (const doc of state.docs.values()) applyTextareaOptions(doc.ta);
    if (state.highlight) renderHighlight();

    if (state.persist && !wasPersisting) {
        for (const doc of state.docs.values()) {
            persistText(doc);
            persistView(doc);
        }
    }
}

function applyTextareaOptions(ta) {
    const o = state.options;
    ta.wrap = o.wordWrap ? "soft" : "off";
    ta.spellcheck = !!o.spellCheck;
    // autocorrect/autocapitalize are honored by Safari and mobile keyboards.
    ta.setAttribute("autocorrect", o.autoCorrect ? "on" : "off");
    ta.setAttribute("autocapitalize", o.autoCorrect ? "sentences" : "off");
    ta.setAttribute("autocomplete", "off");
}

export function setModal(open) {
    state.modal = !!open;
}

// ---- Documents -------------------------------------------------------------------------

function createTextarea(id, name) {
    const ta = document.createElement("textarea");
    ta.className = "np-textarea";
    ta.id = `np-doc-${id}`;
    ta.hidden = true;
    ta.setAttribute("aria-label", `Text editor: ${name}`);
    ta.setAttribute("aria-multiline", "true");
    ta.setAttribute("data-gramm", "false");
    applyTextareaOptions(ta);
    return ta;
}

function addDocument(id, name, text, modified, view) {
    const ta = createTextarea(id, name);
    ta.value = text;
    const doc = {
        id,
        ta,
        version: 0,
        savedText: modified ? null : text,
        modified: !!modified,
        lastExtract: null,
        pendingView: view ?? null,
        textTimer: 0,
        viewTimer: 0,
        modifiedFrame: 0,
        lineCache: null,
        firstLine: firstLineOf(text),
        firstLineTimer: 0,
        lastValue: text,
        beforeSel: null,
        composition: null,
        history: newHistory(),
    };
    ta.addEventListener("beforeinput", e => onBeforeInput(doc, e));
    ta.addEventListener("input", e => onInput(doc, e));
    ta.addEventListener("compositionstart", () => {
        doc.composition = { value: doc.lastValue, sel: [ta.selectionStart, ta.selectionEnd] };
    });
    ta.addEventListener("compositionend", () => {
        const base = doc.composition;
        doc.composition = null;
        if (base) recordChange(doc, base.value, base.sel, "insertCompositionText");
    });
    ta.addEventListener("scroll", () => onScroll(doc), { passive: true });
    ta.addEventListener("keydown", e => onEditorKeyDown(doc, e));
    ta.addEventListener("focus", () => clearHighlight());
    for (const type of ["select", "keyup", "mouseup", "click"]) ta.addEventListener(type, scheduleStatus);
    state.host.appendChild(ta);
    state.docs.set(id, doc);
    return doc;
}

export function createDocument(id, name, bytes, modified) {
    const doc = addDocument(id, name, bytesToString(bytes), modified, null);
    persistText(doc);
    return true;
}

// Restores a document from session storage. Returns null when its text was not stored,
// otherwise whether it has unsaved changes.
export async function restoreDocument(id, name, modified) {
    const existing = state.docs.get(id);
    if (existing) return existing.modified;
    const cached = closedCache.get(id);
    if (cached) {
        closedCache.delete(id);
        const doc = addDocument(id, name, cached.text, modified || cached.modified, cached.view);
        persistText(doc);
        return doc.modified;
    }
    const last = storage.takeLastText(state.session, id);
    const record = last ?? await storage.getTextRecord(state.session, id);
    if (record === null) return null;
    const view = await storage.getView(state.session, id);
    // The text record is written with the text itself, so its flag wins over older metadata.
    const doc = addDocument(id, name, record.text, modified || record.modified === true, view);
    if (last) persistText(doc);
    return doc.modified;
}

export function renameDocument(id, name) {
    state.docs.get(id)?.ta.setAttribute("aria-label", `Text editor: ${name}`);
}

export function activate(id, focus) {
    const doc = state.docs.get(id);
    if (!doc) return false;
    clearHighlight();
    for (const other of state.docs.values()) {
        if (other !== doc && !other.ta.hidden) {
            other.ta.hidden = true;
        }
    }
    doc.ta.hidden = false;
    state.activeId = id;

    if (doc.pendingView) {
        // Scroll offsets can only be applied once the textarea has layout.
        const v = doc.pendingView;
        doc.pendingView = null;
        const len = doc.ta.value.length;
        try {
            doc.ta.setSelectionRange(Math.min(v.selStart ?? 0, len), Math.min(v.selEnd ?? 0, len), v.direction ?? "none");
        } catch { /* ignore */ }
        doc.ta.scrollTop = v.scrollTop ?? 0;
        doc.ta.scrollLeft = v.scrollLeft ?? 0;
    }

    if (focus) doc.ta.focus({ preventScroll: true });
    state.lastStatusKey = "";
    scheduleStatus();
    return true;
}

// Recently closed tabs are kept in memory (small documents) and, with session recovery on, in
// IndexedDB, so "Reopen closed tab" works with or without recovery.
const closedCache = new Map();
const CLOSED_CACHE_LIMIT = 10;
const CLOSED_CACHE_MAX_CHARS = 5_000_000;

// Removes a document. When keep is true its text is retained for "Reopen closed tab".
export async function closeDocument(id, keep) {
    const doc = state.docs.get(id);
    if (!doc) return;
    clearTimeout(doc.textTimer);
    clearTimeout(doc.viewTimer);
    clearTimeout(doc.firstLineTimer);
    settleModified(doc);
    if (state.highlight?.id === id) clearHighlight();
    const text = doc.ta.value;
    const modified = doc.modified;
    const view = viewOf(doc);
    doc.ta.remove();
    state.docs.delete(id);
    if (state.activeId === id) state.activeId = null;

    if (keep) {
        if (text.length <= CLOSED_CACHE_MAX_CHARS) {
            closedCache.delete(id);
            closedCache.set(id, { text, view, modified });
            while (closedCache.size > CLOSED_CACHE_LIMIT) closedCache.delete(closedCache.keys().next().value);
        }
        if (state.persist) {
            await storage.putText(state.session, id, text, modified);
            await storage.putView(state.session, id, view);
        }
    } else {
        await storage.deleteDocument(state.session, id);
    }
}

export function forgetClosed(id) {
    closedCache.delete(id);
    return storage.deleteDocument(state.session, id);
}

export function forgetAllClosed() {
    closedCache.clear();
}

// Text for saving and searching, prefixed with its version (see stringToBytes).
// keep: remember the extracted text so markSaved can record exactly what was written.
export function getText(id, keep) {
    const doc = state.docs.get(id);
    if (!doc) return stringToBytes("", -1);
    const text = doc.ta.value;
    // Only a save keeps the extract; other reads (search) must not discard one a save is using.
    if (keep) doc.lastExtract = { version: doc.version, text };
    return stringToBytes(text, doc.version);
}

export function getVersion(id) {
    return state.docs.get(id)?.version ?? -1;
}

// Replaces the whole text (reload from disk, reopen with another encoding). Not undoable.
export function setText(id, bytes, saved) {
    const doc = state.docs.get(id);
    if (!doc) return;
    const text = bytesToString(bytes);
    doc.ta.value = text;
    doc.lastValue = text;
    doc.history = newHistory();
    doc.version++;
    doc.lineCache = null;
    if (saved) doc.savedText = text;
    updateModified(doc, true);
    persistText(doc);
    if (doc.id === state.activeId) scheduleStatus();
}

// Called after a successful save of the text extracted at `version`.
export function markSaved(id, version) {
    const doc = state.docs.get(id);
    if (!doc) return;
    if (doc.lastExtract && doc.lastExtract.version === version) {
        doc.savedText = doc.lastExtract.text;
    } else if (doc.version === version) {
        doc.savedText = doc.ta.value;
    }
    doc.lastExtract = null;
    updateModified(doc, true);
    // Re-store the text so its saved/unsaved flag matches.
    persistText(doc);
}

export function releaseExtract(id) {
    const doc = state.docs.get(id);
    if (doc) doc.lastExtract = null;
}

function onBeforeInput(doc, e) {
    if (e.inputType === "historyUndo" || e.inputType === "historyRedo") {
        // Native undo (e.g. a browser menu) is replaced by this document's own history.
        e.preventDefault();
        if (e.inputType === "historyUndo") undo(doc);
        else redo(doc);
        return;
    }
    doc.beforeSel = [doc.ta.selectionStart, doc.ta.selectionEnd];
}

function onInput(doc, e) {
    if (!doc.composition) {
        recordChange(doc, doc.lastValue, doc.beforeSel, e?.inputType ?? "");
    }
    doc.beforeSel = null;
    afterChange(doc);
}

// Bookkeeping after any change to the text (typed, undone or programmatic).
function afterChange(doc) {
    doc.version++;
    doc.lineCache = null;
    if (state.highlight?.id === doc.id) clearHighlight();
    scheduleModifiedCheck(doc);
    schedulePersistText(doc);
    scheduleFirstLine(doc);
    if (doc.id === state.activeId) scheduleStatus();
}

// ---- First line (temporary names for untitled tabs) ------------------------------------
// .NET turns the first non-blank line into a tab name (DocumentTitle). Only the start of the
// text is read, and changes are batched, so this costs nothing noticeable in large documents.

const FIRST_LINE_SCAN = 4000;
const FIRST_LINE_MAX = 200;

function firstLineOf(text) {
    const head = text.length > FIRST_LINE_SCAN ? text.slice(0, FIRST_LINE_SCAN) : text;
    const match = /^[^\S\n]*\S[^\n]*/m.exec(head);
    return match ? match[0].trim().slice(0, FIRST_LINE_MAX) : "";
}

function scheduleFirstLine(doc) {
    if (doc.firstLineTimer) return;
    doc.firstLineTimer = setTimeout(() => {
        doc.firstLineTimer = 0;
        reportFirstLine(doc, false);
    }, 150);
}

function reportFirstLine(doc, force) {
    if (!state.docs.has(doc.id)) return;
    const line = firstLineOf(doc.ta.value);
    if (!force && line === doc.firstLine) return;
    doc.firstLine = line;
    state.dotnet?.invokeMethodAsync("OnFirstLineChanged", doc.id, line);
}

// Sends every document's first line (after restoring a session or reopening a tab).
export function reportFirstLines() {
    for (const doc of state.docs.values()) reportFirstLine(doc, true);
}

// ---- Undo history -----------------------------------------------------------------------

const HISTORY_MAX_ENTRIES = 2000;
const HISTORY_MAX_CHARS = 40_000_000;
const COALESCE_MS = 1500;

function newHistory() {
    return { undo: [], redo: [], chars: 0 };
}

const entrySize = entry => entry.removed.length + entry.inserted.length;

// Finds the single contiguous change between two strings. `hint` is the selection before the
// edit; together with the caret after it this usually locates the change without scanning.
function diff(before, after, hint, caretAfter) {
    const delta = after.length - before.length;
    if (hint) {
        const start = Math.min(hint[0], caretAfter, before.length, after.length);
        const inserted = Math.max(0, caretAfter - start);
        const removed = inserted - delta;
        if (removed >= 0 && start + removed <= before.length && start + inserted <= after.length) {
            // Verify the guess over the whole text. Native string comparison is fast even for
            // large documents, unlike the character loop below; a wrong guess (an edit away from
            // the caret, e.g. a spelling correction) falls through to the exact scan.
            const samePrefix = before.slice(0, start) === after.slice(0, start);
            const sameSuffix = samePrefix && before.slice(start + removed) === after.slice(start + inserted);
            if (sameSuffix) return { start, removed, inserted };
        }
    }
    // Fallback: full prefix/suffix scan.
    let start = 0;
    const max = Math.min(before.length, after.length);
    while (start < max && before.charCodeAt(start) === after.charCodeAt(start)) start++;
    let endBefore = before.length;
    let endAfter = after.length;
    while (endBefore > start && endAfter > start && before.charCodeAt(endBefore - 1) === after.charCodeAt(endAfter - 1)) {
        endBefore--;
        endAfter--;
    }
    return { start, removed: endBefore - start, inserted: endAfter - start };
}

function recordChange(doc, before, selBefore, inputType) {
    const ta = doc.ta;
    const after = ta.value;
    doc.lastValue = after;
    if (before === after) return;
    const caretAfter = ta.selectionEnd;
    const d = diff(before, after, selBefore, caretAfter);
    if (d.removed === 0 && d.inserted === 0) return;
    pushEntry(doc, {
        start: d.start,
        removed: before.slice(d.start, d.start + d.removed),
        inserted: after.slice(d.start, d.start + d.inserted),
        selBefore: selBefore ?? [d.start + d.removed, d.start + d.removed],
        selAfter: [ta.selectionStart, ta.selectionEnd],
        kind: kindOf(inputType),
        time: Date.now(),
    });
}

function kindOf(inputType) {
    if (inputType === "insertText" || inputType === "insertCompositionText" || inputType === "typing") return "type";
    if (inputType === "deleteContentBackward") return "back";
    if (inputType === "deleteContentForward") return "fwd";
    return "other";
}

// Merges consecutive typing/deleting into one undo step, like native text fields.
function tryCoalesce(last, entry) {
    if (!last || last.kind !== entry.kind || entry.time - last.time > COALESCE_MS) return false;
    if (entry.kind === "type") {
        if (entry.removed || entry.inserted.includes("\n") || last.start + last.inserted.length !== entry.start) return false;
        if (/\s$/.test(last.inserted) && !/^\s/.test(entry.inserted)) return false; // word boundary
        last.inserted += entry.inserted;
    } else if (entry.kind === "back") {
        if (entry.inserted || last.inserted || entry.start + entry.removed.length !== last.start) return false;
        last.start = entry.start;
        last.removed = entry.removed + last.removed;
    } else if (entry.kind === "fwd") {
        if (entry.inserted || last.inserted || entry.start !== last.start) return false;
        last.removed += entry.removed;
    } else {
        return false;
    }
    last.selAfter = entry.selAfter;
    last.time = entry.time;
    return true;
}

function pushEntry(doc, entry) {
    const h = doc.history;
    for (const r of h.redo) h.chars -= entrySize(r);
    h.redo = [];
    const last = h.undo[h.undo.length - 1];
    const before = last ? entrySize(last) : 0;
    if (tryCoalesce(last, entry)) {
        h.chars += entrySize(last) - before;
    } else {
        h.undo.push(entry);
        h.chars += entrySize(entry);
    }
    while (h.undo.length > HISTORY_MAX_ENTRIES || (h.chars > HISTORY_MAX_CHARS && h.undo.length > 1)) {
        h.chars -= entrySize(h.undo.shift());
    }
}

function applyRange(doc, text, start, end, selection) {
    const ta = doc.ta;
    ta.setRangeText(text, start, end, "end");
    doc.lastValue = ta.value;
    if (document.activeElement !== ta) ta.focus({ preventScroll: true });
    // Setting the selection on a focused textarea also scrolls it into view.
    ta.setSelectionRange(selection[0], selection[1]);
}

function undo(doc) {
    const entry = doc.history.undo.pop();
    if (!entry) return false;
    entry.time = 0; // never coalesce into an undone step
    applyRange(doc, entry.removed, entry.start, entry.start + entry.inserted.length, entry.selBefore);
    doc.history.redo.push(entry);
    afterChange(doc);
    return true;
}

function redo(doc) {
    const entry = doc.history.redo.pop();
    if (!entry) return false;
    applyRange(doc, entry.inserted, entry.start, entry.start + entry.removed.length, entry.selAfter);
    doc.history.undo.push(entry);
    afterChange(doc);
    return true;
}

// Applies a programmatic edit as one undoable step.
function applyEdit(doc, start, end, text, selectInserted, kind) {
    const ta = doc.ta;
    if (doc.composition) return;
    text = text.replace(/\r\n?/g, "\n");
    const selBefore = [ta.selectionStart, ta.selectionEnd];
    const removed = doc.lastValue.slice(start, end);
    const selAfter = selectInserted ? [start, start + text.length] : [start + text.length, start + text.length];
    applyRange(doc, text, start, end, selAfter);
    pushEntry(doc, { start, removed, inserted: text, selBefore, selAfter, kind: kind ?? "other", time: Date.now() });
    afterChange(doc);
}

function scheduleModifiedCheck(doc) {
    if (doc.modifiedFrame) return;
    const run = () => {
        doc.modifiedFrame = 0;
        updateModified(doc, false);
    };
    // Comparing large documents is cheap but not free: batch it.
    doc.modifiedFrame = doc.ta.value.length > LARGE_DOCUMENT ? setTimeout(run, 150) : requestAnimationFrame(run);
}

function updateModified(doc, force) {
    const value = doc.ta.value;
    const modified = doc.savedText === null || value.length !== doc.savedText.length || value !== doc.savedText;
    if (modified !== doc.modified || force) {
        const changed = modified !== doc.modified;
        doc.modified = modified;
        if (changed || force) state.dotnet?.invokeMethodAsync("OnModifiedChanged", doc.id, modified);
    }
}

// Runs a pending (batched) modified check now, so callers never see a stale state.
function settleModified(doc) {
    if (!doc.modifiedFrame) return;
    if (doc.ta.value.length > LARGE_DOCUMENT) clearTimeout(doc.modifiedFrame);
    else cancelAnimationFrame(doc.modifiedFrame);
    doc.modifiedFrame = 0;
    updateModified(doc, false);
}

export function anyModified() {
    let any = false;
    for (const doc of state.docs.values()) {
        settleModified(doc);
        any ||= doc.modified;
    }
    return any;
}

// Ids of documents whose text differs from what was last saved, checked synchronously.
export function modifiedDocuments() {
    const ids = [];
    for (const doc of state.docs.values()) {
        settleModified(doc);
        if (doc.modified) ids.push(doc.id);
    }
    return ids;
}

// ---- Persistence (session recovery) -----------------------------------------------------

function viewOf(doc) {
    return {
        selStart: doc.ta.selectionStart,
        selEnd: doc.ta.selectionEnd,
        direction: doc.ta.selectionDirection,
        scrollTop: doc.ta.hidden && doc.pendingView ? doc.pendingView.scrollTop : doc.ta.scrollTop,
        scrollLeft: doc.ta.hidden && doc.pendingView ? doc.pendingView.scrollLeft : doc.ta.scrollLeft,
    };
}

function schedulePersistText(doc) {
    if (!state.persist) return;
    clearTimeout(doc.textTimer);
    const delay = doc.ta.value.length > LARGE_DOCUMENT ? 3000 : 800;
    doc.textTimer = setTimeout(() => persistText(doc), delay);
}

function persistText(doc) {
    clearTimeout(doc.textTimer);
    doc.textTimer = 0;
    if (!state.persist || !state.docs.has(doc.id)) return;
    settleModified(doc);
    // The modified flag travels with the text: the session metadata may be older than the text.
    const session = state.session;
    storage.putText(session, doc.id, doc.ta.value, doc.modified).then(ok => {
        if (ok && doc.lastSaved) {
            doc.lastSaved = false;
            storage.dropLastText(session, doc.id);
        }
    });
}

function schedulePersistView(doc) {
    if (!state.persist) return;
    clearTimeout(doc.viewTimer);
    doc.viewTimer = setTimeout(() => persistView(doc), 800);
}

function persistView(doc) {
    clearTimeout(doc.viewTimer);
    doc.viewTimer = 0;
    if (!state.persist || !state.docs.has(doc.id)) return;
    storage.putView(state.session, doc.id, viewOf(doc));
}

function flushAll() {
    for (const doc of state.docs.values()) {
        if (doc.textTimer && state.persist) {
            // The page may be closing: keep a synchronous copy in case the IndexedDB write is cut off.
            settleModified(doc);
            doc.lastSaved = storage.putLastText(state.session, doc.id, doc.ta.value, doc.modified);
        }
        if (doc.textTimer) persistText(doc);
        if (doc.viewTimer) persistView(doc);
    }
}

export function flush() {
    flushAll();
}

export async function persistAll() {
    if (!state.persist) return;
    for (const doc of state.docs.values()) {
        settleModified(doc);
        await storage.putText(state.session, doc.id, doc.ta.value, doc.modified);
        await storage.putView(state.session, doc.id, viewOf(doc));
    }
}

function onBeforeUnload(e) {
    const unprotected = state.unloadGuard || !state.persist || state.storageFailed;
    if (unprotected && anyModified()) {
        e.preventDefault();
        e.returnValue = "";
        return "";
    }
    flushAll();
    return undefined;
}

function onScroll(doc) {
    if (state.highlight?.id === doc.id) syncHighlightScroll();
    schedulePersistView(doc);
}

// ---- Status (caret position, counts) ----------------------------------------------------

function caretOf(ta) {
    return ta.selectionDirection === "backward" ? ta.selectionStart : ta.selectionEnd;
}

function countNewlines(text, from, to) {
    let count = 0;
    let i = text.indexOf("\n", from);
    while (i !== -1 && i < to) {
        count++;
        i = text.indexOf("\n", i + 1);
    }
    return count;
}

function lineOf(doc, text, pos) {
    const cache = doc.lineCache;
    let line;
    if (cache && cache.version === doc.version) {
        line = pos >= cache.pos
            ? cache.line + countNewlines(text, cache.pos, pos)
            : cache.line - countNewlines(text, pos, cache.pos);
    } else {
        line = 1 + countNewlines(text, 0, pos);
    }
    doc.lineCache = { version: doc.version, pos, line };
    return line;
}

function scheduleStatus() {
    if (state.statusFrame) return;
    state.statusFrame = requestAnimationFrame(() => {
        state.statusFrame = 0;
        reportStatus();
    });
}

function reportStatus() {
    const doc = state.docs.get(state.activeId);
    if (!doc || !state.dotnet) return;
    const ta = doc.ta;
    const text = ta.value;
    const caret = caretOf(ta);
    const line = lineOf(doc, text, caret);
    const column = caret - lineStartOf(text, caret) + 1;
    const status = {
        documentId: doc.id,
        selectionStart: ta.selectionStart,
        selectionEnd: ta.selectionEnd,
        line,
        column,
        length: text.length,
        version: doc.version,
        canUndo: doc.history.undo.length > 0,
        canRedo: doc.history.redo.length > 0,
    };
    const key = `${status.documentId}|${status.selectionStart}|${status.selectionEnd}|${status.length}|${status.version}|${status.canUndo}|${status.canRedo}`;
    if (key === state.lastStatusKey) return;
    state.lastStatusKey = key;
    schedulePersistView(doc);
    state.dotnet.invokeMethodAsync("OnEditorState", status);
}

export function getState(id) {
    const doc = state.docs.get(id ?? state.activeId);
    if (!doc) return null;
    const text = doc.ta.value;
    const caret = caretOf(doc.ta);
    return {
        documentId: doc.id,
        selectionStart: doc.ta.selectionStart,
        selectionEnd: doc.ta.selectionEnd,
        line: lineOf(doc, text, caret),
        column: caret - lineStartOf(text, caret) + 1,
        length: text.length,
        version: doc.version,
    };
}

// ---- Editing commands ------------------------------------------------------------------

function active() {
    return state.docs.get(state.activeId) ?? null;
}

function insertText(doc, text, kind) {
    const ta = doc.ta;
    applyEdit(doc, ta.selectionStart, ta.selectionEnd, text, false, kind);
}

export function insert(id, text) {
    const doc = state.docs.get(id);
    if (!doc) return;
    insertText(doc, text);
}

// Replaces [start, end) as one undoable edit and selects the replacement (or places the caret after it).
export function replaceRange(id, start, end, bytes, selectReplacement) {
    const doc = state.docs.get(id);
    if (!doc) return;
    const len = doc.ta.value.length;
    start = Math.max(0, Math.min(start, len));
    end = Math.max(start, Math.min(end, len));
    applyEdit(doc, start, end, bytesToString(bytes), !!selectReplacement);
    scheduleStatus();
}

export async function command(name) {
    const doc = active();
    if (!doc) return { ok: false };
    const ta = doc.ta;
    ta.focus({ preventScroll: true });
    const selStart = ta.selectionStart;
    const selEnd = ta.selectionEnd;
    switch (name) {
        case "undo":
            return { ok: undo(doc) };
        case "redo":
            return { ok: redo(doc) };
        case "selectAll":
            ta.select();
            scheduleStatus();
            return { ok: true };
        case "delete": {
            if (selStart !== selEnd) {
                applyEdit(doc, selStart, selEnd, "", false, "other");
                return { ok: true };
            }
            if (selEnd >= ta.value.length) return { ok: true };
            // Delete one character; keep surrogate pairs (emoji) together.
            const code = ta.value.charCodeAt(selEnd);
            const width = code >= 0xd800 && code <= 0xdbff && selEnd + 1 < ta.value.length ? 2 : 1;
            applyEdit(doc, selEnd, selEnd + width, "", false, "fwd");
            return { ok: true };
        }
        case "copy":
        case "cut": {
            const selected = ta.value.slice(selStart, selEnd);
            if (!selected) return { ok: true };
            let ok = false;
            try {
                ok = document.execCommand("copy");
            } catch {
                ok = false;
            }
            if (!ok && navigator.clipboard?.writeText) {
                try {
                    await navigator.clipboard.writeText(selected);
                    ok = true;
                } catch {
                    ok = false;
                }
            }
            if (ok && name === "cut") applyEdit(doc, selStart, selEnd, "", false, "other");
            return { ok, message: ok ? null : "Your browser blocked clipboard access. Use the keyboard shortcut instead." };
        }
        case "paste": {
            if (!navigator.clipboard?.readText) {
                return { ok: false, message: "Your browser doesn't allow pasting from a menu. Press Ctrl+V (⌘V on Mac) instead." };
            }
            try {
                const text = await navigator.clipboard.readText();
                // Clipboard text is always inserted as plain text.
                if (text) applyEdit(doc, ta.selectionStart, ta.selectionEnd, text, false, "other");
                return { ok: true };
            } catch {
                return { ok: false, message: "Clipboard access was denied. Press Ctrl+V (⌘V on Mac) to paste." };
            }
        }
        default:
            return { ok: false };
    }
}

export function focus() {
    const doc = active();
    doc?.ta.focus({ preventScroll: true });
}

function onEditorKeyDown(doc, e) {
    if (e.isComposing) return;
    // Notepad inserts a tab character. Shift+Tab still moves focus, so keyboard users can leave the editor.
    if (e.key === "Tab" && !e.shiftKey && !e.ctrlKey && !e.metaKey && !e.altKey) {
        e.preventDefault();
        insertText(doc, "\t", "type");
    }
}

// Start of the line containing `position`. (lastIndexOf clamps a -1 start to 0, which would
// find a newline at index 0 when the caret is before it.)
function lineStartOf(text, position) {
    return position <= 0 ? 0 : text.lastIndexOf("\n", position - 1) + 1;
}

// ---- Keyboard shortcuts ----------------------------------------------------------------

function comboOf(e) {
    const parts = [];
    const mod = state.isMac ? e.metaKey : e.ctrlKey;
    if (mod) parts.push("mod");
    if (state.isMac && e.ctrlKey) parts.push("ctrl");
    if (e.altKey) parts.push("alt");
    if (e.shiftKey) parts.push("shift");

    let key = e.key ?? "";
    if (e.code === "NumpadAdd") key = "+";
    else if (e.code === "NumpadSubtract") key = "-";
    else if (e.code === "Numpad0" || (e.code === "Digit0" && mod)) key = "0";
    else if (key.length === 1 && !/^[a-z0-9]$/i.test(key) && /^Key[A-Z]$/.test(e.code ?? "") && (e.altKey || mod)) {
        // Option/Alt combinations produce symbols on macOS; fall back to the physical key.
        key = e.code.slice(3);
    }
    parts.push(key.toLowerCase());
    return parts.join("+");
}

// Commands that move focus to a find box or dialog. Opening them takes a round trip through
// .NET, so characters typed in the meantime are held back and delivered to the new field
// instead of landing in the document.
const FOCUS_MOVING_COMMANDS = new Set(["find", "replace", "goToLine"]);
let typeAhead = null;

function startTypeAhead() {
    clearTimeout(typeAhead?.timer);
    typeAhead = { text: "", timer: setTimeout(() => { typeAhead = null; }, 2000) };
}

function bufferTypeAhead(e) {
    if (!typeAhead || e.ctrlKey || e.metaKey || e.altKey) return false;
    const target = e.target;
    if (target?.tagName === "INPUT" || (target?.tagName === "TEXTAREA" && !target.classList.contains("np-textarea"))) return false;
    if (e.key === "Backspace") typeAhead.text = typeAhead.text.slice(0, -1);
    else if (e.key?.length === 1 || (e.key?.length === 2 && /[\uD800-\uDBFF]/.test(e.key[0]))) typeAhead.text += e.key;
    else return false;
    e.preventDefault();
    e.stopPropagation();
    return true;
}

function flushTypeAhead(element) {
    const pending = typeAhead;
    typeAhead = null;
    if (!pending) return;
    clearTimeout(pending.timer);
    if (!pending.text || element?.tagName !== "INPUT" || document.activeElement !== element) return;
    element.setRangeText(pending.text, element.selectionStart ?? 0, element.selectionEnd ?? 0, "end");
    element.dispatchEvent(new Event("input", { bubbles: true }));
}

function onKeyDown(e) {
    if (e.isComposing || e.keyCode === 229) return;
    if (bufferTypeAhead(e)) return;
    const combo = comboOf(e);
    const shortcut = state.shortcuts.get(combo);
    if (!shortcut) return;
    // On macOS Option+key types characters, so Alt-only shortcuts are not intercepted there.
    if (state.isMac && combo.startsWith("alt+")) return;
    if (shortcut.editorOnly && !e.target?.classList?.contains("np-textarea")) return;

    e.preventDefault();
    if (state.modal) return;
    e.stopPropagation();

    if (shortcut.command === "undo" || shortcut.command === "redo") {
        const doc = state.docs.get(e.target.id?.slice("np-doc-".length)) ?? active();
        if (doc) shortcut.command === "undo" ? undo(doc) : redo(doc);
        return;
    }
    if (FOCUS_MOVING_COMMANDS.has(shortcut.command)) startTypeAhead();
    state.dotnet?.invokeMethodAsync("OnCommand", shortcut.command);
}

// ---- Ctrl+wheel zoom -------------------------------------------------------------------

let wheelDelta = 0;

function onWheel(e) {
    if (!(e.ctrlKey || e.metaKey) || state.modal) return;
    // Zoom the text, not the page (trackpad pinch also arrives as Ctrl+wheel).
    e.preventDefault();
    wheelDelta += e.deltaMode === 0 ? e.deltaY : e.deltaY * 40;
    if (Math.abs(wheelDelta) < 40) return;
    const command = wheelDelta < 0 ? "zoomIn" : "zoomOut";
    wheelDelta = 0;
    state.dotnet?.invokeMethodAsync("OnCommand", command);
}

// ---- Context menu ----------------------------------------------------------------------

function onContextMenu(e) {
    if (!e.target?.classList?.contains("np-textarea")) return;
    // Touch devices keep the native menu and selection handles.
    if (state.lastPointerType === "touch") return;
    e.preventDefault();
    let x = e.clientX;
    let y = e.clientY;
    if (!x && !y) {
        const rect = e.target.getBoundingClientRect();
        x = rect.left + 40;
        y = rect.top + 40;
    }
    state.dotnet?.invokeMethodAsync("OnEditorContextMenu", Math.round(x), Math.round(y));
}

// ---- Find: selection, scrolling and highlight -------------------------------------------

// The browser hides a textarea's selection while focus is elsewhere (e.g. in the Find box),
// so the active match is drawn by a transparent mirror element laid over the textarea.

function ensureMirror() {
    if (state.mirror) return state.mirror;
    const mirror = document.createElement("div");
    mirror.className = "np-mirror";
    mirror.setAttribute("aria-hidden", "true");
    state.host.appendChild(mirror);
    state.mirror = mirror;
    return mirror;
}

function layoutMirror(doc, start, end) {
    const ta = doc.ta;
    const mirror = ensureMirror();
    const text = ta.value;
    const wrap = !!state.options.wordWrap;

    mirror.style.top = `${ta.offsetTop}px`;
    mirror.style.left = `${ta.offsetLeft}px`;
    mirror.style.width = `${ta.clientWidth}px`;
    mirror.style.height = `${ta.clientHeight}px`;
    mirror.classList.toggle("np-nowrap", !wrap);

    let before;
    if (wrap) {
        before = text.slice(0, start);
    } else {
        // Without wrapping, earlier lines only contribute their count, not their content.
        const lineStart = lineStartOf(text, start);
        const lines = countNewlines(text, 0, lineStart);
        before = "\n".repeat(lines) + text.slice(lineStart, start);
    }
    const lineEnd = text.indexOf("\n", end);
    const after = text.slice(end, lineEnd === -1 ? Math.min(text.length, end + 2000) : Math.min(lineEnd, end + 2000));

    const mark = document.createElement("mark");
    mark.textContent = text.slice(start, end) || "\u200b";
    mirror.replaceChildren(document.createTextNode(before), mark, document.createTextNode(after));
    return mark;
}

function scrollToRange(doc, start, end, keepHighlight) {
    const ta = doc.ta;
    const mark = layoutMirror(doc, start, end);
    const top = mark.offsetTop;
    const left = mark.offsetLeft;
    const lineHeight = mark.offsetHeight || 16;
    if (top < ta.scrollTop || top + lineHeight > ta.scrollTop + ta.clientHeight) {
        ta.scrollTop = Math.max(0, top - ta.clientHeight / 3);
    }
    if (!state.options.wordWrap) {
        if (left < ta.scrollLeft || left + mark.offsetWidth > ta.scrollLeft + ta.clientWidth) {
            ta.scrollLeft = Math.max(0, left - ta.clientWidth / 3);
        }
    }
    if (keepHighlight) {
        state.highlight = { id: doc.id, start, end };
        state.mirror.classList.add("np-visible");
        syncHighlightScroll();
    } else {
        clearHighlight();
    }
}

function renderHighlight() {
    const h = state.highlight;
    const doc = h && state.docs.get(h.id);
    if (!doc || doc.ta.hidden) {
        clearHighlight();
        return;
    }
    layoutMirror(doc, h.start, h.end);
    state.mirror.classList.add("np-visible");
    syncHighlightScroll();
}

function syncHighlightScroll() {
    const doc = state.docs.get(state.highlight?.id);
    if (!doc || !state.mirror) return;
    state.mirror.scrollTop = doc.ta.scrollTop;
    state.mirror.scrollLeft = doc.ta.scrollLeft;
}

export function clearHighlight() {
    state.highlight = null;
    if (state.mirror) {
        state.mirror.classList.remove("np-visible");
        state.mirror.replaceChildren();
    }
}

// Selects a range, scrolls it into view and either focuses the editor or highlights the range.
export function selectRange(id, start, end, focusEditor) {
    const doc = state.docs.get(id);
    if (!doc) return;
    const ta = doc.ta;
    const len = ta.value.length;
    start = Math.max(0, Math.min(start, len));
    end = Math.max(start, Math.min(end, len));
    ta.setSelectionRange(start, end);
    // When the editor already has focus the native selection is visible; no overlay needed.
    if (focusEditor || document.activeElement === ta) {
        ta.focus({ preventScroll: true });
        scrollToRange(doc, start, end, false);
    } else {
        scrollToRange(doc, start, end, true);
    }
    state.lastStatusKey = "";
    scheduleStatus();
}

// ---- Tabs: drag to reorder --------------------------------------------------------------

export function initTabDrag(tabList, dotnet) {
    state.tabDrag?.();
    let dragId = null;
    const tabOf = e => e.target?.closest?.("[data-tab-id]");
    const clearMarks = () => tabList.querySelectorAll(".np-drop-before, .np-drop-after")
        .forEach(t => t.classList.remove("np-drop-before", "np-drop-after"));

    const onStart = e => {
        const tab = tabOf(e);
        if (!tab) return;
        dragId = tab.dataset.tabId;
        e.dataTransfer.effectAllowed = "move";
        // Firefox only starts a drag when data is set.
        e.dataTransfer.setData("application/x-notepad-tab", dragId);
        tab.classList.add("np-dragging");
    };
    const onOver = e => {
        if (!dragId) return;
        const tab = tabOf(e);
        if (!tab) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = "move";
        const rect = tab.getBoundingClientRect();
        const after = e.clientX > rect.left + rect.width / 2;
        clearMarks();
        if (tab.dataset.tabId !== dragId) tab.classList.add(after ? "np-drop-after" : "np-drop-before");
    };
    const onDrop = e => {
        if (!dragId) return;
        const tab = tabOf(e);
        e.preventDefault();
        clearMarks();
        if (tab && tab.dataset.tabId !== dragId) {
            const rect = tab.getBoundingClientRect();
            const after = e.clientX > rect.left + rect.width / 2;
            dotnet.invokeMethodAsync("OnTabDropped", dragId, tab.dataset.tabId, after);
        }
        dragId = null;
    };
    const onEnd = () => {
        clearMarks();
        tabList.querySelectorAll(".np-dragging").forEach(t => t.classList.remove("np-dragging"));
        dragId = null;
    };

    // Middle-click closes a tab (handled on mouseup); stop the browser's autoscroll from starting.
    const onMiddleDown = e => { if (e.button === 1 && e.target.closest?.(".np-tab")) e.preventDefault(); };
    tabList.addEventListener("mousedown", onMiddleDown);
    tabList.addEventListener("dragstart", onStart);
    tabList.addEventListener("dragover", onOver);
    tabList.addEventListener("drop", onDrop);
    tabList.addEventListener("dragend", onEnd);
    state.tabDrag = () => {
        tabList.removeEventListener("mousedown", onMiddleDown);
        tabList.removeEventListener("dragstart", onStart);
        tabList.removeEventListener("dragover", onOver);
        tabList.removeEventListener("drop", onDrop);
        tabList.removeEventListener("dragend", onEnd);
    };
}

export function scrollTabIntoView(tabList, id) {
    const tab = tabList?.querySelector(`[data-tab-id="${CSS.escape(id)}"]`);
    tab?.scrollIntoView({ block: "nearest", inline: "nearest" });
}

// ---- Printing --------------------------------------------------------------------------

// Prints the active document as plain text. The text is assigned with textContent inside an
// isolated iframe, so it is never interpreted as HTML.
export function print(title) {
    const doc = active();
    if (!doc) return false;
    const frame = document.createElement("iframe");
    frame.setAttribute("aria-hidden", "true");
    frame.style.cssText = "position:fixed;right:0;bottom:0;width:0;height:0;border:0;visibility:hidden";
    document.body.appendChild(frame);

    const fdoc = frame.contentDocument;
    fdoc.open();
    fdoc.write("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title></title><style></style></head><body><pre></pre></body></html>");
    fdoc.close();
    fdoc.title = title;
    const o = state.options;
    fdoc.querySelector("style").textContent =
        `@page { margin: 2cm; } body { margin: 0; } pre { margin: 0; white-space: pre-wrap; overflow-wrap: anywhere; ` +
        `font-family: ${o.fontCss ?? "monospace"}; font-size: ${o.fontSizePt ?? 11}pt; font-weight: ${o.fontWeight ?? 400}; ` +
        `font-style: ${o.fontStyle ?? "normal"}; tab-size: ${o.tabWidth ?? 8}; color: #000; }`;
    fdoc.querySelector("pre").textContent = doc.ta.value;

    const cleanup = () => setTimeout(() => frame.remove(), 500);
    frame.contentWindow.addEventListener("afterprint", cleanup, { once: true });
    frame.contentWindow.focus();
    frame.contentWindow.print();
    // Some browsers do not fire afterprint for iframes.
    setTimeout(() => frame.isConnected && frame.remove(), 120_000);
    return true;
}

// ---- Misc ------------------------------------------------------------------------------

export function focusTab(id) {
    document.getElementById(`np-tab-${id}`)?.focus();
}

export function focusElement(element) {
    element?.focus?.();
    flushTypeAhead(element);
}

export function elementRect(element) {
    const r = element?.getBoundingClientRect?.();
    return r ? { left: r.left, top: r.top, right: r.right, bottom: r.bottom, width: r.width, height: r.height } : null;
}

export function viewport() {
    return { width: window.innerWidth, height: window.innerHeight };
}

// Keeps a popup menu inside the viewport.
export function fitMenu(element) {
    if (!element) return;
    const rect = element.getBoundingClientRect();
    const margin = 4;
    if (element.classList.contains("np-menu-nested")) {
        // Submenus sit beside their item: open to the left when there is no room on the right,
        // and move up when they would run past the bottom (e.g. opened from the status bar).
        if (rect.right > window.innerWidth - margin) {
            element.style.left = "auto";
            element.style.right = "calc(100% - 4px)";
        }
        const overflow = rect.bottom - (window.innerHeight - margin);
        if (overflow > 0) element.style.top = `${Math.max(-5 - overflow, margin - (rect.top + 5))}px`;
        return;
    }
    if (rect.right > window.innerWidth - margin) {
        element.style.left = `${Math.max(margin, window.innerWidth - rect.width - margin)}px`;
    }
    if (rect.bottom > window.innerHeight - margin && !element.style.bottom) {
        element.style.top = `${Math.max(margin, window.innerHeight - rect.height - margin)}px`;
    }
    if (rect.top < margin) {
        element.style.bottom = "";
        element.style.top = `${margin}px`;
    }
}

// Modal dialogs: focus the first control, keep Tab inside the dialog, restore focus on close.
export function openDialog(element) {
    const previous = document.activeElement;
    const focusables = () => [...element.querySelectorAll(
        "button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex='-1'])")]
        .filter(el => el.offsetParent !== null || el === document.activeElement);
    const first = element.querySelector("[data-autofocus]") ?? focusables()[0] ?? element;
    first.focus();
    if (first.select && first.tagName === "INPUT") first.select();
    flushTypeAhead(first);

    const onKeyDown = e => {
        if (e.key !== "Tab") return;
        const items = focusables();
        if (!items.length) return;
        const firstItem = items[0];
        const lastItem = items[items.length - 1];
        if (e.shiftKey && document.activeElement === firstItem) {
            e.preventDefault();
            lastItem.focus();
        } else if (!e.shiftKey && document.activeElement === lastItem) {
            e.preventDefault();
            firstItem.focus();
        }
    };
    element.addEventListener("keydown", onKeyDown);
    return {
        close(restoreFocus) {
            element.removeEventListener("keydown", onKeyDown);
            if (restoreFocus && previous?.isConnected) previous.focus({ preventScroll: true });
        },
    };
}

