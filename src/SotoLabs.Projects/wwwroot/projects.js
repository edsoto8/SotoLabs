// Browser interop for the SotoLabs Projects app.
// C# owns all application state and business logic. This module only does what needs the browser:
// IndexedDB storage, files (attachments, downloads), clipboard, theme detection, keyboard shortcuts
// and pointer-based drag and drop. It never decides what data means.

const DB_NAME = 'sotolabs-projects';
const DB_VERSION = 1;
const ENTITY_STORES = ['workspaces', 'boards', 'lists', 'cards', 'templates'];
const TAB_ID = Math.random().toString(36).slice(2);
const channel = 'BroadcastChannel' in window ? new BroadcastChannel('sotolabs-projects') : null;

let dbPromise = null;

function openDb() {
    if (dbPromise) return dbPromise;
    dbPromise = new Promise((resolve, reject) => {
        if (!('indexedDB' in window)) {
            reject(new Error('This browser does not support IndexedDB, so projects cannot be saved.'));
            return;
        }
        const request = indexedDB.open(DB_NAME, DB_VERSION);
        request.onupgradeneeded = (event) => {
            const db = request.result;
            // Version 1: one object store per entity kind, plus activity, files and meta.
            if (event.oldVersion < 1) {
                for (const name of ENTITY_STORES) db.createObjectStore(name, { keyPath: 'id' });
                const activity = db.createObjectStore('activity', { keyPath: 'id' });
                activity.createIndex('boardId', 'boardId');
                db.createObjectStore('files', { keyPath: 'id' });
                db.createObjectStore('meta', { keyPath: 'key' });
            }
        };
        request.onsuccess = () => {
            const db = request.result;
            // Another tab upgraded the database: close so its upgrade can finish.
            db.onversionchange = () => db.close();
            resolve(db);
        };
        request.onerror = () => reject(request.error);
        request.onblocked = () => reject(new Error('The database is blocked by another open tab. Close other tabs of this app and reload.'));
    });
    dbPromise.catch(() => { dbPromise = null; });
    return dbPromise;
}

function requestToPromise(request) {
    return new Promise((resolve, reject) => {
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
    });
}

function describeError(error) {
    const name = error && error.name || 'Error';
    if (name === 'QuotaExceededError') {
        return { ok: false, error: 'quota', message: 'The browser storage quota is full. Remove large attachments or export and delete old boards.' };
    }
    return { ok: false, error: name, message: (error && error.message) || String(error) };
}

// ------------------------------------------------------------------ data

/** Reads everything. Returns a JSON string: { snapshot, revs, schemaVersion }. */
export async function loadAll() {
    const db = await openDb();
    const tx = db.transaction([...ENTITY_STORES, 'activity', 'meta'], 'readonly');
    const result = { snapshot: {}, revs: {}, schemaVersion: 0 };
    const reads = ENTITY_STORES.map(async (name) => {
        const rows = await requestToPromise(tx.objectStore(name).getAll());
        result.snapshot[name] = rows.map((row) => {
            result.revs[name + '/' + row.id] = row.rev || 0;
            return row.data;
        });
    });
    reads.push(requestToPromise(tx.objectStore('activity').getAll()).then((rows) => { result.snapshot.activity = rows; }));
    reads.push(requestToPromise(tx.objectStore('meta').get('settings')).then((row) => { if (row) result.snapshot.settings = row.value; }));
    reads.push(requestToPromise(tx.objectStore('meta').get('schema')).then((row) => { result.schemaVersion = row ? row.value : 0; }));
    await Promise.all(reads);
    return JSON.stringify(result);
}

/**
 * Writes one batch in a single transaction. Each put/delete carries the revision this tab last saw;
 * if the stored revision differs, another tab changed the record and the whole batch is rejected.
 * payload: { puts: [{store,id,rev,data}], deletes: [{store,id,rev}], activity: [], settings, schemaVersion, clearActivity, force }
 */
