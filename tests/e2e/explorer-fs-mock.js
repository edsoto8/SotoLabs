// Test-only fixture support for File Explorer. It builds synthetic folder trees in the
// Origin Private File System (OPFS) and makes window.showDirectoryPicker return them, so the app
// runs against real FileSystemDirectoryHandle objects (enumeration, getFile, structured clone
// into IndexedDB) without a native picker. It never touches the real disk; fixtures are generated
// names and contents only. The native picker dialog itself is NOT covered by these tests.
//
// It also records any write-capable call made after setup (createWritable, removeEntry, move,
// getFileHandle/getDirectoryHandle with create:true) in window.__explorer.writes so tests can
// assert File Explorer stays read-only, and can simulate permission revocation.
(() => {
    const state = (window.__explorer = {
        queue: [],          // names of fixture folders the next picker calls return
        writes: [],         // write attempts made by the app (should stay empty)
        permission: "granted",
        requestResult: "granted",
        pickerCalls: [],
        armed: true,
    });

    const FileProto = window.FileSystemFileHandle?.prototype;
    const DirProto = window.FileSystemDirectoryHandle?.prototype;
    const HandleProto = window.FileSystemHandle?.prototype;
    if (!DirProto || !navigator.storage?.getDirectory) return;

    const original = {
        getFileHandle: DirProto.getFileHandle,
        getDirectoryHandle: DirProto.getDirectoryHandle,
        removeEntry: DirProto.removeEntry,
        createWritable: FileProto?.createWritable,
        move: HandleProto?.move ?? FileProto?.move,
        queryPermission: HandleProto?.queryPermission,
        requestPermission: HandleProto?.requestPermission,
    };

    const record = (what, name) => { if (state.armed) state.writes.push(`${what}:${name}`); };
    DirProto.getFileHandle = function (name, options) {
        if (options?.create) record("createFile", name);
        return original.getFileHandle.call(this, name, options);
    };
    DirProto.getDirectoryHandle = function (name, options) {
        if (options?.create) record("createDirectory", name);
        return original.getDirectoryHandle.call(this, name, options);
    };
    DirProto.removeEntry = function (name, options) {
        record("removeEntry", name);
        return original.removeEntry.call(this, name, options);
    };
    if (FileProto && original.createWritable) {
        FileProto.createWritable = function (options) {
            record("createWritable", this.name);
            return original.createWritable.call(this, options);
        };
    }
    if (HandleProto) {
        if (original.move) HandleProto.move = function (...args) {
            record("move", this.name);
            return original.move.apply(this, args);
        };
        HandleProto.queryPermission = async function (descriptor) {
            if (descriptor?.mode === "readwrite") record("queryReadWrite", this.name);
            return state.permission;
        };
        HandleProto.requestPermission = async function (descriptor) {
            if (descriptor?.mode === "readwrite") record("requestReadWrite", this.name);
            if (state.requestResult === "granted") state.permission = "granted";
            return state.requestResult;
        };
    }

    // Like a real browser, reading through a handle fails with NotAllowedError while read permission
    // isn't granted (state.permission "prompt" or "denied"). Fixture building below uses the
    // original methods and is unaffected.
    const notAllowed = () => new DOMException("The request is not allowed by the user agent or the platform in the current context.", "NotAllowedError");
    const readable = () => state.permission === "granted";
    for (const name of ["entries", "values", "keys"]) {
        const iterate = DirProto[name];
        if (!iterate) continue;
        DirProto[name] = function (...args) {
            if (readable()) return iterate.apply(this, args);
            return {
                next: () => Promise.reject(notAllowed()),
                return: async () => ({ done: true, value: undefined }),
                [Symbol.asyncIterator]() { return this; },
            };
        };
    }
    for (const [proto, name] of [[DirProto, "getFileHandle"], [DirProto, "getDirectoryHandle"], [FileProto, "getFile"]]) {
        const read = proto?.[name];
        if (!read) continue;
        proto[name] = function (...args) {
            if (!readable() && !args[1]?.create) return Promise.reject(notAllowed());
            return read.apply(this, args);
        };
    }

    async function writeFile(dir, name, content, lastModified) {
        const handle = await original.getFileHandle.call(dir, name, { create: true });
        const w = await original.createWritable.call(handle);
        await w.write(content);
        await w.close();
        return handle;
    }

    /**
     * Builds a fixture folder in OPFS. spec: { name, files: { "a/b.txt": "text" | {size} | Uint8Array } }.
     * Large synthetic files can be given as { size } (filled with a repeating pattern).
     */
    state.build = async (spec) => {
        state.armed = false;
        const root = await navigator.storage.getDirectory();
        try { await original.removeEntry.call(root, spec.name, { recursive: true }); } catch { }
        const top = await original.getDirectoryHandle.call(root, spec.name, { create: true });
        for (const [path, value] of Object.entries(spec.files ?? {})) {
            const parts = path.split("/");
            let dir = top;
            for (const part of parts.slice(0, -1)) dir = await original.getDirectoryHandle.call(dir, part, { create: true });
            const leaf = parts[parts.length - 1];
            if (leaf === "") continue; // "folder/" creates an empty folder
            let content = value;
            if (value && typeof value === "object" && !(value instanceof Uint8Array) && "size" in value) {
                content = new Uint8Array(value.size).fill(value.byte ?? 97);
            }
            await writeFile(dir, leaf, content);
        }
        state.armed = true;
        return spec.name;
    };

    /** Generates N files spread over folders, for scale tests. */
    state.buildMany = async (name, count, perFolder = 500) => {
        state.armed = false;
        const root = await navigator.storage.getDirectory();
        try { await original.removeEntry.call(root, name, { recursive: true }); } catch { }
        const top = await original.getDirectoryHandle.call(root, name, { create: true });
        let dir = null;
        for (let i = 0; i < count; i++) {
            if (i % perFolder === 0) dir = await original.getDirectoryHandle.call(top, `folder-${String(i / perFolder).padStart(3, "0")}`, { create: true });
            await writeFile(dir, `file-${String(i).padStart(6, "0")}${i % 7 === 0 ? ".cs" : i % 5 === 0 ? ".md" : ".txt"}`, `content ${i}`);
        }
        state.armed = true;
        return name;
    };

    window.showDirectoryPicker = async (options) => {
        state.pickerCalls.push(options ?? {});
        if (options?.mode && options.mode !== "read") record("pickerMode", options.mode);
        const name = state.queue.shift();
        if (!name) throw new DOMException("The user aborted a request.", "AbortError");
        const root = await navigator.storage.getDirectory();
        return await original.getDirectoryHandle.call(root, name);
    };
})();
