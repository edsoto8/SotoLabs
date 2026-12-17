// File access for Notepad.
//
// Uses the File System Access API (Chromium browsers) to open files with writable handles so
// Save writes back to the original file. Other browsers fall back to <input type="file"> for
// opening and a download for saving. File contents are only read as bytes and handed to .NET;
// they are never rendered as HTML or executed.

import * as storage from "./storage.js";

const picked = new Map();   // token -> { handle, file }
const sources = new Map();  // document id -> { handle, file }
let sequence = 0;

// Chromium refuses file pickers in a frame whose top-level page has another origin (VS Code's
// Simple Browser, embedded previews), so there the <input> and download fallbacks are used.
function inCrossOriginFrame() {
    try {
        return window.top !== window.self && window.top.location.origin !== window.location.origin;
    } catch {
        return true;
    }
}

const hasOpenPicker = () => typeof window.showOpenFilePicker === "function" && !inCrossOriginFrame();
const hasSavePicker = () => typeof window.showSaveFilePicker === "function" && !inCrossOriginFrame();

export function capabilities() {
    return {
        openPicker: hasOpenPicker(),
        savePicker: hasSavePicker(),
        directSave: hasSavePicker() && typeof FileSystemFileHandle !== "undefined"
            && "createWritable" in FileSystemFileHandle.prototype,
    };
}

function isWritableHandle(handle) {
    return !!handle && handle.kind === "file" && typeof handle.createWritable === "function";
}

function register(handle, file) {
    const token = `f${++sequence}`;
    picked.set(token, { handle: handle ?? null, file: file ?? null });
    return describe(token);
}

function describe(token) {
    const entry = picked.get(token);
    return {
        token,
        name: entry.file?.name ?? entry.handle?.name ?? "Untitled.txt",
        size: entry.file?.size ?? 0,
        lastModified: entry.file?.lastModified ?? 0,
        hasHandle: isWritableHandle(entry.handle),
    };
}

function error(e) {
    return { ok: false, error: e?.name ?? "Error", message: e?.message ?? String(e) };
}

async function ensurePermission(handle, mode) {
    if (typeof handle.queryPermission !== "function") return true;
    const options = { mode };
    if ((await handle.queryPermission(options)) === "granted") return true;
    if (typeof handle.requestPermission !== "function") return false;
    return (await handle.requestPermission(options)) === "granted";
}

async function hasPermission(handle, mode) {
    if (typeof handle.queryPermission !== "function") return true;
    return (await handle.queryPermission({ mode })) === "granted";
}

// ---- Opening ---------------------------------------------------------------------------

export async function pickFiles() {
    if (hasOpenPicker()) {
        let handles;
        try {
            handles = await window.showOpenFilePicker({ multiple: true, id: "sotolabs-notepad" });
        } catch (e) {
            if (e?.name === "AbortError") return [];
            if (e?.name !== "SecurityError") throw e;
            handles = null; // e.g. cross-origin iframe: fall through to <input>.
        }
        if (handles) {
            const result = [];
            for (const handle of handles) {
                result.push(register(handle, await handle.getFile()));
            }
            return result;
        }
    }

    return new Promise(resolve => {
        const input = document.createElement("input");
        input.type = "file";
        input.multiple = true;
        input.style.display = "none";
        let settled = false;
        const finish = files => {
            if (settled) return;
            settled = true;
            input.remove();
            resolve(files.map(f => register(null, f)));
        };
        input.addEventListener("change", () => finish([...(input.files ?? [])]));
        input.addEventListener("cancel", () => finish([]));
        document.body.appendChild(input);
        input.click();
    });
}

export async function readBytes(token) {
    const entry = picked.get(token);
    if (!entry) throw new Error("The file is no longer available.");
    if (!entry.file && entry.handle) entry.file = await entry.handle.getFile();
    return new Uint8Array(await entry.file.arrayBuffer());
}

export function discard(token) {
    picked.delete(token);
}

// Returns the id of an open document backed by the same file, if any.
export async function findOpenDocument(token) {
    const handle = picked.get(token)?.handle;
    if (!handle?.isSameEntry) return null;
    for (const [docId, source] of sources) {
        try {
            if (source.handle && await source.handle.isSameEntry(handle)) return docId;
        } catch {
            // Ignore stale handles.
        }
    }
    return null;
}

