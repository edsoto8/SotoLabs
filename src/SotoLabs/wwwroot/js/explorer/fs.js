// Read-only file system access for File Explorer.
//
// Directory handles from showDirectoryPicker({ mode: "read" }) stay in this module; .NET only
// ever sees a mount id and '/'-separated paths relative to that mount. Nothing in this file
// creates, writes, moves, renames or deletes anything on the user's disk: the only handle
// methods used are entries(), getDirectoryHandle(), getFileHandle(), getFile(),
// queryPermission(), requestPermission({ mode: "read" }) and isSameEntry().
//
// A second kind of mount, the "snapshot", is built from <input type="file" webkitdirectory>:
// a fixed list of File objects captured when the user selected the folder. It is not live
// access and is not persisted across page loads.
//
// Data crosses to .NET in a packed form: names joined by "\0" (no file name can contain NUL),
// kinds as a string of "d"/"f", and sizes/dates as a Float64Array viewed as bytes.

import * as db from "./db.js";

const roots = new Map();      // id -> { id, kind: "handle"|"snapshot", name, handle?, snap? }
const dirCache = new Map();   // `${id}\u0000${path}` -> FileSystemDirectoryHandle (bounded)
const listings = new Map();   // token -> { root, path, handles: (FileSystemHandle|File|null)[] }
const walks = new Map();      // id -> walk state
const urlOwners = new Map();  // owner -> string[] (object URLs)
let sequence = 0;

const MAX_DIR_CACHE = 4000;
const MAX_LISTINGS = 12;
const BINARY_SNIFF = 8192;

// ---- capabilities --------------------------------------------------------------------------

// True when the page runs inside a frame whose top-level page has another origin, as in VS
// Code's Simple Browser or other embedded previews. Chromium refuses file pickers there
// ("Cross origin sub frames aren't allowed to show a file picker"), even though
// showDirectoryPicker exists, so live folder access has to be reported as unavailable.
export function inCrossOriginFrame() {
    try {
        return window.top !== window.self && window.top.location.origin !== window.location.origin;
    } catch {
        return true; // reading a cross-origin top's location throws
    }
}

export function capabilities() {
    const input = document.createElement("input");
    const embeddedFrame = inCrossOriginFrame();
    const dirPicker = typeof window.showDirectoryPicker === "function" && !embeddedFrame;
    let clipboard = !!navigator.clipboard?.writeText;
    return {
        directoryPicker: dirPicker && window.isSecureContext,
        persistentHandles: dirPicker && db.available() && typeof FileSystemHandle !== "undefined"
            && typeof FileSystemHandle.prototype.queryPermission === "function",
        directoryInput: "webkitdirectory" in input,
        dragAndDropHandles: typeof DataTransferItem !== "undefined" && "getAsFileSystemHandle" in DataTransferItem.prototype,
        clipboard,
        indexedDb: db.available(),
        secureContext: !!window.isSecureContext,
        pdfViewer: navigator.pdfViewerEnabled === true,
        pdfViewerKnown: typeof navigator.pdfViewerEnabled === "boolean",
        fullscreen: !!document.documentElement.requestFullscreen,
        keyboardLock: !!navigator.keyboard?.lock,
        highlightApi: typeof CSS !== "undefined" && !!CSS.highlights && typeof Highlight === "function",
        storageEstimate: !!navigator.storage?.estimate,
        persistentStorage: !!navigator.storage?.persist,
        embeddedFrame,
        isMac: /Mac|iPhone|iPad|iPod/.test(navigator.platform || navigator.userAgent || ""),
        userAgent: navigator.userAgent,
    };
}

// ---- errors --------------------------------------------------------------------------------

function errorKind(e) {
    switch (e?.name) {
        case "NotFoundError": return "NotFound";
        case "NotAllowedError":
        case "SecurityError": return "PermissionDenied";
        case "TypeMismatchError": return "NotADirectory";
        case "InvalidStateError":
        case "NotReadableError": return "Unavailable";
        case "AbortError": return "Cancelled";
        default: return "Other";
    }
}

