// File Explorer in a browser without the File System Access directory picker: the page still
// loads, explains what is missing and offers the folder snapshot (<input webkitdirectory>) fallback.
//
// NOTE: window.showDirectoryPicker is deleted by an init script to simulate an unsupported browser
// (the real Firefox/Safari engines are not run). The snapshot is chosen through Playwright's file
// chooser with a temporary folder of generated files, not through the OS dialog.
const { test, after } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("fs");
const os = require("os");
const path = require("path");
const x = require("./explorer-helpers");
const { setup, teardown, embeddingHost } = require("./helpers");

after(teardown);

function tempFolder() {
    const base = fs.mkdtempSync(path.join(os.tmpdir(), "sx-e2e-"));
    const dir = path.join(base, "snapdir");
    fs.mkdirSync(path.join(dir, "docs"), { recursive: true });
    fs.writeFileSync(path.join(dir, "readme.txt"), "snapshot readme\n");
    fs.writeFileSync(path.join(dir, "docs", "note.md"), "# note\nfrom a snapshot\n");
    return { base, dir };
}

test("unsupported browser (no showDirectoryPicker): page loads, shows compatibility info and the snapshot fallback works", async () => {
    // The write-recording mock is installed, then the picker is removed.
    const { page, context, errors } = await x.openExplorer({ init: () => { delete window.showDirectoryPicker; } });
    assert.equal(await page.evaluate(() => typeof window.showDirectoryPicker), "undefined");

    const welcome = page.locator(".sx-welcome");
    await welcome.waitFor();
    assert.match(await welcome.innerText(), /This browser can't open folders live/);
    const snapshotButton = welcome.getByRole("button", { name: /Choose a folder \(snapshot\)/ });
    assert.equal(await snapshotButton.isEnabled(), true, "webkitdirectory is available, so the fallback is enabled");
    assert.equal(await welcome.getByRole("button", { name: /Add a folder/ }).count(), 0);

    // Ctrl+O explains the situation instead of failing.
    await page.keyboard.press("Control+o");
    const info = page.locator(".sx-dialog", { hasText: "Live folder access isn't available" });
    await info.waitFor();
    assert.match(await info.innerText(), /snapshot/);

    // Choosing a snapshot through the file chooser.
    const { base, dir } = tempFolder();
    try {
        const [chooser] = await Promise.all([
            page.waitForEvent("filechooser"),
            info.getByRole("button", { name: "Choose folder (snapshot)…" }).click(),
        ]);
        await chooser.setFiles(dir);
        await x.waitCrumbs(page, ["snapdir"]);
        await x.waitRows(page, ["docs", "readme.txt"]);
        await page.locator(".sx-status .sx-status-warn", { hasText: "Snapshot — not live" }).waitFor();

        // Browsing and Quick Look work on the snapshot.
        await page.locator(".sx-pane-active .sx-list").focus();
        await page.keyboard.press("Enter");
        await x.waitCrumbs(page, ["snapdir", "docs"]);
        await x.waitRows(page, ["note.md"]);
        await page.keyboard.press("Space");
        await page.locator(".ql-dialog .fp-text", { hasText: "from a snapshot" }).waitFor();
        await page.keyboard.press("Escape");
        await page.locator(".ql-dialog").waitFor({ state: "detached" });
    } finally {
        fs.rmSync(base, { recursive: true, force: true });
    }

    // Help → browser support lists the missing API.
    const titles = await x.palette(page, "browser compat");
    assert.equal(titles[0], "Browser compatibility status");
    await page.keyboard.press("Enter");
    const help = page.locator(".sx-dialog.sx-help");
    await help.waitFor();
    const row = help.locator("tr", { hasText: "Live folder access (File System Access API)" });
    assert.match(await row.innerText(), /Not available/);
    assert.match(await help.locator("tr", { hasText: "Folder snapshot fallback" }).innerText(), /Available/);
    await page.keyboard.press("Escape");
    await help.waitFor({ state: "detached" });

    await x.assertClean(page, errors);
    await context.close();
});

test("unsupported browser without the test mock at all: the explorer starts without errors", async () => {
    const { page, context, errors } = await x.openExplorer({ fsa: false });
    await page.locator(".sx-welcome", { hasText: "This browser can't open folders live" }).waitFor();
    await page.keyboard.press("?");
    await page.locator(".sx-dialog.sx-help").waitFor();
    await page.keyboard.press("Escape");
    assert.deepEqual(errors, []);
    await context.close();
});

// VS Code's Simple Browser (and other embedded previews) loads the page in
// <iframe sandbox="allow-scripts allow-forms allow-same-origin allow-downloads"> inside a page of
// another origin. Chromium refuses file pickers in such cross-origin subframes even though
// showDirectoryPicker exists, so the app must offer the snapshot path instead of a live "Add folder"
// that fails. The host page here is served by Playwright routing on a made-up origin; VS Code itself
// is not run.
test("embedded in a cross-origin frame (like VS Code's Simple Browser): explains the limit and the snapshot fallback works", async () => {
    const { url, browser } = await setup();
    const context = await browser.newContext({ viewport: { width: 1300, height: 820 }, acceptDownloads: true });
    const host = await embeddingHost(url + "explorer", { width: 1280, height: 800 });
    assert.notEqual(new URL(host.url).origin, new URL(url).origin);
    const page = await context.newPage();
    const errors = x.trackErrors(page);
    await page.goto(host.url);
    const app = page.frameLocator("iframe");
    const welcome = app.locator(".sx-welcome");
    await welcome.waitFor({ timeout: 60_000 });
    const frame = page.frames().find(f => f !== page.mainFrame());
    assert.equal(await frame.evaluate(() => typeof window.showDirectoryPicker), "function", "the API exists, but Chromium blocks it in this frame");

    assert.match(await welcome.innerText(), /isn't available in an embedded browser/);
    assert.equal(await welcome.getByRole("button", { name: /Add a folder/ }).count(), 0);

    const { base, dir } = tempFolder();
    try {
        const [chooser] = await Promise.all([
            page.waitForEvent("filechooser"),
            welcome.getByRole("button", { name: /Choose a folder \(snapshot\)/ }).click(),
        ]);
        await chooser.setFiles(dir);
        await app.locator(".sx-pane-active .sx-row", { hasText: "readme.txt" }).waitFor();

        // Ctrl+O explains why live access is missing here.
        await app.locator(".sx-pane-active .sx-list").focus();
        await page.keyboard.press("Control+o");
        const info = app.locator(".sx-dialog", { hasText: "Live folder access isn't available" });
        await info.waitFor();
        assert.match(await info.innerText(), /embedded browser/);
        await page.keyboard.press("Escape");
        await info.waitFor({ state: "detached" });
    } finally {
        fs.rmSync(base, { recursive: true, force: true });
    }
    assert.deepEqual(errors.filter(e => !/favicon/.test(e)), []);
    await context.close();
    host.close();
});