// Binds a picked file to a document so it can be saved or re-read later.
export async function attach(token, docId, session, persist) {
    const entry = picked.get(token);
    if (!entry) return false;
    picked.delete(token);
    sources.set(docId, entry);
    if (persist && entry.handle) await storage.putHandle(session, docId, entry.handle);
    return true;
}

export function detach(docId) {
    sources.delete(docId);
}

export function hasSource(docId) {
    return sources.has(docId);
}

// Restores a file handle saved with the session (permission is requested later, on save).
export async function restoreHandle(session, docId) {
    const handle = await storage.getHandle(session, docId);
    if (!handle) return false;
    sources.set(docId, { handle, file: null });
    return true;
}

export async function persistHandles(session) {
    for (const [docId, source] of sources) {
        if (source.handle) await storage.putHandle(session, docId, source.handle);
    }
}

// Re-reads the original bytes (reload, reopen with encoding).
export async function readSource(docId) {
    const source = sources.get(docId);
    if (!source) return { ok: false, error: "NotFoundError", message: "The original file is not available." };
    try {
        let file = source.file;
        if (source.handle) {
            if (!(await ensurePermission(source.handle, "read"))) {
                return { ok: false, error: "NotAllowedError", message: "Permission to read the file was denied." };
            }
            file = await source.handle.getFile();
        }
        return { ok: true, bytes: new Uint8Array(await file.arrayBuffer()), lastModified: file.lastModified };
    } catch (e) {
        return error(e);
    }
}

// Last-modified time of the file on disk, without prompting for permission.
export async function getFileInfo(docId) {
    const source = sources.get(docId);
    if (!source?.handle) return null;
    try {
        if (!(await hasPermission(source.handle, "read"))) return null;
        const file = await source.handle.getFile();
        return { lastModified: file.lastModified, size: file.size };
    } catch (e) {
        return { lastModified: -1, size: -1, error: e?.name ?? "Error" };
    }
}

// ---- Saving ----------------------------------------------------------------------------

async function writeHandle(handle, bytes) {
    if (!(await ensurePermission(handle, "readwrite"))) {
        return { ok: false, error: "NotAllowedError", message: "Permission to save the file was denied." };
    }
    const writable = await handle.createWritable();
    try {
        await writable.write(bytes);
        await writable.close();
    } catch (e) {
        try { await writable.abort(); } catch { /* ignore */ }
        throw e;
    }
    const file = await handle.getFile();
    return { ok: true, lastModified: file.lastModified, name: handle.name };
}

// Save: writes directly to the file the document was opened from.
export async function writeSource(docId, bytes) {
    const source = sources.get(docId);
    if (!isWritableHandle(source?.handle)) return { ok: false, error: "NotSupportedError", message: "This document has no writable file." };
    try {
        return await writeHandle(source.handle, bytes);
    } catch (e) {
        return error(e);
    }
}

// Save As, step 1: let the user choose a file. Must run while the click is still "fresh".
export async function pickSaveTarget(suggestedName) {
    if (!hasSavePicker()) return null;
    try {
        const handle = await window.showSaveFilePicker({ suggestedName, id: "sotolabs-notepad" });
        return register(handle, null);
    } catch (e) {
        if (e?.name === "AbortError") return null;
        return { token: null, ...error(e) };
    }
}

// Save As, step 2: write the encoded bytes to the chosen file.
export async function writeToken(token, bytes) {
    const entry = picked.get(token);
    if (!isWritableHandle(entry?.handle)) return { ok: false, error: "NotFoundError", message: "The chosen file is no longer available." };
    try {
        return await writeHandle(entry.handle, bytes);
    } catch (e) {
        return error(e);
    }
}