export async function writeBatch(payloadJson) {
    const payload = JSON.parse(payloadJson);
    let db;
    try { db = await openDb(); } catch (e) { return describeError(e); }
    return new Promise((resolve) => {
        let tx;
        try {
            tx = db.transaction([...ENTITY_STORES, 'activity', 'meta'], 'readwrite');
        } catch (e) { resolve(describeError(e)); return; }
        const conflicts = [];
        const newRevs = {};
        let finished = false;
        const done = (value) => { if (!finished) { finished = true; resolve(value); } };
        tx.oncomplete = () => {
            if (channel) channel.postMessage({ tab: TAB_ID, type: 'changed' });
            done({ ok: true, revs: newRevs });
        };
        tx.onabort = () => {
            if (conflicts.length) done({ ok: false, error: 'conflict', conflicts, message: 'Another tab changed the same data.' });
            else done(describeError(tx.error));
        };
        tx.onerror = (event) => { event.preventDefault(); };

        const ops = [...payload.puts.map((p) => ({ ...p, kind: 'put' })), ...payload.deletes.map((d) => ({ ...d, kind: 'delete' }))];
        let pending = ops.length;
        const apply = () => {
            if (conflicts.length && !payload.force) { tx.abort(); return; }
            try {
                if (payload.clearActivity) tx.objectStore('activity').clear();
                for (const op of ops) {
                    const store = tx.objectStore(op.store);
                    if (op.kind === 'put') {
                        // Never go back: a forced write past a conflict must still out-rank every revision another tab holds.
                        const rev = Math.max(op.rev || 0, op.storedRev || 0) + 1;
                        store.put({ id: op.id, rev, data: op.data });
                        newRevs[op.store + '/' + op.id] = rev;
                    } else {
                        store.delete(op.id);
                        newRevs[op.store + '/' + op.id] = 0;
                        if (op.store === 'boards') {
                            // Permanently deleted board: drop its activity too.
                            const index = tx.objectStore('activity').index('boardId');
                            index.openKeyCursor(IDBKeyRange.only(op.id)).onsuccess = (e) => {
                                const cursor = e.target.result;
                                if (cursor) { tx.objectStore('activity').delete(cursor.primaryKey); cursor.continue(); }
                            };
                        }
                    }
                }
                const activityStore = tx.objectStore('activity');
                for (const entry of payload.activity) activityStore.put(entry);
                if (payload.settings) tx.objectStore('meta').put({ key: 'settings', value: payload.settings });
                if (payload.schemaVersion) tx.objectStore('meta').put({ key: 'schema', value: payload.schemaVersion });
            } catch (e) {
                try { tx.abort(); } catch { /* already aborted */ }
                done(describeError(e));
            }
        };
        if (pending === 0) { apply(); return; }
        // Check stored revisions first (inside the same transaction, so nothing can change in between).
        for (const op of ops) {
            const request = tx.objectStore(op.store).get(op.id);
            request.onsuccess = () => {
                const stored = request.result;
                const storedRev = stored ? (stored.rev || 0) : 0;
                op.storedRev = storedRev;
                if (storedRev !== (op.rev || 0)) conflicts.push(op.store + '/' + op.id);
                if (--pending === 0) apply();
            };
        }
    });
}

/** Deletes everything (used by "Delete all data"). */
export async function clearAll() {
    const db = await openDb();
    const tx = db.transaction([...ENTITY_STORES, 'activity', 'meta', 'files'], 'readwrite');
    for (const name of [...ENTITY_STORES, 'activity', 'meta', 'files']) tx.objectStore(name).clear();
    await new Promise((resolve, reject) => { tx.oncomplete = resolve; tx.onerror = () => reject(tx.error); tx.onabort = () => reject(tx.error); });
    if (channel) channel.postMessage({ tab: TAB_ID, type: 'changed' });
}

export async function storageInfo() {
    const info = { usage: 0, quota: 0, persisted: false, supported: false };
    if (navigator.storage && navigator.storage.estimate) {
        const estimate = await navigator.storage.estimate();
        info.usage = estimate.usage || 0;
        info.quota = estimate.quota || 0;
        info.supported = true;
    }
    if (navigator.storage && navigator.storage.persisted) info.persisted = await navigator.storage.persisted();
    return info;
}

export async function requestPersistence() {
    if (navigator.storage && navigator.storage.persist) {
        try { return await navigator.storage.persist(); } catch { return false; }
    }
    return false;
}

let lifecycleRef = null;
function onVisibility() {
    if (document.visibilityState === 'hidden' && lifecycleRef) lifecycleRef.invokeMethodAsync('FlushNow').catch(() => {});
}
function onChannelMessage(event) {
    if (event.data && event.data.tab !== TAB_ID && lifecycleRef) lifecycleRef.invokeMethodAsync('OnExternalChange').catch(() => {});
}
function onBeforeUnload(event) {
    if (window.__pmUnsaved) { event.preventDefault(); event.returnValue = ''; }
}

/** Connects tab-to-tab change notifications and "save before the page is hidden". */
export function connectLifecycle(dotnetRef) {
    lifecycleRef = dotnetRef;
    document.addEventListener('visibilitychange', onVisibility);
    window.addEventListener('beforeunload', onBeforeUnload);
    if (channel) channel.addEventListener('message', onChannelMessage);
}

export function setUnsaved(value) { window.__pmUnsaved = !!value; }

// ------------------------------------------------------------------ files

function fileId() {
    return 'f-' + (crypto.randomUUID ? crypto.randomUUID() : Math.random().toString(36).slice(2) + Date.now().toString(36));
}

