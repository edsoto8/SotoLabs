const path = require("path");
const { chromium } = require("playwright");
const { startServer } = require("./server");

const ROOT = process.env.NOTEPAD_PUBLISH_DIR ?? path.resolve(__dirname, "../../artifacts/e2e-publish/wwwroot");

let shared;

/** Starts the static server and browser once per test file. */
async function setup() {
    if (shared) return shared;
    const { server, url } = await startServer(ROOT, "/SotoLabs/");
    // E2E_CHANNEL=chrome runs the tests in installed Google Chrome instead of Playwright's Chromium.
    const browser = await chromium.launch(process.env.E2E_CHANNEL ? { channel: process.env.E2E_CHANNEL } : {});
    browser.on("disconnected", () => { if (shared?.browser === browser) console.error("[e2e] browser disconnected unexpectedly"); });
    shared = { server, url, browser };
    return shared;
}

/**
 * Serves a page on another origin (another loopback port) that embeds `src` the way VS Code's
 * Simple Browser does: a sandboxed iframe in a page of a different origin. A real loopback server
 * is used because Chromium's local network access checks block a routed (fulfilled) page from
 * framing the loopback app server.
 */
async function embeddingHost(src, { width = 1280, height = 780 } = {}) {
    const http = require("http");
    const html = `<!doctype html><body style="margin:0"><iframe sandbox="allow-scripts allow-forms allow-same-origin allow-downloads"
        src="${src}" style="width:${width}px;height:${height}px;border:0"></iframe></body>`;
    const server = http.createServer((req, res) => res.writeHead(200, { "content-type": "text/html" }).end(html));
    await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
    server.unref(); // a failed test that skips close() must not keep the test process alive
    return { url: `http://127.0.0.1:${server.address().port}/`, close: () => { server.closeAllConnections(); server.close(); } };
}

async function teardown() {
    if (!shared) return;
    const { browser, server } = shared;
    shared = null;
    await browser.close();
    server.close();
}

/**
 * Opens Notepad in a fresh browser context.
 * options.fsa: install the File System Access mock (default true); false removes the API to test fallbacks.
 * options.init: extra init script source.
 */
async function openNotepad(options = {}) {
    const { url, browser } = await setup();
    const context = await browser.newContext({
        viewport: options.viewport ?? { width: 1200, height: 800 },
        acceptDownloads: true,
        ...(options.contextOptions ?? {}),
    });
    if (options.fsa === false) {
        await context.addInitScript(() => {
            delete window.showOpenFilePicker;
            delete window.showSaveFilePicker;
        });
    } else {
        await context.addInitScript({ path: path.join(__dirname, "fs-mock.js") });
    }
    if (options.init) await context.addInitScript(options.init);
    const page = options.page ?? await context.newPage();
    const errors = [];
    page.on("pageerror", e => errors.push(e.message));
    page.on("console", m => {
        if (m.type() !== "error") return;
        // GitHub Pages answers deep links with 404.html and a 404 status; that is expected.
        if (/status of 404/.test(m.text()) && !/\.[a-z0-9]+$/i.test(new URL(m.location().url || "http://x/").pathname)) return;
        errors.push(m.text());
    });
    await page.goto(url + (options.path ?? "notepad"));
    await editor(page).waitFor({ timeout: 60_000 });
    return { page, context, errors, url };
}

const editor = page => page.locator("textarea.np-textarea:not([hidden])");
const status = page => page.locator(".np-statusbar");
const tabs = page => page.locator(".np-tab");

async function value(page) {
    return editor(page).inputValue();
}

/** Waits until Blazor has processed pending work (status bar caught up with the editor). */
async function settle(page, ms = 150) {
    await page.waitForTimeout(ms);
}

async function menu(page, top, item) {
    await page.click(`.np-menubar-item:has-text("${top}")`);
    await page.locator(".np-menu [role^=menuitem]", { hasText: item }).first().click();
}

async function putFile(page, name, bytes, lastModified) {
    await page.evaluate(([n, b, lm]) => window.__fs.put(n, b, lm), [name, Array.from(bytes), lastModified]);
}

async function getFile(page, name) {
    const bytes = await page.evaluate(n => window.__fs.get(n), name);
    return bytes ? Buffer.from(bytes) : null;
}

/** Opens files through the mocked picker (Ctrl+O). */
async function openFiles(page, ...names) {
    await page.evaluate(n => { window.__fs.nextOpen = n; }, names);
    await page.keyboard.press("Control+o");
    for (const name of names) await page.locator(".np-tab", { hasText: name }).waitFor();
    await settle(page);
}

async function writes(page) {
    return page.evaluate(() => window.__fs.writes);
}

/** Presses a shortcut and waits for the mocked file system to record a write. */
async function saveWith(page, keys = "Control+s") {
    const before = await writes(page);
    await page.keyboard.press(keys);
    await page.waitForFunction(w => window.__fs.writes > w, before, { timeout: 15_000 });
    await settle(page);
}

async function dialogButton(page, text) {
    // Exact name: "Save" must not match "Don't save".
    const button = page.locator(".np-dialog").getByRole("button", { name: text, exact: true });
    await button.waitFor();
    await button.click();
    // Notepad ignores shortcuts while a dialog is open; the flag is cleared when the dialog is
    // disposed and focus returns to the editor. Wait for that (or for a follow-up dialog) so a
    // shortcut pressed next is not dropped on a slow machine.
    await button.waitFor({ state: "detached" });
    await page.waitForFunction(() => document.querySelector(".np-dialog") || document.activeElement?.matches("textarea.np-textarea"),
        null, { timeout: 5_000 }).catch(() => { });
}

module.exports = { setup, teardown, embeddingHost, openNotepad, editor, status, tabs, value, settle, menu, putFile, getFile, openFiles, writes, saveWith, dialogButton };