function failure(e) {
    return { ok: false, error: errorKind(e), message: e?.message ?? String(e) };
}

// ---- mounts --------------------------------------------------------------------------------

function newId(prefix) {
    const rand = crypto?.getRandomValues ? Array.from(crypto.getRandomValues(new Uint8Array(6)), b => b.toString(16).padStart(2, "0")).join("") : Math.random().toString(16).slice(2, 14);
    return `${prefix}${rand}`;
}

function info(root, permission) {
    return {
        id: root.id,
        name: root.name,
        kind: root.kind === "snapshot" ? "Snapshot" : "Handle",
        permission,
        addedAt: root.addedAt ?? 0,
        files: root.snap?.files.size ?? 0,
        label: root.label ?? null,
    };
}

async function permissionOf(handle) {
    if (typeof handle.queryPermission !== "function") return "granted";
    try {
        return await handle.queryPermission({ mode: "read" });
    } catch {
        return "prompt";
    }
}

async function findSameMount(handle) {
    for (const root of roots.values()) {
        if (root.kind !== "handle" || !root.handle?.isSameEntry) continue;
        try {
            if (await root.handle.isSameEntry(handle)) return root;
        } catch {
            // ignore
        }
    }
    return null;
}

async function addHandleMount(handle) {
    const existing = await findSameMount(handle);
    if (existing) return { status: "ok", existing: true, mount: info(existing, await permissionOf(existing.handle)) };
    const root = { id: newId("h"), kind: "handle", name: handle.name, handle, addedAt: Date.now(), label: null };
    roots.set(root.id, root);
    let persisted = true;
    try {
        await db.putMount({ id: root.id, name: root.name, label: null, kind: "handle", addedAt: root.addedAt, handle });
    } catch (e) {
        persisted = false;
        console.warn("File Explorer: could not store the folder handle:", e?.name ?? "Error");
    }
    return { status: "ok", existing: false, persisted, mount: info(root, await permissionOf(handle)) };
}

/** Asks the user for a directory with read-only access. */
export async function pickDirectory() {
    if (typeof window.showDirectoryPicker !== "function" || inCrossOriginFrame()) return { status: "unsupported" };
    let handle;
    try {
        handle = await window.showDirectoryPicker({ id: "sotoexplorer", mode: "read" });
    } catch (e) {
        if (e?.name === "AbortError") return { status: "cancelled" };
        return { status: "error", error: errorKind(e), message: e?.message ?? String(e) };
    }
    return addHandleMount(handle);
}

/** Fallback: a snapshot of files from <input webkitdirectory>. */
export function pickSnapshot() {
    return new Promise(resolve => {
        const input = document.createElement("input");
        input.type = "file";
        input.webkitdirectory = true;
        input.multiple = true;
        input.style.display = "none";
        let settled = false;
        const finish = result => {
            if (settled) return;
            settled = true;
            input.remove();
            resolve(result);
        };
        input.addEventListener("change", () => {
            const files = [...(input.files ?? [])];
            if (!files.length) {
                finish({ status: "cancelled" });
                return;
            }
            finish(addSnapshot(files));
        });
        input.addEventListener("cancel", () => finish({ status: "cancelled" }));
        document.body.appendChild(input);
        input.click();
    });
}