/** Stores the files selected in an <input type=file>. Returns [{ok, id, name, type, size, error}]. */
export async function storeInputFiles(input, maxBytes, allowedExtensions) {
    const files = Array.from((input && input.files) || []);
    const results = [];
    const allowed = new Set(allowedExtensions.map((e) => e.toLowerCase()));
    let db;
    try { db = await openDb(); } catch (e) { return [{ ok: false, name: '', error: describeError(e).message }]; }
    for (const file of files) {
        const ext = (file.name.split('.').pop() || '').toLowerCase();
        if (!allowed.has(ext)) { results.push({ ok: false, name: file.name, error: `“.${ext}” files are not allowed.` }); continue; }
        if (file.size > maxBytes) { results.push({ ok: false, name: file.name, error: `Larger than the ${Math.round(maxBytes / 1048576)} MB limit.` }); continue; }
        const record = { id: fileId(), name: file.name, type: file.type || 'application/octet-stream', size: file.size, addedAt: new Date().toISOString(), blob: file };
        try {
            const tx = db.transaction('files', 'readwrite');
            tx.objectStore('files').put(record);
            await new Promise((resolve, reject) => { tx.oncomplete = resolve; tx.onabort = () => reject(tx.error); tx.onerror = () => reject(tx.error); });
            results.push({ ok: true, id: record.id, name: record.name, type: record.type, size: record.size });
        } catch (e) {
            results.push({ ok: false, name: file.name, error: describeError(e).message });
        }
    }
    if (input) input.value = '';
    return results;
}

async function getFile(id) {
    const db = await openDb();
    return requestToPromise(db.transaction('files').objectStore('files').get(id));
}

export async function downloadStoredFile(id, name) {
    const record = await getFile(id);
    if (!record) return false;
    // Download as an opaque binary so the browser never renders or runs it in our origin.
    const blob = new Blob([record.blob], { type: 'application/octet-stream' });
    triggerDownload(URL.createObjectURL(blob), name || record.name);
    return true;
}

const RASTER_TYPES = ['image/png', 'image/jpeg', 'image/gif', 'image/webp', 'image/bmp'];

/**
 * An object URL for previewing an image. Raster images get a URL with their own (allow-listed) type.
 * SVG can contain script, which would run in this origin if its blob URL were opened as a page (for example
 * with "Open image in new tab"), so an SVG is drawn onto a canvas and previewed as a PNG instead.
 */
export async function imageUrl(id) {
    const record = await getFile(id);
    if (!record) return null;
    const type = (record.type || '').toLowerCase();
    if (RASTER_TYPES.includes(type)) return URL.createObjectURL(new Blob([record.blob], { type }));
    if (type === 'image/svg+xml' || /\.svg$/i.test(record.name || '')) return await svgToPngUrl(record.blob);
    return null;
}

async function svgToPngUrl(blob) {
    const svgUrl = URL.createObjectURL(new Blob([blob], { type: 'image/svg+xml' }));
    try {
        // An SVG loaded through <img> never runs scripts or loads external resources.
        const img = new Image();
        img.decoding = 'async';
        img.src = svgUrl;
        await img.decode();
        const max = 2048;
        let w = img.naturalWidth || 512, h = img.naturalHeight || 512;
        const scale = Math.min(1, max / Math.max(w, h));
        w = Math.max(1, Math.round(w * scale)); h = Math.max(1, Math.round(h * scale));
        const canvas = document.createElement('canvas');
        canvas.width = w; canvas.height = h;
        canvas.getContext('2d').drawImage(img, 0, 0, w, h);
        const png = await new Promise((resolve) => canvas.toBlob(resolve, 'image/png'));
        return png ? URL.createObjectURL(png) : null;
    } catch {
        return null;
    } finally {
        URL.revokeObjectURL(svgUrl);
    }
}

export function revokeUrl(url) { if (url) URL.revokeObjectURL(url); }

export async function readStoredText(id, maxChars) {
    const record = await getFile(id);
    if (!record) return null;
    const text = await record.blob.slice(0, maxChars * 4).text();
    return text.slice(0, maxChars);
}

/** Ids of stored files; with minAgeMs, only files added at least that long ago (or with no known time). */
export async function fileIds(minAgeMs) {
    const db = await openDb();
    const store = db.transaction('files').objectStore('files');
    if (!minAgeMs) return requestToPromise(store.getAllKeys());
    const cutoff = Date.now() - minAgeMs;
    const ids = [];
    await new Promise((resolve, reject) => {
        const request = store.openCursor();
        request.onerror = () => reject(request.error);
        request.onsuccess = () => {
            const cursor = request.result;
            if (!cursor) { resolve(); return; }
            const added = Date.parse(cursor.value.addedAt || '');
            if (Number.isNaN(added) || added <= cutoff) ids.push(cursor.key);
            cursor.continue();
        };
    });
    return ids;
}

export async function deleteFiles(ids) {
    if (!ids.length) return;
    const db = await openDb();
    const tx = db.transaction('files', 'readwrite');
    for (const id of ids) tx.objectStore('files').delete(id);
    await new Promise((resolve) => { tx.oncomplete = resolve; tx.onerror = resolve; tx.onabort = resolve; });
}

export async function filesSize() {
    const db = await openDb();
    let total = 0;
    await new Promise((resolve) => {
        const request = db.transaction('files').objectStore('files').openCursor();
        request.onsuccess = () => {
            const cursor = request.result;
            if (!cursor) { resolve(); return; }
            total += cursor.value.size || 0;
            cursor.continue();
        };
        request.onerror = resolve;
    });
    return total;
}

function triggerDownload(url, name) {
    const a = document.createElement('a');
    a.href = url;
    a.download = name;
    a.rel = 'noopener';
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 30000);
}

