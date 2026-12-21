// Opening and saving files: byte-level round trips, encodings, line endings, fallbacks and failures.
const { test, after } = require("node:test");
const assert = require("node:assert/strict");
const h = require("./helpers");

after(h.teardown);

const utf16le = (s, bom = true) => Buffer.concat([bom ? Buffer.from([0xff, 0xfe]) : Buffer.alloc(0), Buffer.from(s, "utf16le")]);
const utf16be = (s, bom = true) => {
    const le = Buffer.from(s, "utf16le");
    for (let i = 0; i < le.length; i += 2) [le[i], le[i + 1]] = [le[i + 1], le[i]];
    return Buffer.concat([bom ? Buffer.from([0xfe, 0xff]) : Buffer.alloc(0), le]);
};
const ansi = s => Buffer.from(s, "latin1");

const SAMPLES = [
    { name: "utf8-crlf.txt", bytes: Buffer.from("héllo wörld 😀\r\nsecond 中文\r\n", "utf8"), encoding: "UTF-8", eol: "Windows (CRLF)" },
    { name: "utf8-lf.json", bytes: Buffer.from('{ "a": "<b>&</b>" }\n{ "x": 1 }', "utf8"), encoding: "UTF-8", eol: "Unix (LF)" },
    { name: "utf8-cr.txt", bytes: Buffer.from("mac\rclassic\r", "utf8"), encoding: "UTF-8", eol: "Macintosh (CR)" },
    { name: "bom.cs", bytes: Buffer.concat([Buffer.from([0xef, 0xbb, 0xbf]), Buffer.from("class A {}\r\n// ✓\r\n", "utf8")]), encoding: "UTF-8 with BOM", eol: "Windows (CRLF)" },
    { name: "le.log", bytes: utf16le("UTF-16 LE ñ 😀\r\nline"), encoding: "UTF-16 LE", eol: "Windows (CRLF)" },
    { name: "le-nobom.ini", bytes: utf16le("key=value\r\nother=1\r\n", false), encoding: "UTF-16 LE", eol: "Windows (CRLF)" },
    { name: "be.xml", bytes: utf16be("<a>UTF-16 BE ü</a>\n"), encoding: "UTF-16 BE", eol: "Unix (LF)" },
    { name: "ansi.bat", bytes: ansi("@echo off\r\nrem caf\xe9 \x80 \x81\x8d\x8f\x90\x9d\r\n"), encoding: "ANSI", eol: "Windows (CRLF)" },
    { name: "empty.md", bytes: Buffer.alloc(0), encoding: "UTF-8", eol: "Windows (CRLF)" },
    { name: "html-not-rendered.html", bytes: Buffer.from("<script>window.__pwned = 1</script><img src=x onerror=\"window.__pwned=2\">", "utf8"), encoding: "UTF-8", eol: "Windows (CRLF)" },
];

test("opening and saving an unchanged file writes identical bytes (all encodings and line endings)", async () => {
    const { page, context, errors } = await h.openNotepad();
    for (const sample of SAMPLES) {
        await h.putFile(page, sample.name, sample.bytes);
        await h.openFiles(page, sample.name);
        const text = await h.status(page).innerText();
        assert.ok(text.includes(sample.encoding), `${sample.name}: encoding shown (${text})`);
        assert.ok(text.includes(sample.eol), `${sample.name}: line ending shown (${text})`);
        await h.saveWith(page);
        const saved = await h.getFile(page, sample.name);
        assert.deepEqual([...saved], [...sample.bytes], `${sample.name} round trip`);
    }
    // File contents are text only: nothing was executed or rendered as HTML.
    assert.equal(await page.evaluate(() => window.__pwned), undefined);
    assert.deepEqual(errors, []);
    await context.close();
});

test("editing preserves the file's encoding and line endings", async () => {
    const { page, context } = await h.openNotepad();
    await h.putFile(page, "be.txt", utf16be("a\r\nb"));
    await h.openFiles(page, "be.txt");
    await h.editor(page).press("Control+End");
    await page.keyboard.press("Enter");
    await page.keyboard.type("ç");
    await h.saveWith(page);
    assert.deepEqual([...(await h.getFile(page, "be.txt"))], [...utf16be("a\r\nb\r\nç")]);
    await context.close();
});

