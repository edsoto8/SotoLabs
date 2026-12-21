// Minimal static server that mimics GitHub Pages for a project site: files are served under
// /<base>/ and unknown paths get 404.html (a copy of index.html), so deep links like
// /SotoLabs/notepad load the Blazor app exactly as they do in production.
const http = require("http");
const fs = require("fs");
const path = require("path");

const TYPES = {
    ".html": "text/html; charset=utf-8", ".js": "text/javascript", ".mjs": "text/javascript", ".css": "text/css",
    ".json": "application/json", ".wasm": "application/wasm", ".png": "image/png", ".ico": "image/x-icon",
    ".svg": "image/svg+xml", ".dat": "application/octet-stream", ".map": "application/json", ".txt": "text/plain",
    ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".gif": "image/gif", ".webp": "image/webp",
};

/**
 * overlays: { "blog-data/": "/tmp/fixture-out" } serves that URL prefix from another folder instead of the
 * published site (the blog tests use it to serve fixture posts with the real app).
 */
function startServer(root, base, port = 0, overlays = {}) {
    const server = http.createServer((req, res) => {
        const url = new URL(req.url, "http://localhost");
        let pathname = decodeURIComponent(url.pathname);
        if (!pathname.startsWith(base)) {
            res.writeHead(404).end("not found");
            return;
        }
        const relative = pathname.slice(base.length);
        const overlay = Object.keys(overlays).find(prefix => relative.startsWith(prefix));
        const servedRoot = overlay ? path.resolve(overlays[overlay]) : root;
        let file = path.join(servedRoot, overlay ? relative.slice(overlay.length) : relative);
        if (!file.startsWith(servedRoot)) {
            res.writeHead(403).end();
            return;
        }
        if (fs.existsSync(file) && fs.statSync(file).isDirectory()) file = path.join(file, "index.html");
        let status = 200;
        if (!fs.existsSync(file)) {
            file = path.join(root, "404.html");
            status = 404;
        }
        res.writeHead(status, { "Content-Type": TYPES[path.extname(file)] ?? "application/octet-stream", "Cache-Control": "no-store" });
        fs.createReadStream(file).pipe(res);
    });
    return new Promise(resolve => server.listen(port, "127.0.0.1", () => resolve({ server, url: `http://127.0.0.1:${server.address().port}${base}` })));
}

module.exports = { startServer };

if (require.main === module) {
    const [root, base = "/SotoLabs/", port = "5300"] = process.argv.slice(2);
    startServer(path.resolve(root), base, Number(port)).then(({ url }) => console.log(`Serving ${root} at ${url}`));
}