export function downloadText(name, text, mime) {
    triggerDownload(URL.createObjectURL(new Blob([text], { type: mime || 'text/plain' })), name);
}

function blobToBase64(blob) {
    return new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(String(reader.result).split(',')[1] || '');
        reader.onerror = () => reject(reader.error);
        reader.readAsDataURL(blob);
    });
}

/** Downloads a backup: the exported JSON plus every referenced stored file as base64. */
export async function downloadBackupWithFiles(name, json, fileIdList) {
    const data = JSON.parse(json);
    data.files = [];
    for (const id of fileIdList) {
        const record = await getFile(id);
        if (!record) continue;
        data.files.push({ id: record.id, name: record.name, type: record.type, size: record.size, addedAt: record.addedAt, base64: await blobToBase64(record.blob) });
    }
    downloadText(name, JSON.stringify(data), 'application/json');
    return data.files.length;
}

/** Reads the first file of an input as text (for JSON / CSV imports). */
export async function readInputText(input) {
    const file = input && input.files && input.files[0];
    if (!file) return null;
    const text = await file.text();
    input.value = '';
    return JSON.stringify({ name: file.name, size: file.size, text });
}

/**
 * Restores files embedded in a backup (skips ids that already exist). Each file must have an allowed
 * extension, valid base64 and be at most maxBytes; others are skipped. Returns the number restored.
 */
export async function restoreBackupFiles(json, maxBytes, allowedExtensions) {
    let data;
    try { data = JSON.parse(json); } catch { return 0; }
    if (!data || !Array.isArray(data.files)) return 0;
    const allowed = new Set((allowedExtensions || []).map((e) => String(e).toLowerCase()));
    const db = await openDb();
    let restored = 0;
    for (const f of data.files) {
        if (!f || typeof f.id !== 'string' || f.id.length > 256 || typeof f.base64 !== 'string') continue;
        const name = String(f.name || 'file').slice(0, 500);
        const ext = (name.split('.').pop() || '').toLowerCase();
        if (!allowed.has(ext)) continue;
        if (f.base64.length * 3 / 4 > maxBytes + 3) continue;
        let bytes;
        try { bytes = Uint8Array.from(atob(f.base64), (c) => c.charCodeAt(0)); } catch { continue; }
        if (bytes.length > maxBytes) continue;
        if (await getFile(f.id)) continue;
        const type = typeof f.type === 'string' && /^[\w.+-]+\/[\w.+-]+$/.test(f.type) ? f.type.toLowerCase() : 'application/octet-stream';
        const tx = db.transaction('files', 'readwrite');
        tx.objectStore('files').put({ id: f.id, name, type, size: bytes.length, addedAt: typeof f.addedAt === 'string' ? f.addedAt : new Date().toISOString(), blob: new Blob([bytes], { type }) });
        await new Promise((resolve, reject) => { tx.oncomplete = resolve; tx.onabort = () => reject(tx.error); tx.onerror = () => reject(tx.error); });
        restored++;
    }
    return restored;
}

// Single-line text areas (card titles, composers, checklist items): Enter commits through the component's
// keydown handler, so stop the browser from inserting a newline first. Shift+Enter is left alone.
document.addEventListener('keydown', (event) => {
    if (event.key === 'Enter' && !event.shiftKey && !event.isComposing && event.target instanceof HTMLTextAreaElement
        && event.target.hasAttribute('data-enter-commits')) {
        event.preventDefault();
    }
}, true);
// Also covers an Enter whose keydown happened elsewhere (e.g. opening a card from search moves focus here).
document.addEventListener('beforeinput', (event) => {
    if ((event.inputType === 'insertLineBreak' || event.inputType === 'insertParagraph') && event.target instanceof HTMLTextAreaElement
        && event.target.hasAttribute('data-enter-commits')) {
        event.preventDefault();
    }
}, true);

let pendingImportFiles = [];

/**
 * Reads an import file. Embedded attachment files (a backup's "files" array) stay here in JavaScript until
 * restorePendingImportFiles() is called, so large base64 data never crosses into .NET. Returns
 * { name, size, text, fileCount } where text is the JSON without the files array (or the raw text if it
 * is not JSON, so the preview can report the problem).
 */
export async function readImportFile(input) {
    pendingImportFiles = [];
    const file = input && input.files && input.files[0];
    if (!file) return null;
    let text = await file.text();
    input.value = '';
    try {
        const data = JSON.parse(text);
        if (data && typeof data === 'object' && Array.isArray(data.files)) {
            pendingImportFiles = data.files;
            delete data.files;
            text = JSON.stringify(data);
        }
    } catch { /* not JSON: hand the raw text over */ }
    return JSON.stringify({ name: file.name, size: file.size, text, fileCount: pendingImportFiles.length });
}

/** Writes the embedded files of the last read import file (only ids in allowedIds; existing ids are kept). */
export async function restorePendingImportFiles(allowedIds, maxBytes, allowedExtensions) {
    const allowed = new Set(allowedIds || []);
    const files = pendingImportFiles.filter((f) => f && allowed.has(f.id));
    pendingImportFiles = [];
    return restoreBackupFiles(JSON.stringify({ files }), maxBytes, allowedExtensions);
}

