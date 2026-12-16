// Browser storage for Notepad.
//
// IndexedDB ("sotolabs-notepad") holds session recovery data: tab metadata written by .NET,
// and document text, caret/scroll state and file handles written by the editor module.
// localStorage holds small preferences. Nothing here ever leaves the browser.

const DB_NAME = "sotolabs-notepad";
const DB_VERSION = 1;
const STORES = ["sessions", "texts", "views", "handles", "recent", "transfer"];

let dbPromise = null;
let errorHandler = null;
let reportedError = false;

export function setErrorHandler(handler) {
    errorHandler = handler;
    reportedError = false;
}

function reportError(error) {
    // Never include document content in diagnostics: only the error name and message.
    console.warn("Notepad storage error:", error?.name ?? "Error", error?.message ?? "");
    if (!reportedError && errorHandler) {
        reportedError = true;
        errorHandler(`${error?.name ?? "Error"}: ${error?.message ?? "Storage is unavailable."}`);
    }
}

function openDb() {
    if (dbPromise) return dbPromise;
    dbPromise = new Promise((resolve, reject) => {
        if (!("indexedDB" in window)) {
            reject(new Error("IndexedDB is not supported in this browser."));
            return;
        }

        let request;
        try {
            request = indexedDB.open(DB_NAME, DB_VERSION);
        } catch (e) {
            reject(e);
            return;
        }

        request.onupgradeneeded = () => {
            const db = request.result;
            for (const name of STORES) {
                if (db.objectStoreNames.contains(name)) continue;
                const store = db.createObjectStore(name, { keyPath: "key" });
                if (name === "texts" || name === "views" || name === "handles") {
                    store.createIndex("session", "session", { unique: false });
                }
            }
        };
        request.onsuccess = () => {
            const db = request.result;
            // Another tab upgrading the schema: close so it is not blocked.
            db.onversionchange = () => db.close();
            resolve(db);
        };
        request.onerror = () => reject(request.error ?? new Error("Could not open IndexedDB."));
        request.onblocked = () => reject(new Error("IndexedDB is blocked by another tab."));
    });
    dbPromise.catch(() => { dbPromise = null; });
    return dbPromise;
}

function promisify(request) {
    return new Promise((resolve, reject) => {
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error);
    });
}

async function run(storeName, mode, action) {
    const db = await openDb();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(storeName, mode);
        const store = tx.objectStore(storeName);
        let result;
        Promise.resolve(action(store)).then(r => { result = r; }, reject);
        tx.oncomplete = () => resolve(result);
        tx.onerror = () => reject(tx.error);
        tx.onabort = () => reject(tx.error ?? new Error("Transaction aborted."));
    });
}

const docKey = (session, id) => `${session}|${id}`;

async function guarded(action, fallback) {
    try {
        return await action();
    } catch (e) {
        reportError(e);
        return fallback;
    }
}

export async function isAvailable() {
    try {
        await openDb();
        return true;
    } catch (e) {
        reportError(e);
        return false;
    }
}

// ---- Session ownership ----------------------------------------------------------------

// Session key → function that releases its lock.
const heldLocks = new Map();

// Each browser tab owns one session. Web Locks stop two tabs from writing the same session;
// a tab that cannot get the requested session starts a fresh one.
export async function acquireSession(requested) {
    // Returning to the page within the app: this page already owns the session.
    if (heldLocks.has(requested)) return requested;
    const tryLock = key => new Promise(resolve => {
        if (!navigator.locks?.request) {
            resolve(true);
            return;
        }
        navigator.locks.request(`sotolabs-notepad:${key}`, { ifAvailable: true }, lock => {
            if (!lock) {
                resolve(false);
                return undefined;
            }
            resolve(true);
            // Hold the lock until the page closes or Notepad is left within the app.
            return new Promise(release => heldLocks.set(key, release));
        }).catch(() => resolve(true));
    });

    if (await tryLock(requested)) return requested;
    const key = newWindowKey();
    await tryLock(key);
    return key;
}

export function releaseSessions() {
    for (const release of heldLocks.values()) release();
    heldLocks.clear();
}

export function newWindowKey() {
    const random = globalThis.crypto?.randomUUID
        ? crypto.randomUUID().replaceAll("-", "").slice(0, 12)
        : Math.random().toString(36).slice(2, 14);
    return `w-${random}`;
}

