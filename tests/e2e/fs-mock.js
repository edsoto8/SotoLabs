// Test-only stand-in for the File System Access API. Files live in window.__fs.files as
// { bytes: Uint8Array, lastModified }. Pickers return the names queued in __fs.nextOpen / __fs.nextSave.
(() => {
    const fs = (window.__fs = { files: {}, nextOpen: [], nextSave: null, writes: 0, deny: false });
    class MockHandle {
        constructor(name) { this.kind = "file"; this.name = name; }
        async getFile() {
            const f = fs.files[this.name];
            if (!f) throw new DOMException("not found", "NotFoundError");
            return new File([f.bytes], this.name, { lastModified: f.lastModified });
        }
        async createWritable() {
            if (fs.deny) throw new DOMException("denied", "NotAllowedError");
            const chunks = [];
            const name = this.name;
            return {
                async write(d) { chunks.push(d instanceof Uint8Array ? d.slice() : new Uint8Array(await new Blob([d]).arrayBuffer())); },
                async close() {
                    const total = new Uint8Array(chunks.reduce((n, c) => n + c.length, 0));
                    let o = 0;
                    for (const c of chunks) { total.set(c, o); o += c.length; }
                    fs.files[name] = { bytes: total, lastModified: Math.max(Date.now(), (fs.files[name]?.lastModified ?? 0) + 1) };
                    fs.writes++;
                },
                async abort() { },
            };
        }
        async queryPermission() { return "granted"; }
        async requestPermission() { return fs.deny ? "denied" : "granted"; }
        async isSameEntry(other) { return other?.name === this.name; }
    }
    window.FileSystemFileHandle = MockHandle;
    window.showOpenFilePicker = async () => {
        const names = fs.nextOpen;
        fs.nextOpen = [];
        if (!names.length) throw new DOMException("cancelled", "AbortError");
        return names.map(n => new MockHandle(n));
    };
    window.showSaveFilePicker = async ({ suggestedName } = {}) => {
        const name = fs.nextSave ?? suggestedName;
        fs.nextSave = null;
        if (name === "__cancel__") throw new DOMException("cancelled", "AbortError");
        return new MockHandle(name);
    };
    fs.put = (name, bytes, lastModified) => { fs.files[name] = { bytes: Uint8Array.from(bytes), lastModified: lastModified ?? Date.now() - 10000 }; };
    fs.get = name => fs.files[name] ? Array.from(fs.files[name].bytes) : null;
})();