export function clearPendingImport() { pendingImportFiles = []; }

/** Removes card description drafts kept in localStorage. */
export function clearDrafts() {
    try {
        const keys = [];
        for (let i = 0; i < localStorage.length; i++) {
            const key = localStorage.key(i);
            if (key && key.startsWith('sotolabs.projects.draft.')) keys.push(key);
        }
        keys.forEach((key) => localStorage.removeItem(key));
        return keys.length;
    } catch { return 0; }
}

// ------------------------------------------------------------------ small helpers

export async function copyText(text) {
    try { await navigator.clipboard.writeText(text); return true; } catch { return false; }
}

export function prefersDark() { return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches; }

export function watchTheme(dotnetRef) {
    if (!window.matchMedia) return;
    window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', (e) => {
        dotnetRef.invokeMethodAsync('OnSystemThemeChanged', e.matches).catch(() => {});
    });
}

export function getItem(key) { try { return localStorage.getItem(key); } catch { return null; } }
export function setItem(key, value) { try { localStorage.setItem(key, value); return true; } catch { return false; } }
export function removeItem(key) { try { localStorage.removeItem(key); } catch { /* ignore */ } }

export function focus(selector) {
    const el = typeof selector === 'string' ? document.querySelector(selector) : selector;
    if (el && el.focus) { el.focus({ preventScroll: false }); if (el.select && el.dataset.selectAll !== undefined) el.select(); return true; }
    return false;
}

export function scrollIntoView(selector) {
    const el = document.querySelector(selector);
    const reduce = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (el) el.scrollIntoView({ block: 'nearest', inline: 'nearest', behavior: reduce ? 'auto' : 'smooth' });
}

export function setThemeAttribute(theme) { document.documentElement.setAttribute('data-pm-theme', theme); }
export function clearThemeAttribute() { document.documentElement.removeAttribute('data-pm-theme'); }

export function now() { return performance.now(); }

// ------------------------------------------------------------------ keyboard shortcuts

function isTyping(target) {
    if (!target || !(target instanceof Element)) return false;
    if (target.isContentEditable) return true;
    const tag = target.tagName;
    if (tag === 'TEXTAREA' || tag === 'SELECT') return true;
    if (tag === 'INPUT') {
        const type = (target.getAttribute('type') || 'text').toLowerCase();
        return !['checkbox', 'radio', 'button', 'submit', 'range', 'color', 'file'].includes(type);
    }
    return false;
}

let shortcutHandler = null;

/** Board shortcuts: N, F, /, ?, Ctrl/Cmd+Z, Ctrl/Cmd+Shift+Z (and Ctrl+Y). Ignored while typing. */
/**
 * Escape closes the innermost thing: fields that handle Escape themselves (data-escape-local) first, then an
 * open popover, then the topmost dialog (through its data-modal-close button), then app-level panels in .NET.
 */
function handleEscape(e, dotnetRef) {
    if (e.target instanceof Element && e.target.closest('[data-escape-local]')) return;
    const backdrops = document.querySelectorAll('.pm-backdrop-clear');
    if (backdrops.length) { e.preventDefault(); backdrops[backdrops.length - 1].click(); return; }
    const modals = document.querySelectorAll('.pm-modal-backdrop');
    if (modals.length) {
        const close = modals[modals.length - 1].querySelector('[data-modal-close]');
        if (close) { e.preventDefault(); close.click(); return; }
    }
    dotnetRef.invokeMethodAsync('OnShortcut', 'escape').catch(() => {});
}

export function registerShortcuts(dotnetRef) {
    unregisterShortcuts();
    shortcutHandler = (e) => {
        if (e.defaultPrevented || dragState) return;
        const mod = e.ctrlKey || e.metaKey;
        if (e.key === 'Escape') { handleEscape(e, dotnetRef); return; }
        if (isTyping(e.target)) return;
        if (document.querySelector('.pm-modal-open') && e.key !== '?' && !mod) return;
        let action = null;
        if (mod && !e.altKey && (e.key === 'z' || e.key === 'Z')) action = e.shiftKey ? 'redo' : 'undo';
        else if (mod && !e.altKey && !e.shiftKey && (e.key === 'y' || e.key === 'Y')) action = 'redo';
        else if (!mod && !e.altKey) {
            if (e.key === 'n' || e.key === 'N') action = 'new-card';
            else if (e.key === 'f' || e.key === 'F') action = 'filter';
            else if (e.key === '/') action = 'search';
            else if (e.key === '?') action = 'help';
        }
        if (!action) return;
        e.preventDefault();
        dotnetRef.invokeMethodAsync('OnShortcut', action).catch(() => {});
    };
    document.addEventListener('keydown', shortcutHandler);
}

export function unregisterShortcuts() {
    if (shortcutHandler) document.removeEventListener('keydown', shortcutHandler);
    shortcutHandler = null;
}