function addSnapshot(files) {
    const snap = { dirs: new Map(), files: new Map() };
    const dirOf = path => {
        let d = snap.dirs.get(path);
        if (!d) {
            d = { dirs: new Set(), files: new Set() };
            snap.dirs.set(path, d);
        }
        return d;
    };
    let rootName = "Selected folder";
    dirOf("");
    for (const file of files) {
        const rel = (file.webkitRelativePath || file.name).split("/").filter(s => s && s !== "." && s !== "..");
        if (rel.length > 1) {
            rootName = rel[0];
            rel.shift();
        }
        let parent = "";
        for (let i = 0; i < rel.length - 1; i++) {
            const child = parent ? `${parent}/${rel[i]}` : rel[i];
            dirOf(parent).dirs.add(rel[i]);
            dirOf(child);
            parent = child;
        }
        const name = rel[rel.length - 1];
        dirOf(parent).files.add(name);
        snap.files.set(parent ? `${parent}/${name}` : name, file);
    }
    const root = { id: newId("s"), kind: "snapshot", name: rootName, snap, addedAt: Date.now(), label: null };
    roots.set(root.id, root);
    return { status: "ok", existing: false, persisted: false, mount: info(root, "granted") };
}

/** Loads stored mounts (handles) and reports their permission state without prompting. */
export async function restoreMounts() {
    let records = [];
    try {
        records = await db.getMounts();
    } catch (e) {
        return { ok: false, message: `${e?.name ?? "Error"}: ${e?.message ?? ""}`, mounts: [...roots.values()].map(r => info(r, "granted")) };
    }
    const result = [];
    for (const record of records) {
        if (!record?.handle) continue;
        let root = roots.get(record.id);
        if (!root) {
            root = { id: record.id, kind: "handle", name: record.name ?? record.handle.name, handle: record.handle, addedAt: record.addedAt ?? 0, label: record.label ?? null };
            roots.set(root.id, root);
        }
        result.push(info(root, await permissionOf(root.handle)));
    }
    for (const root of roots.values()) {
        if (root.kind === "snapshot") result.push(info(root, "granted"));
    }
    return { ok: true, mounts: result };
}

/** Must run during a user gesture (click or key press). */
export async function requestPermission(id) {
    const root = roots.get(id);
    if (!root) return "unavailable";
    if (root.kind === "snapshot") return "granted";
    try {
        if (typeof root.handle.requestPermission !== "function") return "granted";
        return await root.handle.requestPermission({ mode: "read" });
    } catch (e) {
        return e?.name === "NotFoundError" ? "unavailable" : "denied";
    }
}

/** Verifies a mount is readable: "connected", "needsPermission", "denied" or "unavailable". */
export async function checkMount(id) {
    const root = roots.get(id);
    if (!root) return "unavailable";
    if (root.kind === "snapshot") return "connected";
    const permission = await permissionOf(root.handle);
    if (permission === "prompt") return "needsPermission";
    if (permission === "denied") return "denied";
    try {
        const iterator = root.handle.entries();
        await iterator.next();
        await iterator.return?.();
        return "connected";
    } catch (e) {
        const kind = errorKind(e);
        if (kind === "PermissionDenied") return "needsPermission";
        return "unavailable";
    }
}

export async function removeMount(id) {
    roots.delete(id);
    clearCaches(id);
    try {
        await db.deleteMount(id);
    } catch {
        // already gone
    }
    return true;
}

export async function setLabel(id, label) {
    const root = roots.get(id);
    if (root) root.label = label || null;
    try {
        await db.updateMount(id, r => { r.label = label || null; });
    } catch {
        // snapshot or storage unavailable
    }
}

/** Replaces a mount's handle with a newly picked folder (repairing a moved or deleted location). */
export async function relocate(id) {
    const root = roots.get(id);
    if (!root || root.kind !== "handle" || typeof window.showDirectoryPicker !== "function" || inCrossOriginFrame()) return { status: "unsupported" };
    let handle;
    try {
        handle = await window.showDirectoryPicker({ id: "sotoexplorer", mode: "read" });
    } catch (e) {
        if (e?.name === "AbortError") return { status: "cancelled" };
        return { status: "error", error: errorKind(e), message: e?.message ?? String(e) };
    }
    root.handle = handle;
    root.name = handle.name;
    clearCaches(id);
    try {
        await db.updateMount(id, r => { r.handle = handle; r.name = handle.name; });
    } catch {
        // keep in memory only
    }
    return { status: "ok", existing: false, mount: info(root, await permissionOf(handle)) };
}