test("mixed line endings: unchanged save keeps them; edited save asks before converting", async () => {
    const { page, context } = await h.openNotepad();
    const mixed = Buffer.from("a\r\nb\nc\rd\r\n", "utf8");
    await h.putFile(page, "mixed.txt", mixed);
    await h.openFiles(page, "mixed.txt");
    assert.match(await h.status(page).innerText(), /Mixed \(CRLF\)/);
    await h.saveWith(page);
    assert.deepEqual([...(await h.getFile(page, "mixed.txt"))], [...mixed]);

    await h.editor(page).press("Control+End");
    await page.keyboard.type("e");
    await page.keyboard.press("Control+s");
    await page.locator(".np-dialog", { hasText: "mix of line endings" }).waitFor();
    await h.dialogButton(page, "Cancel");
    assert.equal(await page.evaluate(() => window.__fs.writes), 1);
    const before = await h.writes(page);
    await page.keyboard.press("Control+s");
    await h.dialogButton(page, "Convert and save");
    await page.waitForFunction(w => window.__fs.writes > w, before);
    assert.equal((await h.getFile(page, "mixed.txt")).toString("utf8"), "a\r\nb\r\nc\r\nd\r\ne");
    await context.close();
});

test("changing encoding and line endings from the status bar", async () => {
    const { page, context } = await h.openNotepad();
    await h.putFile(page, "conv.txt", Buffer.from("x\ny", "utf8"));
    await h.openFiles(page, "conv.txt");
    await page.click(".np-status-button:has-text('Unix (LF)')");
    await page.locator(".np-menu [role=menuitemradio]", { hasText: "Windows (CRLF)" }).click();
    await page.click(".np-status-button:has-text('UTF-8')");
    await page.locator(".np-menu [role=menuitemradio]", { hasText: "UTF-16 LE" }).click();
    await h.settle(page);
    assert.equal(await page.locator(".np-tab-dot").count(), 1, "format change marks the document modified");
    await h.saveWith(page);
    assert.deepEqual([...(await h.getFile(page, "conv.txt"))], [...utf16le("x\r\ny")]);
    assert.equal(await page.locator(".np-tab-dot").count(), 0);

    await page.click(".np-status-button:has-text('Windows (CRLF)')");
    await page.locator(".np-menu [role=menuitemradio]", { hasText: "Macintosh (CR)" }).click();
    await page.click(".np-status-button:has-text('UTF-16 LE')");
    await page.locator(".np-menu [role=menuitemradio]", { hasText: "UTF-8 with BOM" }).click();
    await h.saveWith(page);
    assert.deepEqual([...(await h.getFile(page, "conv.txt"))], [0xef, 0xbb, 0xbf, 0x78, 0x0d, 0x79]);
    await context.close();
});

test("reopen with a different encoding re-decodes the original bytes", async () => {
    const { page, context } = await h.openNotepad();
    // Valid UTF-8 for "é" (C3 A9) — reopened as ANSI it reads as "Ã©".
    await h.putFile(page, "re.txt", Buffer.from("é", "utf8"));
    await h.openFiles(page, "re.txt");
    assert.equal(await h.value(page), "é");
    await page.click(".np-status-button:has-text('UTF-8')");
    await page.locator(".np-menu [role=menuitem]", { hasText: "Reopen with encoding" }).click();
    await page.locator(".np-menu-nested [role=menuitem]", { hasText: "ANSI (Windows-1252)" }).click();
    await h.settle(page, 300);
    assert.equal(await h.value(page), "Ã©");
    assert.match(await h.status(page).innerText(), /ANSI/);
    await context.close();
});

