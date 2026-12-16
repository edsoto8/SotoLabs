// A tiny static server that behaves like GitHub Pages for a project site: files are served under
// /SotoLabs/, and unknown paths get 404.html (a copy of index.html) with status 404.
import { createServer } from 'node:http';
import { createReadStream, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const www = path.resolve(here, '../.site/wwwroot');
const prefix = '/SotoLabs/';
const port = Number(process.env.PORT || 5290);
const types = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css',
  '.json': 'application/json', '.wasm': 'application/wasm', '.png': 'image/png', '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon', '.woff2': 'font/woff2', '.webmanifest': 'application/manifest+json', '.dat': 'application/octet-stream',
};

function fileFor(urlPath) {
  const rel = decodeURIComponent(urlPath.slice(prefix.length)) || 'index.html';
  const full = path.resolve(www, rel);
  if (!full.startsWith(www)) return null;
  try {
    const stat = statSync(full);
    if (stat.isDirectory()) return fileFor(urlPath.replace(/\/?$/, '/') + 'index.html');
    return full;
  } catch { return null; }
}

createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost');
  if (url.pathname === '/SotoLabs') { res.writeHead(301, { Location: prefix }); res.end(); return; }
  const file = url.pathname.startsWith(prefix) ? fileFor(url.pathname) : null;
  const target = file ?? path.join(www, '404.html');
  res.writeHead(file ? 200 : 404, { 'Content-Type': types[path.extname(target)] || 'application/octet-stream', 'Cache-Control': 'no-cache' });
  createReadStream(target).pipe(res);
}).listen(port, () => console.log(`Serving ${www} at http://localhost:${port}${prefix}`));