// Downloads a copy. Works everywhere, but cannot overwrite an existing file.
export function download(name, bytes) {
    const blob = new Blob([bytes], { type: "application/octet-stream" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = name;
    a.rel = "noopener";
    a.style.display = "none";
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60_000);
    return true;
}

// ---- Recent files ----------------------------------------------------------------------

// Stores the document's handle for File › Recent files. Returns the entry id (reused when the
// same file is already in the list).
export async function rememberRecent(docId, name) {
    const handle = sources.get(docId)?.handle ?? null;
    if (!handle) return { id: `name:${name}`, hasHandle: false };
    const existing = await storage.getAllRecent();
    for (const entry of existing ?? []) {
        try {
            if (entry.handle && await entry.handle.isSameEntry(handle)) {
                await storage.putRecent(entry.key, name, handle);
                return { id: entry.key, hasHandle: true };
            }
        } catch {
            // Ignore stale handles.
        }
    }
    const id = `r-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`;
    await storage.putRecent(id, name, handle);
    return { id, hasHandle: true };
}

export async function openRecent(id) {
    const entry = await storage.getRecent(id);
    if (!entry?.handle) return { ok: false, error: "NotFoundError", message: "The file is no longer available." };
    try {
        if (!(await ensurePermission(entry.handle, "read"))) {
            return { ok: false, error: "NotAllowedError", message: "Permission to open the file was denied." };
        }
        const file = await entry.handle.getFile();
        return { ok: true, file: register(entry.handle, file) };
    } catch (e) {
        return error(e);
    }
}

export function forgetRecent(id) {
    return storage.deleteRecent(id);
}

export function clearRecent() {
    return storage.clearRecent();
}

// ---- New windows -----------------------------------------------------------------------

// Opens a Notepad window. Picked files (handles or File objects) are handed over through
// IndexedDB because they cannot be put in a URL.
export async function openWindow(url, tokens) {
    const key = storage.newWindowKey();
    const items = (tokens ?? []).map(t => picked.get(t)).filter(Boolean);
    if (items.length) await storage.putTransfer(key, items);
    const target = new URL(url, document.baseURI);
    target.searchParams.set("window", key);
    if (items.length) target.searchParams.set("transfer", "1");
    const opened = window.open(target.href, "_blank", "popup,width=960,height=720");
    if (!opened) {
        // Blocked popup: keep the files here (the caller opens them in tabs) and drop the stored copies.
        if (items.length) await storage.takeTransfer(key);
        return false;
    }
    tokens?.forEach(t => picked.delete(t));
    return true;
}

export async function takeTransfer(key) {
    const items = await storage.takeTransfer(key);
    return items.map(item => register(item.handle, item.file));
}

// Forgets every picked file and document source when Notepad is left.
export function reset() {
    picked.clear();
    sources.clear();
}

// ---- Drag and drop ---------------------------------------------------------------------

export function initDropTarget(element, dotnet) {
    let depth = 0;
    const hasFiles = e => [...(e.dataTransfer?.types ?? [])].includes("Files");

    const onEnter = e => {
        if (!hasFiles(e)) return;
        e.preventDefault();
        depth++;
        element.classList.add("np-dropping");
    };
    const onOver = e => {
        if (!hasFiles(e)) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = "copy";
    };
    const onLeave = e => {
        if (!hasFiles(e)) return;
        depth = Math.max(0, depth - 1);
        if (depth === 0) element.classList.remove("np-dropping");
    };
    const onDrop = async e => {
        if (!hasFiles(e)) return;
        e.preventDefault();
        depth = 0;
        element.classList.remove("np-dropping");

        // Handles must be requested synchronously, before the first await.
        const items = [...(e.dataTransfer.items ?? [])].filter(i => i.kind === "file");
        const pending = items.map(item => ({
            handle: typeof item.getAsFileSystemHandle === "function" ? item.getAsFileSystemHandle() : null,
            file: item.getAsFile(),
        }));
        const result = [];
        for (const entry of pending) {
            let handle = null;
            try {
                handle = entry.handle ? await entry.handle : null;
            } catch {
                handle = null;
            }
            if (handle && handle.kind !== "file") continue; // Folders are not supported.
            if (!entry.file && !handle) continue;
            result.push(register(handle, entry.file ?? await handle.getFile()));
        }
        if (result.length) await dotnet.invokeMethodAsync("OnFilesDropped", result);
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