// ------------------------------------------------------------------ drag and drop
//
// Pointer-event based (mouse, pen and touch). The dragged element is never moved in the DOM (Blazor
// owns the DOM): a floating clone follows the pointer and a drop indicator shows the target. On drop,
// C# receives (itemId, containerId, beforeId) and re-renders. Touch drags start after a short press so
// normal swipes still scroll. Escape or pointercancel cancels. Edges of scroll containers auto-scroll.

let dragState = null;
const LONG_PRESS_MS = 260;
const MOVE_THRESHOLD = 5;
const EDGE = 56;

const sortables = new Map();
let nextSortableId = 1;

/**
 * options: { item, container, handle?, axis: 'x'|'y', itemId, containerId, method, scrollX?, group? }
 * item/container/handle/scrollX are CSS selectors; itemId/containerId are data-attribute names.
 */
export function makeSortable(root, options, dotnetRef) {
    const id = nextSortableId++;
    const onDown = (e) => pointerDown(e, root, options, dotnetRef);
    root.addEventListener('pointerdown', onDown);
    sortables.set(id, () => root.removeEventListener('pointerdown', onDown));
    return id;
}

export function disposeSortable(id) {
    const dispose = sortables.get(id);
    if (dispose) { dispose(); sortables.delete(id); }
}

function pointerDown(e, root, opt, dotnetRef) {
    if (dragState || (e.pointerType === 'mouse' && e.button !== 0)) return;
    const item = e.target.closest(opt.item);
    if (!item || !root.contains(item)) return;
    // Nested sortables (checklist items inside a card dialog) handle their own events.
    if (item.closest('[data-sortable-root]') !== root.closest('[data-sortable-root]') && root.hasAttribute('data-sortable-root')) return;
    if (opt.handle && !e.target.closest(opt.handle)) return;
    if (e.target.closest(opt.ignore || 'input, textarea, select, button:not([data-drag-ok]), a, [contenteditable], [data-no-drag]')) return;

    const pending = {
        root, opt, dotnetRef, item,
        startX: e.clientX, startY: e.clientY, x: e.clientX, y: e.clientY,
        pointerId: e.pointerId, touch: e.pointerType !== 'mouse', timer: null, active: false,
    };
    const cleanupPending = () => {
        window.removeEventListener('pointermove', onMove);
        window.removeEventListener('pointerup', onUp);
        window.removeEventListener('pointercancel', onCancel);
        clearTimeout(pending.timer);
    };
    const onMove = (ev) => {
        if (ev.pointerId !== pending.pointerId) return;
        pending.x = ev.clientX; pending.y = ev.clientY;
        const dist = Math.hypot(ev.clientX - pending.startX, ev.clientY - pending.startY);
        if (!pending.active) {
            if (pending.touch) { if (dist > 10) cleanupPending(); return; }
            if (dist < MOVE_THRESHOLD) return;
            beginDrag(pending, cleanupPending);
        }
    };
    const onUp = () => cleanupPending();
    const onCancel = () => cleanupPending();
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('pointercancel', onCancel);
    if (pending.touch) {
        pending.timer = setTimeout(() => beginDrag(pending, cleanupPending), LONG_PRESS_MS);
    }
}

function beginDrag(p, cleanupPending) {
    cleanupPending();
    const rect = p.item.getBoundingClientRect();
    const ghost = p.item.cloneNode(true);
    ghost.classList.add('pm-drag-ghost');
    ghost.removeAttribute('id');
    ghost.style.width = rect.width + 'px';
    ghost.style.height = rect.height + 'px';
    ghost.style.left = '0px';
    ghost.style.top = '0px';
    document.body.appendChild(ghost);
    const indicator = document.createElement('div');
    indicator.className = 'pm-drop-indicator';
    indicator.hidden = true;
    document.body.appendChild(indicator);
    p.item.classList.add('pm-drag-source');
    document.body.classList.add('pm-dragging');
    if (navigator.vibrate && p.touch) { try { navigator.vibrate(15); } catch { /* ignore */ } }

    const fromContainer = p.item.closest(p.opt.container);
    dragState = {
        ...p, ghost, indicator, offsetX: p.x - rect.left, offsetY: p.y - rect.top,
        fromContainerId: fromContainer ? fromContainer.getAttribute(p.opt.containerId) : null,
        originalBeforeId: nextItemId(p.item, p.opt),
        target: null, raf: 0,
    };
    dragState.active = true;
    window.addEventListener('pointermove', dragMove, { passive: false });
    window.addEventListener('pointerup', dragEnd);
    window.addEventListener('pointercancel', dragCancel);
    window.addEventListener('keydown', dragKey, true);
    window.addEventListener('touchmove', preventTouchScroll, { passive: false });
    window.addEventListener('contextmenu', preventDefault, true);
    position(p.x, p.y);
    dragState.raf = requestAnimationFrame(autoScroll);
}

function preventTouchScroll(e) { if (dragState) e.preventDefault(); }
function preventDefault(e) { e.preventDefault(); }

function nextItemId(item, opt) {
    let next = item.nextElementSibling;
    while (next && !next.matches(opt.item)) next = next.nextElementSibling;
    return next ? next.getAttribute(opt.itemId) : null;
}

