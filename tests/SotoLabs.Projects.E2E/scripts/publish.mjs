// Publishes the SotoLabs app in Release mode and prepares it like the GitHub Pages workflow does:
// base href set to /SotoLabs/, index.html copied to 404.html for deep links.
import { execFileSync } from 'node:child_process';
import { copyFileSync, readFileSync, writeFileSync, rmSync, existsSync, writeFileSync as touch } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '../../..');
const out = path.resolve(here, '../.site');
if (existsSync(out)) rmSync(out, { recursive: true, force: true });
execFileSync('dotnet', ['publish', path.join(root, 'src/SotoLabs/SotoLabs.csproj'), '-c', 'Release', '-o', out], { stdio: 'inherit' });
const www = path.join(out, 'wwwroot');
const index = path.join(www, 'index.html');
const html = readFileSync(index, 'utf8');
if (!html.includes('<base href="/" />')) throw new Error('index.html has no <base href="/" /> to rewrite');
writeFileSync(index, html.replace('<base href="/" />', '<base href="/SotoLabs/" />'));
copyFileSync(index, path.join(www, '404.html'));
touch(path.join(www, '.nojekyll'), '');
console.log('Site ready in', www);