// ---- Session metadata (JSON produced by .NET) -----------------------------------------

export function saveSessionMeta(session, json) {
    return guarded(() => run("sessions", "readwrite", s => s.put({ key: session, json, updatedAt: Date.now() })).then(() => true), false);
}

export function loadSessionMeta(session) {
    return guarded(() => run("sessions", "readonly", s => promisify(s.get(session))).then(r => r?.json ?? null), null);
}

// ---- Document text, view state and handles --------------------------------------------

export function putText(session, id, text, modified) {
    return guarded(() => run("texts", "readwrite", s => s.put({ key: docKey(session, id), session, text, modified: !!modified, updatedAt: Date.now() })).then(() => true), false);
}

// { text, modified } or null when the document's text was not stored.
export function getTextRecord(session, id) {
    return guarded(() => run("texts", "readonly", s => promisify(s.get(docKey(session, id))))
        .then(r => (typeof r?.text === "string" ? { text: r.text, modified: r.modified === true } : null)), null);
}

export function putView(session, id, view) {
    return guarded(() => run("views", "readwrite", s => s.put({ key: docKey(session, id), session, ...view, updatedAt: Date.now() })).then(() => true), false);
}

export function getView(session, id) {
    return guarded(() => run("views", "readonly", s => promisify(s.get(docKey(session, id)))), null);
}

export function putHandle(session, id, handle) {
    return guarded(() => run("handles", "readwrite", s => s.put({ key: docKey(session, id), session, handle, updatedAt: Date.now() })).then(() => true), false);
}

export function getHandle(session, id) {
    return guarded(() => run("handles", "readonly", s => promisify(s.get(docKey(session, id)))).then(r => r?.handle ?? null), null);
}

// ---- Last-moment text (page hide) ------------------------------------------------------
// An IndexedDB write started while the page is closing may never finish. Edits that were still
// waiting to be stored are also written synchronously to localStorage, and restore prefers them.

const LAST_PREFIX = "sotolabs.notepad.last:";
const LAST_MAX_CHARS = 1_000_000;
const lastKey = (session, id) => `${LAST_PREFIX}${docKey(session, id)}`;

export function putLastText(session, id, text, modified) {
    if (text.length > LAST_MAX_CHARS) return false;
    return setItem(lastKey(session, id), JSON.stringify({ text, modified: !!modified }));
}

export function takeLastText(session, id) {
    const raw = getItem(lastKey(session, id));
    if (raw === null) return null;
    removeItem(lastKey(session, id));
    try {
        const value = JSON.parse(raw);
        return typeof value?.text === "string" ? { text: value.text, modified: value.modified === true } : null;
    } catch {
        return null;
    }
}

export function dropLastText(session, id) {
    removeItem(lastKey(session, id));
}

function clearLastTexts(session) {
    try {
        const prefix = session === undefined ? LAST_PREFIX : `${LAST_PREFIX}${docKey(session, "")}`;
        for (const key of Object.keys(localStorage)) if (key.startsWith(prefix)) localStorage.removeItem(key);
    } catch {
        // Storage unavailable: nothing was written either.
    }
}

export async function deleteDocument(session, id) {
    dropLastText(session, id);
    const key = docKey(session, id);
    for (const store of ["texts", "views", "handles"]) {
        await guarded(() => run(store, "readwrite", s => s.delete(key)), null);
    }
}

async function deleteBySession(storeName, session) {
    await run(storeName, "readwrite", store => new Promise((resolve, reject) => {
        const request = store.index("session").openCursor(IDBKeyRange.only(session));
        request.onsuccess = () => {
            const cursor = request.result;
            if (!cursor) {
                resolve();
                return;
            }
            cursor.delete();
            cursor.continue();
        };
        request.onerror = () => reject(request.error);
    }));
}