function clearCaches(id) {
    const prefix = `${id}\u0000`;
    for (const key of [...dirCache.keys()]) if (key.startsWith(prefix)) dirCache.delete(key);
    for (const [token, l] of [...listings]) if (l.root.id === id) listings.delete(token);
}

/** Forgets cached directory handles (Refresh). */
export function invalidate(id, path) {
    if (!id) {
        dirCache.clear();
        return;
    }
    const prefix = `${id}\u0000${path ?? ""}`;
    for (const key of [...dirCache.keys()]) if (key.startsWith(prefix)) dirCache.delete(key);
}

// ---- drag and drop -------------------------------------------------------------------------

/** Dropping folders on the workspace mounts them (Chromium: getAsFileSystemHandle). */
export function initDropTarget(element, dotnet) {
    let depth = 0;
    const hasFiles = e => [...(e.dataTransfer?.types ?? [])].includes("Files");
    const onEnter = e => {
        if (!hasFiles(e)) return;
        e.preventDefault();
        if (depth++ === 0) element.classList.add("sx-dropping");
    };
    const onOver = e => {
        if (!hasFiles(e)) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = "link";
    };
    const onLeave = e => {
        if (!hasFiles(e)) return;
        if (--depth <= 0) {
            depth = 0;
            element.classList.remove("sx-dropping");
        }
    };
    const onDrop = async e => {
        if (!hasFiles(e)) return;
        e.preventDefault();
        depth = 0;
        element.classList.remove("sx-dropping");
        const items = [...(e.dataTransfer.items ?? [])].filter(i => i.kind === "file");
        const results = [];
        let unsupported = 0;
        const pending = items.map(i => typeof i.getAsFileSystemHandle === "function" ? i.getAsFileSystemHandle() : null);
        for (const p of pending) {
            if (!p) {
                unsupported++;
                continue;
            }
            try {
                const handle = await p;
                if (handle?.kind === "directory") results.push(await addHandleMount(handle));
                else unsupported++;
            } catch {
                unsupported++;
            }
        }
        dotnet.invokeMethodAsync("OnMountsDropped", results.map(r => r.mount), unsupported);
    };
    element.addEventListener("dragenter", onEnter);
    element.addEventListener("dragover", onOver);
    element.addEventListener("dragleave", onLeave);
    element.addEventListener("drop", onDrop);
    return {
        dispose() {
            element.removeEventListener("dragenter", onEnter);
            element.removeEventListener("dragover", onOver);
            element.removeEventListener("dragleave", onLeave);
            element.removeEventListener("drop", onDrop);
        },
    };
}

// ---- path resolution -----------------------------------------------------------------------

function segmentsOf(path) {
    if (!path) return [];
    const segments = path.split("/");
    for (const s of segments) {
        // Defence in depth: .NET normalizes paths, and handles cannot reach outside their root anyway.
        if (!s || s === "." || s === ".." || s.includes("\\") || s.includes("\u0000")) {
            const e = new Error("Invalid path.");
            e.name = "NotFoundError";
            throw e;
        }
    }
    return segments;
}

function rootOf(id) {
    const root = roots.get(id);
    if (!root) {
        const e = new Error("This location is not mounted.");
        e.name = "InvalidStateError";
        throw e;
    }
    return root;
}

async function resolveDir(root, path) {
    if (!path) return root.handle;
    const key = `${root.id}\u0000${path}`;
    const cached = dirCache.get(key);
    if (cached) return cached;
    const segments = segmentsOf(path);
    // Start from the deepest cached ancestor.
    let start = 0;
    let dir = root.handle;
    for (let i = segments.length - 1; i > 0; i--) {
        const ancestor = dirCache.get(`${root.id}\u0000${segments.slice(0, i).join("/")}`);
        if (ancestor) {
            dir = ancestor;
            start = i;
            break;
        }
    }
    for (let i = start; i < segments.length; i++) {
        dir = await dir.getDirectoryHandle(segments[i]);
        remember(`${root.id}\u0000${segments.slice(0, i + 1).join("/")}`, dir);
    }
    return dir;
}