test("characters the encoding can't store trigger a warning instead of silent corruption", async () => {
    const { page, context } = await h.openNotepad();
    // "café" in Windows-1252 is not valid UTF-8, so the file opens as ANSI.
    await h.putFile(page, "a.txt", ansi("caf\xe9"));
    await h.openFiles(page, "a.txt");
    assert.match(await h.status(page).innerText(), /ANSI/);
    await h.editor(page).press("Control+End");
    await page.keyboard.type(" 😀 中");
    await page.keyboard.press("Control+s");
    const dialog = page.locator(".np-dialog", { hasText: "can't be represented" });
    await dialog.waitFor();
    assert.match(await dialog.innerText(), /2 characters can't be represented in ANSI.*Ln 1, Col 6/s);
    await h.dialogButton(page, "Cancel");
    assert.equal(await h.writes(page), 0);

    let before = await h.writes(page);
    await page.keyboard.press("Control+s");
    await h.dialogButton(page, "Save anyway");
    await page.waitForFunction(w => window.__fs.writes > w, before);
    assert.equal((await h.getFile(page, "a.txt")).toString("latin1"), "caf\xe9 ? ?");

    await page.keyboard.type("!");
    before = await h.writes(page);
    await page.keyboard.press("Control+s");
    await h.dialogButton(page, "Save as UTF-8");
    await page.waitForFunction(w => window.__fs.writes > w, before);
    // "Save anyway" only changed the file: the editor still has the original characters.
    assert.equal((await h.getFile(page, "a.txt")).toString("utf8"), "café 😀 中!");
    assert.match(await h.status(page).innerText(), /UTF-8/);
    await context.close();
});

test("invalid UTF-8 opens as ANSI and round-trips exactly", async () => {
    const { page, context } = await h.openNotepad();
    const bytes = Buffer.from([0x61, 0xff, 0xfe, 0x80, 0x0d, 0x0a, 0x62]);
    await h.putFile(page, "bin-ish.txt", bytes);
    await h.openFiles(page, "bin-ish.txt");
    assert.match(await h.status(page).innerText(), /ANSI/);
    await h.saveWith(page);
    assert.deepEqual([...(await h.getFile(page, "bin-ish.txt"))], [...bytes]);
    await context.close();
});

test("Save As on an untitled document, then Save writes to the same file", async () => {
    const { page, context } = await h.openNotepad();
    await page.keyboard.type("draft");
    await page.evaluate(() => { window.__fs.nextSave = "notes.txt"; });
    await h.saveWith(page);
    assert.equal((await h.getFile(page, "notes.txt")).toString(), "draft");
    await page.locator(".np-tab", { hasText: "notes.txt" }).waitFor();
    assert.equal(await page.title(), "notes.txt - Notepad");
    await page.keyboard.type(" v2");
    await h.saveWith(page);
    assert.equal((await h.getFile(page, "notes.txt")).toString(), "draft v2");
    // Cancelling the save picker leaves the document untouched.
    await page.keyboard.type("!");
    await page.evaluate(() => { window.__fs.nextSave = "__cancel__"; });
    await page.keyboard.press("Control+Shift+s");
    await h.settle(page, 400);
    assert.equal(await page.locator(".np-tab-dot").count(), 1);
    await context.close();
});

test("a permission failure is reported and offers Save As", async () => {
    const { page, context } = await h.openNotepad();
    await h.putFile(page, "locked.txt", Buffer.from("x"));
    await h.openFiles(page, "locked.txt");
    await page.keyboard.type("y");
    await page.evaluate(() => { window.__fs.deny = true; });
    await page.keyboard.press("Control+s");
    const dialog = page.locator(".np-dialog", { hasText: "couldn't be saved" });
    await dialog.waitFor();
    assert.match(await dialog.innerText(), /permission/i);
    await h.dialogButton(page, "Cancel");
    assert.equal(await page.locator(".np-tab-dot").count(), 1, "still modified");
    await context.close();
});

test("external changes are detected on focus and before saving", async () => {
    const { page, context } = await h.openNotepad();
    await h.putFile(page, "ext.txt", Buffer.from("v1"), 1000);
    await h.openFiles(page, "ext.txt");
    await h.putFile(page, "ext.txt", Buffer.from("v2 from elsewhere"), 5000);
    await page.evaluate(() => window.dispatchEvent(new Event("focus")));
    const bar = page.locator(".np-infobar", { hasText: "changed by another program" });
    await bar.waitFor();
    await bar.locator("button", { hasText: "Reload" }).click();
    await h.settle(page, 300);
    assert.equal(await h.value(page), "v2 from elsewhere");

    await h.putFile(page, "ext.txt", Buffer.from("v3"), 9000);
    await h.editor(page).press("End");
    await page.keyboard.type("!");
    await page.keyboard.press("Control+s");
    await page.locator(".np-dialog", { hasText: "changed by another program" }).waitFor();
    await h.dialogButton(page, "Cancel");
    assert.equal((await h.getFile(page, "ext.txt")).toString(), "v3");
    await context.close();
});

test("opening several files at once, re-opening an open file activates it, recent files", async () => {
    const { page, context } = await h.openNotepad();
    await h.putFile(page, "one.txt", Buffer.from("1"));
    await h.putFile(page, "two.sql", Buffer.from("select 2;"));
    await h.openFiles(page, "one.txt", "two.sql");
    assert.deepEqual(await page.locator(".np-tab-name").allInnerTexts(), ["one.txt", "two.sql"]);
    await page.evaluate(() => { window.__fs.nextOpen = ["one.txt"]; });
    await page.keyboard.press("Control+o");
    await page.locator(".np-infobar", { hasText: "already open" }).waitFor();
    assert.equal(await h.tabs(page).count(), 2);
    assert.equal(await h.value(page), "1");

    await page.click(".np-menubar-item:has-text('File')");
    await page.locator(".np-menu [role=menuitem]", { hasText: "Recent files" }).hover();
    const recent = await page.locator(".np-menu-nested [role=menuitem]").allInnerTexts();
    assert.ok(recent.some(r => r.includes("one.txt")) && recent.some(r => r.includes("two.sql")));
    await page.locator(".np-menu-nested [role=menuitem]", { hasText: "Clear recent files" }).click();
    await page.click(".np-menubar-item:has-text('File')");
    await page.locator(".np-menu [role=menuitem]", { hasText: "Recent files" }).hover();
    assert.match(await page.locator(".np-menu-nested").innerText(), /No recent files/);
    await context.close();
});

test("drag and drop opens files", async () => {
    const { page, context } = await h.openNotepad({ fsa: false });
    const dataTransfer = await page.evaluateHandle(() => {
        const dt = new DataTransfer();
        dt.items.add(new File(["dropped text\r\n"], "dropped.csv", { type: "text/csv" }));
        return dt;
    });
    await page.dispatchEvent(".np-app", "dragenter", { dataTransfer });
    await page.dispatchEvent(".np-app", "dragover", { dataTransfer });
    assert.equal(await page.locator(".np-app.np-dropping").count(), 1);
    await page.dispatchEvent(".np-app", "drop", { dataTransfer });
    await page.locator(".np-tab", { hasText: "dropped.csv" }).waitFor();
    assert.equal(await h.value(page), "dropped text\n");
    await context.close();
});

test("without the File System Access API: open via file input, Save downloads, labels say so", async () => {
    const { page, context } = await h.openNotepad({ fsa: false });
    const chooser = page.waitForEvent("filechooser");
    await page.keyboard.press("Control+o");
    await (await chooser).setFiles([{ name: "fallback.txt", mimeType: "text/plain", buffer: Buffer.from("café\r\n", "utf8") }]);
    await page.locator(".np-tab", { hasText: "fallback.txt" }).waitFor();
    await page.click(".np-menubar-item:has-text('File')");
    assert.match(await page.locator(".np-menu").innerText(), /Save \(download\)/);
    await page.keyboard.press("Escape");

    await h.editor(page).press("Control+End");
    await page.keyboard.type("x");
    const download = page.waitForEvent("download");
    await page.keyboard.press("Control+s");
    const file = await download;
    assert.equal(file.suggestedFilename(), "fallback.txt");
    const fs = require("fs");
    assert.equal(fs.readFileSync(await file.path()).toString("utf8"), "café\r\nx");
    await page.locator(".np-infobar", { hasText: "Downloads folder" }).waitFor();
    assert.equal(await page.locator(".np-tab-dot").count(), 0);

    // "Download a copy" never changes the saved state.
    await page.keyboard.type("y");
    const copy = page.waitForEvent("download");
    await h.menu(page, "File", "Download a copy");
    await copy;
    assert.equal(await page.locator(".np-tab-dot").count(), 1);
    await context.close();
});

// VS Code's Simple Browser and other embedded previews run the page in a sandboxed frame of another
// origin, where Chromium refuses file pickers even though the API exists. Notepad must use the file
// input and download fallbacks there. The host page is served by Playwright routing; VS Code is not run.
test("embedded in a cross-origin frame (like VS Code's Simple Browser): open via file input, Save downloads", async () => {
    const { url, browser } = await h.setup();
    const context = await browser.newContext({ viewport: { width: 1200, height: 800 }, acceptDownloads: true });
    const host = await h.embeddingHost(url + "notepad", { width: 1180, height: 780 });
    assert.notEqual(new URL(host.url).origin, new URL(url).origin);
    const page = await context.newPage();
    const errors = [];
    page.on("pageerror", e => errors.push(e.message));
    await page.goto(host.url);
    const app = page.frameLocator("iframe");
    const editor = app.locator("textarea.np-textarea:not([hidden])");
    await editor.waitFor({ timeout: 60_000 });
    const frame = page.frames().find(f => f !== page.mainFrame());
    assert.equal(await frame.evaluate(() => typeof window.showOpenFilePicker), "function", "the API exists, but Chromium blocks it in this frame");

    await editor.click();
    const chooser = page.waitForEvent("filechooser");
    await page.keyboard.press("Control+o");
    await (await chooser).setFiles([{ name: "embedded.txt", mimeType: "text/plain", buffer: Buffer.from("hello\n", "utf8") }]);
    await app.locator(".np-tab", { hasText: "embedded.txt" }).waitFor();

    await editor.press("Control+End");
    await page.keyboard.type("x");
    const download = page.waitForEvent("download");
    await page.keyboard.press("Control+s");
    const file = await download;
    assert.equal(file.suggestedFilename(), "embedded.txt");
    assert.equal(require("fs").readFileSync(await file.path()).toString("utf8"), "hello\nx");
    assert.deepEqual(errors, []);
    await context.close();
    host.close();
});

test("large files warn, oversized files are refused", async () => {
    const { page, context } = await h.openNotepad();
    await page.evaluate(() => {
        const line = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde\n";
        window.__fs.put("six.log", new TextEncoder().encode(line.repeat(Math.ceil(6 * 1048576 / line.length))));
        window.__fs.put("huge.log", new Uint8Array(21 * 1048576).fill(0x61));
        window.__fs.nextOpen = ["six.log"];
    });
    await page.keyboard.press("Control+o");
    await page.locator(".np-dialog", { hasText: "Large files" }).waitFor();
    await h.dialogButton(page, "Open");
    await page.locator(".np-tab", { hasText: "six.log" }).waitFor({ timeout: 30_000 });
    // Wait until the open has fully finished (text loaded); commands are ignored while it runs.
    await page.waitForFunction(() => document.querySelector("textarea.np-textarea:not([hidden])")?.value.length > 6_000_000, null, { timeout: 30_000 });
    await h.settle(page, 500);
    await page.evaluate(() => { window.__fs.nextOpen = ["huge.log"]; });
    await page.keyboard.press("Control+o");
    await page.locator(".np-infobar", { hasText: "can open files up to" }).waitFor();
    assert.equal(await page.locator(".np-tab", { hasText: "huge.log" }).count(), 0);
    await context.close();
});

test("print renders the document as plain text in an isolated frame", async () => {
    const { page, context } = await h.openNotepad({
        init: () => {
            // Replace the print dialog of the print frame with a recorder.
            window.__printed = [];
            const append = Node.prototype.appendChild;
            Node.prototype.appendChild = function (child) {
                const result = append.call(this, child);
                if (child instanceof HTMLIFrameElement && child.contentWindow) {
                    child.contentWindow.print = () => window.__printed.push({
                        text: child.contentDocument.querySelector("pre")?.textContent,
                        html: child.contentDocument.body.innerHTML,
                    });
                }
                return result;
            };
        },
    });
    await page.keyboard.type("<b>not bold</b>\nline 2");
    await page.keyboard.press("Control+p");
    await page.waitForFunction(() => window.__printed.length === 1);
    const printed = await page.evaluate(() => window.__printed[0]);
    assert.equal(printed.text, "<b>not bold</b>\nline 2");
    assert.ok(!printed.html.includes("<b>"), "printed as text, not HTML");
    await context.close();
});