function dragMove(e) {
    if (!dragState || e.pointerId !== dragState.pointerId) return;
    e.preventDefault();
    position(e.clientX, e.clientY);
}

function position(x, y) {
    const s = dragState;
    s.x = x; s.y = y;
    s.ghost.style.transform = `translate(${x - s.offsetX}px, ${y - s.offsetY}px) rotate(2deg)`;
    computeTarget();
}

function findContainer(x, y) {
    const s = dragState;
    const under = document.elementFromPoint(x, y);
    if (!under) return null;
    let container = under.closest(s.opt.container);
    if (!container && s.opt.zone) {
        const zone = under.closest(s.opt.zone);
        if (zone) container = zone.querySelector(s.opt.container);
    }
    if (container && !s.root.contains(container)) return null;
    return container;
}

function computeTarget() {
    const s = dragState;
    const container = findContainer(s.x, s.y);
    if (!container) { s.target = null; s.indicator.hidden = true; return; }
    const items = Array.from(container.querySelectorAll(':scope > ' + s.opt.item + ', :scope > * > ' + s.opt.item))
        .filter((el) => el !== s.item && el.closest(s.opt.container) === container);
    const horizontal = s.opt.axis === 'x';
    let before = null;
    for (const el of items) {
        const r = el.getBoundingClientRect();
        const mid = horizontal ? r.left + r.width / 2 : r.top + r.height / 2;
        if ((horizontal ? s.x : s.y) < mid) { before = el; break; }
    }
    const containerId = container.getAttribute(s.opt.containerId);
    s.target = { containerId, beforeId: before ? before.getAttribute(s.opt.itemId) : null };

    const cr = container.getBoundingClientRect();
    const ind = s.indicator;
    ind.hidden = false;
    if (horizontal) {
        let left;
        if (before) left = before.getBoundingClientRect().left - 5;
        else if (items.length) left = items[items.length - 1].getBoundingClientRect().right + 3;
        else left = cr.left + 4;
        ind.className = 'pm-drop-indicator pm-drop-indicator-v';
        ind.style.left = left + 'px';
        ind.style.top = (cr.top + 4) + 'px';
        ind.style.height = Math.max(40, Math.min(cr.height, window.innerHeight - cr.top) - 8) + 'px';
        ind.style.width = '';
    } else {
        let top;
        if (before) top = before.getBoundingClientRect().top - 4;
        else if (items.length) top = items[items.length - 1].getBoundingClientRect().bottom + 2;
        else top = cr.top + 4;
        ind.className = 'pm-drop-indicator';
        ind.style.top = top + 'px';
        ind.style.left = (cr.left + 4) + 'px';
        ind.style.width = (cr.width - 8) + 'px';
        ind.style.height = '';
    }
}

function scrollableAncestor(el, horizontal) {
    while (el && el !== document.body) {
        const style = getComputedStyle(el);
        const overflow = horizontal ? style.overflowX : style.overflowY;
        if ((overflow === 'auto' || overflow === 'scroll') &&
            (horizontal ? el.scrollWidth > el.clientWidth : el.scrollHeight > el.clientHeight)) return el;
        el = el.parentElement;
    }
    return null;
}

function edgeSpeed(pos, start, end) {
    if (pos < start + EDGE) return -Math.ceil((start + EDGE - pos) / 4);
    if (pos > end - EDGE) return Math.ceil((pos - (end - EDGE)) / 4);
    return 0;
}

function autoScroll() {
    const s = dragState;
    if (!s) return;
    let scrolled = false;
    const under = document.elementFromPoint(s.x, s.y);
    const vertical = under && scrollableAncestor(under, false);
    if (vertical) {
        const r = vertical.getBoundingClientRect();
        const dy = edgeSpeed(s.y, r.top, r.bottom);
        if (dy) { const before = vertical.scrollTop; vertical.scrollTop += dy; scrolled ||= vertical.scrollTop !== before; }
    }
    const boardScroller = s.opt.scrollX ? document.querySelector(s.opt.scrollX) : (under && scrollableAncestor(under, true));
    if (boardScroller) {
        const r = boardScroller.getBoundingClientRect();
        const dx = edgeSpeed(s.x, r.left, r.right);
        if (dx) { const before = boardScroller.scrollLeft; boardScroller.scrollLeft += dx; scrolled ||= boardScroller.scrollLeft !== before; }
    }
    if (scrolled) computeTarget();
    s.raf = requestAnimationFrame(autoScroll);
}

function dragKey(e) {
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); finishDrag(false); }
}

function dragEnd(e) { if (dragState && e.pointerId === dragState.pointerId) finishDrag(true); }
function dragCancel(e) { if (dragState && e.pointerId === dragState.pointerId) finishDrag(false); }

function suppressNextClick() {
    const handler = (e) => { e.stopPropagation(); e.preventDefault(); };
    window.addEventListener('click', handler, { capture: true, once: true });
    setTimeout(() => window.removeEventListener('click', handler, { capture: true }), 50);
}