// Removes stored documents of a session that are no longer referenced (open or recently closed).
// Records written at or after `snapshotTime` belong to documents newer than the snapshot and are kept.
export async function pruneSession(session, keepIds, snapshotTime) {
    // An empty list would wipe the whole session; a session always has at least one tab, so skip.
    if (!keepIds?.length) return;
    const keep = new Set(keepIds.map(id => docKey(session, id)));
    const since = snapshotTime ?? Date.now();
    try {
        const prefix = `${LAST_PREFIX}${docKey(session, "")}`;
        for (const key of Object.keys(localStorage)) {
            if (key.startsWith(prefix) && !keep.has(key.slice(LAST_PREFIX.length))) localStorage.removeItem(key);
        }
    } catch {
        // localStorage unavailable.
    }
    await guarded(async () => {
        for (const storeName of ["texts", "views", "handles"]) {
            await run(storeName, "readwrite", store => new Promise((resolve, reject) => {
                const request = store.index("session").openCursor(IDBKeyRange.only(session));
                request.onsuccess = () => {
                    const cursor = request.result;
                    if (!cursor) {
                        resolve();
                        return;
                    }
                    if (!keep.has(cursor.value.key) && (cursor.value.updatedAt ?? 0) < since) cursor.delete();
                    cursor.continue();
                };
                request.onerror = () => reject(request.error);
            }));
        }
    }, null);
}

export async function clearSession(session) {
    clearLastTexts(session);
    return guarded(async () => {
        await run("sessions", "readwrite", s => s.delete(session));
        for (const store of ["texts", "views", "handles"]) await deleteBySession(store, session);
        return true;
    }, false);
}

// Clears all recovery data of every window (Settings › Clear session data).
export async function clearAllSessions() {
    clearLastTexts();
    return guarded(async () => {
        for (const store of ["sessions", "texts", "views", "handles", "transfer"]) {
            await run(store, "readwrite", s => s.clear());
        }
        return true;
    }, false);
}

// Drops sessions of secondary windows that have not been used for a while.
export async function pruneStaleSessions(currentSession, maxAgeMs) {
    return guarded(async () => {
        const all = await run("sessions", "readonly", s => promisify(s.getAll()));
        const cutoff = Date.now() - maxAgeMs;
        // Never clear a session another open tab still owns, however old its data is.
        const held = new Set();
        try {
            const snapshot = await navigator.locks?.query?.();
            for (const lock of [...(snapshot?.held ?? []), ...(snapshot?.pending ?? [])]) held.add(lock.name);
        } catch {
            return true;
        }
        for (const entry of all ?? []) {
            if (held.has(`sotolabs-notepad:${entry.key}`)) continue;
            if (entry.key !== currentSession && entry.key !== "main" && (entry.updatedAt ?? 0) < cutoff) {
                await clearSession(entry.key);
            }
        }
        // File hand-offs to new windows that were never picked up (window closed while loading).
        const transfers = await run("transfer", "readonly", s => promisify(s.getAll()));
        for (const t of transfers ?? []) {
            if ((t.createdAt ?? 0) < Date.now() - 10 * 60 * 1000) await run("transfer", "readwrite", s => s.delete(t.key));
        }
        return true;
    }, false);
}

// ---- Recent files (handles only; names live in localStorage) --------------------------

export function putRecent(id, name, handle) {
    return guarded(() => run("recent", "readwrite", s => s.put({ key: id, name, handle })).then(() => true), false);
}

export function getAllRecent() {
    return guarded(() => run("recent", "readonly", s => promisify(s.getAll())), []);
}

export function getRecent(id) {
    return guarded(() => run("recent", "readonly", s => promisify(s.get(id))), null);
}

export function deleteRecent(id) {
    return guarded(() => run("recent", "readwrite", s => s.delete(id)).then(() => true), false);
}

export function clearRecent() {
    return guarded(() => run("recent", "readwrite", s => s.clear()).then(() => true), false);
}

// ---- Files handed to a new window ------------------------------------------------------

export function putTransfer(key, items) {
    return guarded(() => run("transfer", "readwrite", s => s.put({ key, items, createdAt: Date.now() })).then(() => true), false);
}

export async function takeTransfer(key) {
    return guarded(async () => {
        const entry = await run("transfer", "readonly", s => promisify(s.get(key)));
        await run("transfer", "readwrite", s => s.delete(key));
        return entry?.items ?? [];
    }, []);
}

// ---- localStorage ----------------------------------------------------------------------

export function getItem(key) {
    try {
        return localStorage.getItem(key);
    } catch {
        return null;
    }
}

export function setItem(key, value) {
    try {
        localStorage.setItem(key, value);
        return true;
    } catch {
        return false;
    }
}

export function removeItem(key) {
    try {
        localStorage.removeItem(key);
        return true;
    } catch {
        return false;
    }
}