function remember(key, handle) {
    if (dirCache.size >= MAX_DIR_CACHE) dirCache.delete(dirCache.keys().next().value);
    dirCache.set(key, handle);
}

function splitPath(path) {
    const i = path.lastIndexOf("/");
    return i < 0 ? ["", path] : [path.slice(0, i), path.slice(i + 1)];
}

/** Resolves a file path to a File object. */
async function fileAt(root, path) {
    if (root.kind === "snapshot") {
        segmentsOf(path);
        const file = root.snap.files.get(path);
        if (!file) {
            const e = new Error("The file is no longer in the snapshot.");
            e.name = "NotFoundError";
            throw e;
        }
        return file;
    }
    const [parent, name] = splitPath(path);
    segmentsOf(name);
    const dir = await resolveDir(root, parent);
    const handle = await dir.getFileHandle(name);
    return handle.getFile();
}

// ---- listing -------------------------------------------------------------------------------

function pack(names, kinds) {
    return { names: names.join("\u0000"), kinds: kinds.join("") };
}

async function readDirectory(root, path) {
    const names = [];
    const kinds = [];
    const handles = [];
    if (root.kind === "snapshot") {
        segmentsOf(path);
        const dir = root.snap.dirs.get(path);
        if (!dir) {
            const e = new Error("The folder is not in the snapshot.");
            e.name = root.snap.files.has(path) ? "TypeMismatchError" : "NotFoundError";
            throw e;
        }
        for (const name of dir.dirs) {
            names.push(name);
            kinds.push("d");
            handles.push(null);
        }
        for (const name of dir.files) {
            names.push(name);
            kinds.push("f");
            handles.push(root.snap.files.get(path ? `${path}/${name}` : name) ?? null);
        }
        return { names, kinds, handles };
    }
    const dir = await resolveDir(root, path);
    for await (const [name, handle] of dir.entries()) {
        names.push(name);
        if (handle.kind === "directory") {
            kinds.push("d");
            remember(`${root.id}\u0000${path ? `${path}/${name}` : name}`, handle);
        } else {
            kinds.push("f");
        }
        handles.push(handle);
    }
    return { names, kinds, handles };
}

export async function list(id, path) {
    try {
        const root = rootOf(id);
        const { names, kinds, handles } = await readDirectory(root, path);
        const token = `l${++sequence}`;
        listings.set(token, { root, path, handles, kinds });
        while (listings.size > MAX_LISTINGS) listings.delete(listings.keys().next().value);
        return { ok: true, token, ...pack(names, kinds) };
    } catch (e) {
        return failure(e);
    }
}

/** Sizes and dates for entries [start, start+count) of a listing: Float64 pairs (NaN = unknown). */
export async function statListing(token, start, count) {
    const listing = listings.get(token);
    if (!listing) return null;
    const end = Math.min(listing.handles.length, start + count);
    const meta = new Float64Array(Math.max(0, end - start) * 2).fill(NaN);
    const jobs = [];
    for (let i = start; i < end; i++) {
        if (listing.kinds[i] !== "f") continue;
        const h = listing.handles[i];
        const slot = (i - start) * 2;
        jobs.push(async () => {
            try {
                const file = h instanceof File ? h : await h.getFile();
                meta[slot] = file.size;
                meta[slot + 1] = file.lastModified;
            } catch {
                meta[slot] = -1; // error marker
            }
        });
    }
    await runLimited(jobs, 32);
    return new Uint8Array(meta.buffer);
}

export function releaseListing(token) {
    listings.delete(token);
}

async function runLimited(jobs, limit) {
    let next = 0;
    const worker = async () => {
        while (next < jobs.length) await jobs[next++]();
    };
    await Promise.all(Array.from({ length: Math.min(limit, jobs.length) }, worker));
}

