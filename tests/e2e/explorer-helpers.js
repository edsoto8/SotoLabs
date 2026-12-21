// Shared helpers for the File Explorer browser tests (explorer-*.test.js).
//
// The native directory picker and the browser's permission prompts are NOT exercised: the
// explorer-fs-mock.js init script replaces window.showDirectoryPicker with one that returns
// generated fixture folders in the Origin Private File System, and fakes queryPermission /
// requestPermission. Everything after the picker (enumeration, file reads, handle persistence in
// IndexedDB, the app's UI) is the real code path.
const path = require("path");
const assert = require("node:assert/strict");
const { setup } = require("./helpers");

const APP_READY = ".sx-app .sx-welcome, .sx-app .sx-list, .sx-app .sx-columns";

/**
 * Opens /explorer in a fresh browser context (fresh IndexedDB, localStorage and OPFS).
 * options.fsa: false removes window.showDirectoryPicker instead of installing the mock.
 * options.init: extra init script (function or { path }), added after the mock.
 */
async function openExplorer(options = {}) {
    const { url, browser } = await setup();
    const context = await browser.newContext({
        viewport: options.viewport ?? { width: 1300, height: 820 },
        acceptDownloads: true,
        ...(options.contextOptions ?? {}),
    });
    if (options.fsa === false) {
        await context.addInitScript(() => { delete window.showDirectoryPicker; });
    } else {
        await context.addInitScript({ path: path.join(__dirname, "explorer-fs-mock.js") });
    }
    if (options.init) await context.addInitScript(options.init);
    const page = await context.newPage();
    const errors = trackErrors(page);
    await page.goto(url + (options.path ?? "explorer"));
    await waitReady(page);
    return { page, context, errors, url };
}

/** Collects page errors and console errors, ignoring the expected 404 GitHub Pages returns for deep links. */
function trackErrors(page) {
    const errors = [];
    page.on("crash", () => console.error(`[e2e] page crashed: ${page.url()}`));
    page.on("pageerror", e => errors.push("pageerror: " + e.message));
    page.on("console", m => {
        if (m.type() !== "error") return;
        const loc = new URL(m.location().url || "http://x/");
        if (/status of 404/.test(m.text()) && !/\.[a-z0-9]+$/i.test(loc.pathname)) return;
        errors.push(m.text());
    });
    return errors;
}

async function waitReady(page) {
    await page.waitForSelector(APP_READY, { timeout: 60_000 });
}

/** Reloads in the same context (IndexedDB, localStorage and OPFS survive) and waits for the app. */
async function reload(page) {
    await page.reload();
    await waitReady(page);
}

/**
 * Builds a fixture folder in OPFS. files: { "a/b.txt": "text", "big.bin": { size, byte }, "img.png": Buffer, "empty/": "" }.
 * Buffers / Uint8Arrays are passed as byte arrays.
 */
async function build(page, name, files) {
    const spec = {};
    for (const [k, v] of Object.entries(files)) spec[k] = v instanceof Uint8Array ? { __bytes: Array.from(v) } : v;
    await page.evaluate(async ([n, f]) => {
        for (const k of Object.keys(f)) if (f[k] && f[k].__bytes) f[k] = new Uint8Array(f[k].__bytes);
        await window.__explorer.build({ name: n, files: f });
    }, [name, spec]);
}

/** Lists the names in an OPFS fixture folder (recursively), straight from storage, not through the app. */
async function opfsTree(page, name) {
    return page.evaluate(async n => {
        const out = [];
        const walk = async (dir, prefix) => {
            for await (const [k, h] of dir.entries()) {
                if (h.kind === "directory") {
                    out.push(prefix + k + "/");
                    await walk(h, prefix + k + "/");
                } else {
                    const f = await h.getFile();
                    out.push(`${prefix}${k}:${f.size}`);
                }
            }
        };
        const root = await navigator.storage.getDirectory();
        await walk(await root.getDirectoryHandle(n), "");
        return out.sort();
    }, name);
}