function finishDrag(drop) {
    const s = dragState;
    if (!s) return;
    dragState = null;
    cancelAnimationFrame(s.raf);
    window.removeEventListener('pointermove', dragMove);
    window.removeEventListener('pointerup', dragEnd);
    window.removeEventListener('pointercancel', dragCancel);
    window.removeEventListener('keydown', dragKey, true);
    window.removeEventListener('touchmove', preventTouchScroll);
    window.removeEventListener('contextmenu', preventDefault, true);
    s.indicator.remove();
    document.body.classList.remove('pm-dragging');
    suppressNextClick();
    const itemId = s.item.getAttribute(s.opt.itemId);
    const target = s.target;
    const unchanged = !target || (target.containerId === s.fromContainerId && (target.beforeId === s.originalBeforeId || target.beforeId === itemId));
    if (drop && target && !unchanged) {
        // Keep the ghost briefly where it was dropped while Blazor re-renders, then fade it out.
        s.ghost.classList.add('pm-drag-ghost-drop');
        s.dotnetRef.invokeMethodAsync(s.opt.method, itemId, target.containerId, target.beforeId)
            .catch(() => {})
            .finally(() => {
                s.item.classList.remove('pm-drag-source');
                setTimeout(() => s.ghost.remove(), 120);
            });
    } else {
        s.ghost.remove();
        s.item.classList.remove('pm-drag-source');
    }
}

/** Test hook: true while a drag is in progress. */
export function isDragging() { return !!dragState; }

/** The list that contains the focused element, if any (used by the "N" shortcut). */
export function activeListId() {
    const el = document.activeElement;
    const list = el && el.closest && el.closest('.pm-list[data-list-id]');
    return list ? list.getAttribute('data-list-id') : null;
}

// ------------------------------------------------------------------ keyboard navigation on a board

const keyNavs = new Map();

/**
 * Arrow keys move focus between cards ([data-card-id]) and lists; Shift+arrows, Enter and Space are
 * sent to .NET (move / open / toggle complete). Focus is restored after .NET re-renders.
 */
export function initKeyboardNav(root, dotnetRef) {
    const id = nextSortableId++;
    const handler = async (e) => {
        if (dragState || isTyping(e.target) || e.ctrlKey || e.metaKey || e.altKey) return;
        const card = e.target.closest('[data-card-id]');
        const listHead = !card && e.target.closest('[data-list-handle]');
        if (card && root.contains(card)) {
            const cardId = card.getAttribute('data-card-id');
            const key = e.key;
            if (key === 'Enter') { e.preventDefault(); dotnetRef.invokeMethodAsync('OnCardKey', cardId, 'open'); return; }
            if (key === ' ') { e.preventDefault(); await dotnetRef.invokeMethodAsync('OnCardKey', cardId, 'toggle'); refocus(root, `[data-card-id="${cardId}"]`); return; }
            if (!key.startsWith('Arrow')) return;
            e.preventDefault();
            if (e.shiftKey) {
                const dir = key.slice(5).toLowerCase();
                await dotnetRef.invokeMethodAsync('OnCardKey', cardId, 'move-' + dir);
                refocus(root, `[data-card-id="${cardId}"]`);
                return;
            }
            const container = card.closest('.pm-list');
            const cards = Array.from(container.querySelectorAll('[data-card-id]'));
            const index = cards.indexOf(card);
            if (key === 'ArrowUp' && index > 0) cards[index - 1].focus();
            else if (key === 'ArrowDown' && index < cards.length - 1) cards[index + 1].focus();
            else if (key === 'ArrowLeft' || key === 'ArrowRight') {
                const lists = Array.from(root.querySelectorAll('.pm-list[data-list-id]'));
                let li = lists.indexOf(container);
                const step = key === 'ArrowLeft' ? -1 : 1;
                for (li += step; li >= 0 && li < lists.length; li += step) {
                    const targetCards = lists[li].querySelectorAll('[data-card-id]');
                    if (targetCards.length) { targetCards[Math.min(index, targetCards.length - 1)].focus(); break; }
                }
            }
            card.ownerDocument.activeElement && card.ownerDocument.activeElement.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        } else if (listHead && root.contains(listHead) && e.shiftKey && (e.key === 'ArrowLeft' || e.key === 'ArrowRight')) {
            e.preventDefault();
            const listId = listHead.closest('[data-list-id]').getAttribute('data-list-id');
            await dotnetRef.invokeMethodAsync('OnListKey', listId, e.key === 'ArrowLeft' ? 'left' : 'right');
            refocus(root, `.pm-list[data-list-id="${listId}"] [data-list-handle]`);
        }
    };
    root.addEventListener('keydown', handler);
    keyNavs.set(id, () => root.removeEventListener('keydown', handler));
    return id;
}

export function disposeKeyboardNav(id) {
    const dispose = keyNavs.get(id);
    if (dispose) { dispose(); keyNavs.delete(id); }
}

function refocus(root, selector) {
    requestAnimationFrame(() => requestAnimationFrame(() => {
        const el = root.querySelector(selector);
        if (el) { el.focus(); el.scrollIntoView({ block: 'nearest', inline: 'nearest' }); }
    }));
}