export async function stat(id, path) {
    try {
        const root = rootOf(id);
        if (!path) return { ok: true, kind: "d", name: root.name };
        const [parent, name] = splitPath(path);
        if (root.kind === "snapshot") {
            if (root.snap.dirs.has(path)) return { ok: true, kind: "d", name };
            const file = await fileAt(root, path);
            return { ok: true, kind: "f", name, size: file.size, modified: file.lastModified };
        }
        const dir = await resolveDir(root, parent);
        try {
            const fh = await dir.getFileHandle(name);
            const file = await fh.getFile();
            return { ok: true, kind: "f", name, size: file.size, modified: file.lastModified };
        } catch (e) {
            if (e?.name !== "TypeMismatchError") throw e;
            await resolveDir(root, path);
            return { ok: true, kind: "d", name };
        }
    } catch (e) {
        return failure(e);
    }
}

// ---- recursive walk ------------------------------------------------------------------------
//
// Breadth-first with a bounded number of directories read at once. Workers pause while the
// buffer is full, so a slow consumer (.NET) applies back-pressure instead of the walk
// buffering an entire drive in memory.

export function walkStart(id, path, options) {
    const walkId = `w${++sequence}`;
    const state = {
        id: walkId,
        queue: [path ?? ""],
        active: 0,
        names: [], kinds: [], meta: [],
        dirs: 0, errors: 0, errorPaths: [], excluded: 0, emptyDirs: [],
        total: 0,
        done: false, cancelled: false, truncated: false,
        waiters: [], // consumer waiting for data
        resume: [],  // producers waiting for space
        options: {
            exclusions: new Set((options?.exclusions ?? []).map(s => s.toLowerCase())),
            meta: options?.includeMetadata !== false,
            batch: Math.max(50, options?.batchSize ?? 2000),
            concurrency: Math.max(1, Math.min(16, options?.concurrency ?? 6)),
            max: options?.maxEntries ?? 0,
        },
    };
    try {
        state.root = rootOf(id);
    } catch (e) {
        state.done = true;
        state.errors = 1;
        state.errorPaths.push(path ?? "");
    }
    walks.set(walkId, state);
    if (!state.done) pump(state);
    return walkId;
}

function notify(state) {
    const waiters = state.waiters.splice(0);
    waiters.forEach(w => w());
}

function pump(state) {
    while (!state.cancelled && !state.truncated && state.active < state.options.concurrency && state.queue.length) {
        const dir = state.queue.shift();
        state.active++;
        visit(state, dir).finally(() => {
            state.active--;
            pump(state);
            notify(state);
        });
    }
    if (state.active === 0 && (!state.queue.length || state.truncated || state.cancelled)) {
        state.done = true;
        notify(state);
    }
}

async function waitForSpace(state) {
    while (!state.cancelled && state.names.length >= state.options.batch * 3) {
        await new Promise(resolve => state.resume.push(resolve));
    }
}

async function visit(state, path) {
    let listing;
    try {
        listing = await readDirectory(state.root, path);
    } catch {
        state.errors++;
        if (state.errorPaths.length < 50) state.errorPaths.push(path);
        return;
    }
    state.dirs++;
    if (!listing.names.length) state.emptyDirs.push(path);
    const prefix = path ? `${path}/` : "";
    let count = listing.names.length;
    if (state.options.max && state.total + count > state.options.max) {
        count = Math.max(0, state.options.max - state.total);
        state.truncated = true;
    }
    // Metadata for this directory is completed before any of its entries are published, so a
    // batch handed to .NET never contains half-loaded entries.
    const meta = new Float64Array(count * 2).fill(NaN);
    const fileJobs = [];
    for (let i = 0; i < count; i++) {
        if (listing.kinds[i] === "d") {
            if (state.options.exclusions.has(listing.names[i].toLowerCase())) state.excluded++;
            else if (!state.truncated) state.queue.push(prefix + listing.names[i]);
        } else if (state.options.meta) {
            const h = listing.handles[i];
            fileJobs.push(async () => {
                try {
                    const file = h instanceof File ? h : await h.getFile();
                    meta[i * 2] = file.size;
                    meta[i * 2 + 1] = file.lastModified;
                } catch {
                    meta[i * 2] = -1;
                }
            });
        }
    }
    if (fileJobs.length) await runLimited(fileJobs, 16);
    if (state.cancelled) return;
    for (let i = 0; i < count; i++) {
        state.names.push(prefix + listing.names[i]);
        state.kinds.push(listing.kinds[i]);
        state.meta.push(meta[i * 2], meta[i * 2 + 1]);
    }
    state.total += count;
    notify(state);
    await waitForSpace(state);
}

