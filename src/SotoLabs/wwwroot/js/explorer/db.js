// IndexedDB storage for File Explorer ("sotolabs-explorer").
//
//   mounts  – one record per mounted location: { id, name, label, kind, addedAt, handle }.
//             Directory handles are stored by structured cloning (never JSON).
//   kv      – JSON documents written by .NET: bookmarks, workspace (tabs), history, ...
//   index   – the optional metadata index, one packed record per location (names, kinds,
//             sizes, dates). File contents are never stored.
//
// Nothing here leaves the browser. Errors are reported by name and message only, never with
// file names or contents.

const DB_NAME = "sotolabs-explorer";
const DB_VERSION = 1;

let dbPromise = null;

export function available() {
    try {
        return typeof indexedDB !== "undefined" && indexedDB !== null;
    } catch {
        return false;
    }
}

function open() {
    if (dbPromise) return dbPromise;
    dbPromise = new Promise((resolve, reject) => {
        if (!available()) {
            reject(new Error("IndexedDB is not available in this browser."));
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
            if (!db.objectStoreNames.contains("mounts")) db.createObjectStore("mounts", { keyPath: "id" });
            if (!db.objectStoreNames.contains("kv")) db.createObjectStore("kv", { keyPath: "key" });
            if (!db.objectStoreNames.contains("index")) db.createObjectStore("index", { keyPath: "rootId" });
        };
        request.onsuccess = () => {
            const db = request.result;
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

async function run(store, mode, action) {
    const db = await open();
    return new Promise((resolve, reject) => {
        const tx = db.transaction(store, mode);
        let result;
        Promise.resolve(action(tx.objectStore(store))).then(r => { result = r; }, reject);
        tx.oncomplete = () => resolve(result);
        tx.onerror = () => reject(tx.error);
        tx.onabort = () => reject(tx.error ?? new Error("Transaction aborted."));
    });
}

function warn(e) {
    console.warn("File Explorer storage:", e?.name ?? "Error", e?.message ?? "");
}

// ---- mounts --------------------------------------------------------------------------------

export async function putMount(record) {
    await run("mounts", "readwrite", s => s.put(record));
}

export async function getMounts() {
    return (await run("mounts", "readonly", s => promisify(s.getAll()))) ?? [];
}

export async function deleteMount(id) {
    await run("mounts", "readwrite", s => s.delete(id));
}

export async function updateMount(id, change) {
    await run("mounts", "readwrite", async s => {
        const record = await promisify(s.get(id));
        if (!record) return;
        change(record);
        await promisify(s.put(record));
    });
}

// ---- kv (JSON documents from .NET) ---------------------------------------------------------

export async function kvGet(key) {
    try {
        const record = await run("kv", "readonly", s => promisify(s.get(key)));
        return record?.value ?? null;
    } catch (e) {
        warn(e);
        return null;
    }
}

export async function kvSet(key, value) {
    try {
        await run("kv", "readwrite", s => s.put({ key, value }));
        return true;
    } catch (e) {
        warn(e);
        return false;
    }
}

export async function kvDelete(key) {
    try {
        await run("kv", "readwrite", s => s.delete(key));
        return true;
    } catch (e) {
        warn(e);
        return false;
    }
}

// ---- metadata index -----------------------------------------------------------------------

export async function indexPut(record) {
    try {
        await run("index", "readwrite", s => s.put(record));
        return true;
    } catch (e) {
        warn(e);
        return false;
    }
}

export async function indexGet(rootId) {
    try {
        return (await run("index", "readonly", s => promisify(s.get(rootId)))) ?? null;
    } catch (e) {
        warn(e);
        return null;
    }
}

export async function indexDelete(rootId) {
    try {
        await run("index", "readwrite", s => s.delete(rootId));
        return true;
    } catch (e) {
        warn(e);
        return false;
    }
}

/** Summary of every stored index without the packed data. */
export async function indexList() {
    try {
        const all = (await run("index", "readonly", s => promisify(s.getAll()))) ?? [];
        return all.map(r => ({ rootId: r.rootId, builtAt: r.builtAt, count: r.count, complete: !!r.complete, errors: r.errors ?? 0 }));
    } catch (e) {
        warn(e);
        return [];
    }
}

/** Deletes the whole database (Settings → Privacy → Reset application storage). */
export async function destroy() {
    try {
        const db = await open();
        db.close();
    } catch {
        // ignore
    }
    dbPromise = null;
    await new Promise(resolve => {
        const request = indexedDB.deleteDatabase(DB_NAME);
        request.onsuccess = request.onerror = request.onblocked = () => resolve();
    });
    return true;
}

// ---- localStorage (lightweight preferences) ------------------------------------------------

export function prefGet(key) {
    try {
        return localStorage.getItem(key);
    } catch {
        return null;
    }
}

export function prefSet(key, value) {
    try {
        localStorage.setItem(key, value);
        return true;
    } catch {
        return false;
    }
}

export function prefRemove(key) {
    try {
        localStorage.removeItem(key);
        return true;
    } catch {
        return false;
    }
}

/** Asks the browser to keep this origin's storage (bookmarks, handles, index) under storage pressure. */
export async function persistStorage() {
    try {
        if (!navigator.storage?.persist) return null;
        if (await navigator.storage.persisted()) return true;
        return await navigator.storage.persist();
    } catch {
        return null;
    }
}

export async function storageEstimate() {
    try {
        const e = await navigator.storage?.estimate?.();
        return e ? { usage: e.usage ?? 0, quota: e.quota ?? 0 } : null;
    } catch {
        return null;
    }
}