/** Adds a location through the mocked picker (Ctrl+O) and waits until its root is listed. */
async function addLocation(page, name, { waitIndex = true } = {}) {
    await page.evaluate(n => window.__explorer.queue.push(n), name);
    await page.keyboard.press("Control+o");
    await waitCrumbs(page, [name]);
    await waitListed(page);
    if (waitIndex) await page.locator(".sx-toast", { hasText: `in “${name}”` }).filter({ hasText: "Indexed" }).first().waitFor({ timeout: 30_000 });
}

const activePane = page => page.locator(".sx-pane.sx-pane-active");
const rowsLocator = page => activePane(page).locator(".sx-list .sx-row, .sx-list .sx-tile");

/** Names shown in the active pane (details/list/grid views). */
async function rows(page) {
    return activePane(page).locator(".sx-list [role=option] .sx-name, .sx-list .sx-tile-name").allInnerTexts();
}

/** Name of the row under the keyboard cursor in the active pane. */
async function cursor(page) {
    const c = activePane(page).locator(".sx-list .sx-cursor").first();
    if (await c.count() === 0) return null;
    return (await c.locator(".sx-name, .sx-tile-name").first().innerText()).trim();
}

async function waitCursor(page, name) {
    await page.waitForFunction(n => {
        const el = document.querySelector(".sx-pane.sx-pane-active .sx-list .sx-cursor");
        return el && (el.querySelector(".sx-name, .sx-tile-name")?.textContent ?? "").trim() === n;
    }, name);
}

/** Breadcrumb segments after the drive icon (location name, then folders). */
async function crumbs(page) {
    return (await page.locator(".sx-crumbs .sx-crumb:not(.sx-crumb-root)").allInnerTexts()).map(s => s.trim());
}

async function waitCrumbs(page, expected) {
    await page.waitForFunction(exp => {
        const got = [...document.querySelectorAll(".sx-crumbs .sx-crumb:not(.sx-crumb-root)")].map(e => e.textContent.trim());
        return JSON.stringify(got) === JSON.stringify(exp);
    }, expected, { timeout: 15_000 });
}

/** Waits until the active pane has finished reading its folder. */
async function waitListed(page) {
    await page.waitForFunction(() => {
        const s = document.querySelector(".sx-status")?.textContent ?? "";
        return !s.includes("Reading folder") && !document.querySelector(".sx-pane-active .sx-loading");
    });
}

async function waitRows(page, expected) {
    await page.waitForFunction(exp => {
        const got = [...document.querySelectorAll(".sx-pane.sx-pane-active .sx-list [role=option] .sx-name, .sx-pane.sx-pane-active .sx-list .sx-tile-name")]
            .map(e => e.textContent.trim());
        return JSON.stringify(got) === JSON.stringify(exp);
    }, expected, { timeout: 15_000 }).catch(async e => {
        throw new Error(`rows: expected ${JSON.stringify(expected)}, got ${JSON.stringify(await rows(page))}\n${e.message}`);
    });
}

/** Waits until the active pane shows exactly these names, in any order (search results are ranked). */
async function waitRowSet(page, expected) {
    const want = [...expected].sort();
    await page.waitForFunction(exp => {
        const got = [...document.querySelectorAll(".sx-pane.sx-pane-active .sx-list [role=option] .sx-name, .sx-pane.sx-pane-active .sx-list .sx-tile-name")]
            .map(e => e.textContent.trim()).sort();
        return JSON.stringify(got) === JSON.stringify(exp);
    }, want, { timeout: 15_000 }).catch(async e => {
        throw new Error(`rows: expected ${JSON.stringify(want)} (any order), got ${JSON.stringify(await rows(page))}\n${e.message}`);
    });
}

/** Presses keys one by one. */
async function keys(page, ...combos) {
    for (const k of combos) await page.keyboard.press(k);
}

/** Lets Blazor finish rendering after a key press that has no visible state to wait on. */
async function settle(page, ms = 150) {
    await page.waitForTimeout(ms);
}

async function writes(page) {
    return page.evaluate(() => window.__explorer?.writes ?? []);
}

/** Read-only guarantee and error check at the end of every workflow. */
async function assertClean(page, errors) {
    assert.deepEqual(await writes(page), [], "File Explorer made no write-capable file system call");
    assert.deepEqual(errors, [], "no page errors or console errors");
}