/** Next batch of a walk; resolves when a full batch is ready or the walk ends. */
export async function walkNext(walkId) {
    const state = walks.get(walkId);
    if (!state) return { names: "", kinds: "", meta: new Uint8Array(0), dirs: 0, errors: 0, errorPaths: [], excluded: 0, emptyDirs: [], done: true, truncated: false };
    while (!state.done && !state.cancelled && state.names.length < state.options.batch) {
        await new Promise(resolve => state.waiters.push(resolve));
    }
    const take = Math.min(state.names.length, state.options.batch);
    const names = state.names.splice(0, take);
    const kinds = state.kinds.splice(0, take);
    const meta = Float64Array.from(state.meta.splice(0, take * 2));
    const result = {
        names: names.join("\u0000"),
        kinds: kinds.join(""),
        meta: new Uint8Array(meta.buffer),
        dirs: state.dirs,
        errors: state.errors,
        errorPaths: state.errorPaths.splice(0),
        excluded: state.excluded,
        emptyDirs: state.emptyDirs.splice(0),
        done: (state.done || state.cancelled) && state.names.length === 0,
        truncated: state.truncated,
    };
    const resume = state.resume.splice(0);
    resume.forEach(r => r());
    if (result.done) walks.delete(walkId);
    return result;
}

export function walkCancel(walkId) {
    const state = walks.get(walkId);
    if (!state) return;
    state.cancelled = true;
    state.queue.length = 0;
    notify(state);
    state.resume.splice(0).forEach(r => r());
    walks.delete(walkId);
}

// ---- reading -------------------------------------------------------------------------------

function looksBinary(bytes) {
    // UTF-16 text legitimately contains NULs; BOMs mark it.
    if (bytes.length >= 2 && ((bytes[0] === 0xff && bytes[1] === 0xfe) || (bytes[0] === 0xfe && bytes[1] === 0xff))) return false;
    const n = Math.min(bytes.length, BINARY_SNIFF);
    for (let i = 0; i < n; i++) if (bytes[i] === 0) return true;
    return false;
}

function decode(bytes) {
    if (bytes.length >= 2 && bytes[0] === 0xff && bytes[1] === 0xfe) return { text: new TextDecoder("utf-16le").decode(bytes.subarray(2)), encoding: "UTF-16 LE" };
    if (bytes.length >= 2 && bytes[0] === 0xfe && bytes[1] === 0xff) return { text: new TextDecoder("utf-16be").decode(bytes.subarray(2)), encoding: "UTF-16 BE" };
    const bom = bytes.length >= 3 && bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf;
    // ignoreBOM: false strips the BOM; invalid sequences become U+FFFD rather than throwing.
    return { text: new TextDecoder("utf-8").decode(bytes), encoding: bom ? "UTF-8 with BOM" : "UTF-8" };
}

async function readTextFile(root, path, maxBytes) {
    const file = await fileAt(root, path);
    const limit = Math.max(0, maxBytes ?? 0);
    const truncated = file.size > limit;
    const bytes = new Uint8Array(await file.slice(0, limit).arrayBuffer());
    if (looksBinary(bytes)) return { ok: true, binary: true, text: "", size: file.size, modified: file.lastModified, truncated };
    let { text, encoding } = decode(bytes);
    // A cut in the middle of a multi-byte character decodes to U+FFFD; drop it.
    if (truncated && text.endsWith("\uFFFD")) text = text.slice(0, -1);
    return { ok: true, binary: false, text, encoding, size: file.size, modified: file.lastModified, truncated };
}