/** Opens the command palette with Ctrl+K and types a query; returns result titles. */
async function palette(page, query, mode = "Control+k") {
    await page.keyboard.press(mode);
    const input = page.locator(".sx-palette-input");
    await input.waitFor();
    await input.fill(query);
    await page.waitForFunction(q => document.querySelector(".sx-palette-input")?.value === q, query);
    await settle(page, 100);
    return paletteTitles(page);
}

async function paletteTitles(page) {
    return (await page.locator(".sx-palette-item .sx-pi-title").allInnerTexts()).map(s => s.trim());
}

async function closePalette(page) {
    await page.keyboard.press("Escape");
    await page.locator(".sx-palette").waitFor({ state: "detached" });
}

/** Text of the search status banner of the active pane. */
async function searchStatus(page) {
    return (await activePane(page).locator(".sx-search-status").innerText()).trim();
}

async function waitSearchDone(page) {
    await page.waitForFunction(() => {
        const s = document.querySelector(".sx-pane.sx-pane-active .sx-search-status")?.textContent ?? "";
        return /search complete|cancelled|partial|failed/.test(s);
    }, null, { timeout: 30_000 });
    return searchStatus(page);
}

/** Runs a name search (Ctrl+F) from the list and waits for it to finish. */
async function search(page, query, { content = false } = {}) {
    const previous = await activePane(page).locator(".sx-search-status").count() ? await searchStatus(page) : null;
    await page.keyboard.press(content ? "Control+Shift+h" : "Control+f");
    const box = page.locator(".sx-search-input");
    await page.waitForFunction(() => document.activeElement?.classList.contains("sx-search-input"));
    await box.fill(query);
    await page.keyboard.press("Enter");
    await page.waitForFunction(q => (document.querySelector(".sx-crumb-search")?.textContent ?? "").includes(q), query);
    // Don't mistake the previous search's final status for this one's.
    if (previous) {
        await page.waitForFunction(p => (document.querySelector(".sx-pane.sx-pane-active .sx-search-status")?.textContent ?? "").trim() !== p, previous)
            .catch(() => { });
    }
    return waitSearchDone(page);
}

async function activeElement(page) {
    return page.evaluate(() => {
        const a = document.activeElement;
        return a ? { tag: a.tagName, cls: a.className, region: a.closest("[data-region]")?.getAttribute("data-region") ?? null } : null;
    });
}

/** Tiny valid PNG (2×1, RGBA) generated in the test; no real image file is used. */
function tinyPng() {
    const zlib = require("zlib");
    const crcTable = Array.from({ length: 256 }, (_, n) => {
        let c = n;
        for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
        return c >>> 0;
    });
    const crc = buf => {
        let c = 0xffffffff;
        for (const b of buf) c = crcTable[(c ^ b) & 0xff] ^ (c >>> 8);
        return (c ^ 0xffffffff) >>> 0;
    };
    const chunk = (type, data) => {
        const len = Buffer.alloc(4);
        len.writeUInt32BE(data.length);
        const td = Buffer.concat([Buffer.from(type, "ascii"), data]);
        const c = Buffer.alloc(4);
        c.writeUInt32BE(crc(td));
        return Buffer.concat([len, td, c]);
    };
    const ihdr = Buffer.alloc(13);
    ihdr.writeUInt32BE(2, 0); // width
    ihdr.writeUInt32BE(1, 4); // height
    ihdr[8] = 8; ihdr[9] = 6; // 8-bit RGBA
    const raw = Buffer.from([0, 255, 0, 0, 255, 0, 0, 255, 255]); // filter byte + red + blue pixel
    return Buffer.concat([
        Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
        chunk("IHDR", ihdr),
        chunk("IDAT", zlib.deflateSync(raw)),
        chunk("IEND", Buffer.alloc(0)),
    ]);
}

module.exports = {
    openExplorer, trackErrors, waitReady, reload, build, opfsTree, addLocation, activePane, rowsLocator, rows, cursor, waitCursor,
    crumbs, waitCrumbs, waitListed, waitRows, waitRowSet, keys, settle, writes, assertClean, palette, paletteTitles, closePalette,
    searchStatus, waitSearchDone, search, activeElement, tinyPng,
};