export async function readText(id, path, maxBytes) {
    try {
        return await readTextFile(rootOf(id), path, maxBytes);
    } catch (e) {
        return failure(e);
    }
}

export async function readTextBatch(id, paths, maxBytes) {
    let root;
    try {
        root = rootOf(id);
    } catch (e) {
        return paths.map(() => failure(e));
    }
    const results = new Array(paths.length);
    await runLimited(paths.map((p, i) => async () => {
        try {
            results[i] = await readTextFile(root, p, maxBytes);
        } catch (e) {
            results[i] = failure(e);
        }
    }), 8);
    return results;
}

// ---- object URLs (previews and downloads) --------------------------------------------------

// Only these types are ever given to the browser for rendering; anything else is served as
// application/octet-stream so an HTML or script file can never be rendered as active content.
const PREVIEW_TYPES = {
    png: "image/png", jpg: "image/jpeg", jpeg: "image/jpeg", gif: "image/gif", webp: "image/webp", bmp: "image/bmp",
    ico: "image/x-icon", avif: "image/avif", svg: "image/svg+xml",
    pdf: "application/pdf",
    mp3: "audio/mpeg", wav: "audio/wav", ogg: "audio/ogg", oga: "audio/ogg", m4a: "audio/mp4", aac: "audio/aac", flac: "audio/flac", opus: "audio/ogg", weba: "audio/webm",
    mp4: "video/mp4", webm: "video/webm", ogv: "video/ogg", mov: "video/quicktime", m4v: "video/mp4",
};

function extensionOf(path) {
    const name = path.slice(path.lastIndexOf("/") + 1);
    const dot = name.lastIndexOf(".");
    return dot <= 0 ? "" : name.slice(dot + 1).toLowerCase();
}

export async function objectUrl(id, path, owner) {
    try {
        const file = await fileAt(rootOf(id), path);
        const type = PREVIEW_TYPES[extensionOf(path)] ?? "application/octet-stream";
        const blob = file.type === type ? file : new Blob([file], { type });
        const url = URL.createObjectURL(blob);
        const list = urlOwners.get(owner) ?? [];
        list.push(url);
        urlOwners.set(owner, list);
        return { ok: true, url, mimeType: type, size: file.size, modified: file.lastModified };
    } catch (e) {
        return failure(e);
    }
}

export function releaseUrls(owner) {
    const list = urlOwners.get(owner);
    if (!list) return;
    list.forEach(u => URL.revokeObjectURL(u));
    urlOwners.delete(owner);
}

export async function download(id, path) {
    try {
        const file = await fileAt(rootOf(id), path);
        const url = URL.createObjectURL(new Blob([file], { type: "application/octet-stream" }));
        const a = document.createElement("a");
        a.href = url;
        a.download = file.name || path.slice(path.lastIndexOf("/") + 1);
        a.rel = "noopener";
        a.style.display = "none";
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 60_000);
        return true;
    } catch {
        return false;
    }
}

/** Hands a file to Notepad as a copy: a File object without a handle, so Notepad can never write back. */
export async function fileForTransfer(id, path) {
    const file = await fileAt(rootOf(id), path);
    return new File([file], file.name, { type: "text/plain", lastModified: file.lastModified });
}

// ---- reset ---------------------------------------------------------------------------------

export function dispose() {
    for (const w of walks.keys()) walkCancel(w);
    for (const owner of [...urlOwners.keys()]) releaseUrls(owner);
    listings.clear();
}

/** Forgets every in-memory root, including snapshots (used by "Reset application storage"). */
export function forgetAll() {
    dispose();
    roots.clear();
    dirCache.clear();
}
