// Tabs, unsaved-change prompts, session recovery and settings persistence.
const { test, after } = require("node:test");
const assert = require("node:assert/strict");
const h = require("./helpers");

after(h.teardown);

const names = page => page.locator(".np-tab-name").allInnerTexts();
const activeName = page => page.locator(".np-tab.np-active .np-tab-name").innerText();
const dots = page => page.locator(".np-tab-dot").count();

async function reload(page) {
    await page.reload();
    await h.editor(page).waitFor({ timeout: 60_000 });
    await h.settle(page, 300);
}

/** Waits for the tab names (an untitled tab's name follows its text after a short delay). */
async function namesAre(page, expected) {
    await page.waitForFunction(
        want => JSON.stringify([...document.querySelectorAll(".np-tab-name")].map(e => e.textContent.trim())) === want,
        JSON.stringify(expected), { timeout: 5000 }).catch(() => {});
    assert.deepEqual(await names(page), expected);
}

/** Waits until the debounced session save has run (metadata 400 ms, text 800 ms). */
const persisted = page => h.settle(page, 1200);

test("tabs keep their own text, caret and undo history; Ctrl+Tab and Alt+PageDown switch", async () => {
    const { page, context } = await h.openNotepad();
    await page.keyboard.type("first tab");
    await page.keyboard.press("Control+n");
    await page.locator(".np-tab").nth(1).waitFor();
    await page.keyboard.type("second");
    await page.keyboard.press("Home");
    // Until a tab is saved, it is named after the first words of its text.
    await namesAre(page, ["first tab", "second"]);

    await page.keyboard.press("Control+Tab");
    await h.settle(page);
    assert.equal(await page.locator(".np-tab.np-active").getAttribute("aria-selected"), "true");
    assert.equal(await h.value(page), "first tab");
    assert.match(await h.status(page).innerText(), /Col 10/);

    await page.keyboard.press("Alt+PageDown");
    await h.settle(page);
    assert.equal(await h.value(page), "second");
    assert.match(await h.status(page).innerText(), /Col 1\b/, "caret restored to where it was");
    await page.keyboard.press("Control+z");
    assert.equal(await h.value(page), "", "undo belongs to this tab");
    await page.keyboard.press("Control+Shift+Tab");
    await h.settle(page);
    assert.equal(await h.value(page), "first tab", "the other tab is untouched");

    // The new-tab button and middle click.
    await page.click(".np-new-tab");
    await page.locator(".np-tab").nth(2).waitFor();
    await page.locator(".np-tab").nth(2).click({ button: "middle" });
    await h.settle(page);
    assert.equal(await h.tabs(page).count(), 2);
    await context.close();
});

test("closing a modified tab asks to save; a keystroke right before Ctrl+W is not lost", async () => {
    const { page, context } = await h.openNotepad();
    // Type and close immediately, without waiting for the modified dot to appear.
    await page.keyboard.type("x");
    await page.keyboard.press("Control+w");
    const prompt = page.locator(".np-dialog", { hasText: "Do you want to save changes to" });
    await prompt.waitFor();
    await h.dialogButton(page, "Cancel");
    assert.equal(await h.tabs(page).count(), 1);
    assert.equal(await h.value(page), "x");

    await page.keyboard.press("Control+w");
    await prompt.waitFor();
    await h.dialogButton(page, "Don't save");
    await h.settle(page, 300);
    // Closing the last tab leaves a fresh empty one, like Windows Notepad.
    assert.equal(await h.tabs(page).count(), 1);
    assert.equal(await h.value(page), "");

    // Reopen closed tab brings the text back, still unsaved.
    await page.keyboard.press("Control+Shift+t");
    await page.locator(".np-tab", { hasText: "x" }).waitFor();
    await h.settle(page, 300);
    assert.equal(await h.value(page), "x");
    assert.equal(await dots(page), 1);

    // "Save" from the prompt saves through the picker, then closes.
    await page.evaluate(() => { window.__fs.nextSave = "kept.txt"; });
    await page.keyboard.press("Control+w");
    await prompt.waitFor();
    await h.dialogButton(page, "Save");
    await page.waitForFunction(() => window.__fs.get("kept.txt") !== null);
    await h.settle(page, 300);
    assert.equal((await h.getFile(page, "kept.txt")).toString(), "x");
    assert.ok(!(await names(page)).includes("kept.txt"));
    await context.close();
});

test("close other tabs, rename, move and drag tabs from the tab context menu", async () => {
    const { page, context } = await h.openNotepad();
    for (let i = 0; i < 3; i++) await page.keyboard.press("Control+n");
    await page.locator(".np-tab").nth(3).waitFor();
    const input = page.locator("#np-rename-input");

    // Rename by double-click (and F2 on a focused tab); invalid names are rejected.
    await page.locator(".np-tab").nth(0).dblclick();
    await input.waitFor();
    await input.fill("bad/name");
    await page.keyboard.press("Enter");
    await page.locator("#np-rename-help[role=alert]").waitFor();
    await input.fill("notes.md");
    await page.keyboard.press("Enter");
    await page.locator(".np-tab", { hasText: "notes.md" }).waitFor();
    for (const [index, name] of [[1, "Untitled 2"], [2, "Untitled 3"], [3, "Untitled 4"]]) {
        await page.locator(".np-tab").nth(index).focus();
        await page.keyboard.press("F2");
        await input.waitFor();
        await input.fill(name);
        await page.keyboard.press("Enter");
        await page.locator(".np-tab", { hasText: name }).waitFor();
    }
    assert.deepEqual(await names(page), ["notes.md", "Untitled 2", "Untitled 3", "Untitled 4"]);

    // Move right from the context menu.
    await page.locator(".np-tab", { hasText: "notes.md" }).click({ button: "right" });
    await page.locator(".np-menu [role=menuitem]", { hasText: "Move right" }).click();
    await h.settle(page);
    assert.deepEqual(await names(page), ["Untitled 2", "notes.md", "Untitled 3", "Untitled 4"]);

    // Keyboard: Ctrl+Shift+Arrow on the focused tab.
    await page.locator(".np-tab", { hasText: "notes.md" }).click();
    await page.locator(".np-tab", { hasText: "notes.md" }).focus();
    await page.keyboard.press("Control+Shift+ArrowRight");
    await h.settle(page);
    assert.deepEqual(await names(page), ["Untitled 2", "Untitled 3", "notes.md", "Untitled 4"]);

    // Drag and drop.
    await page.locator(".np-tab", { hasText: "Untitled 4" }).dragTo(page.locator(".np-tab", { hasText: "Untitled 2" }), { targetPosition: { x: 4, y: 10 } });
    await h.settle(page);
    assert.deepEqual(await names(page), ["Untitled 4", "Untitled 2", "Untitled 3", "notes.md"]);

    await page.locator(".np-tab", { hasText: "Untitled 3" }).click({ button: "right" });
    await page.locator(".np-menu [role=menuitem]", { hasText: "Close other tabs" }).click();
    await h.settle(page, 300);
    assert.deepEqual(await names(page), ["Untitled 3"]);
    await context.close();
});

test("session recovery restores tabs, unsaved text, order, active tab, caret and closed tabs", async () => {
    const { page, context } = await h.openNotepad();
    await h.putFile(page, "saved.txt", Buffer.from("on disk\r\n"));
    await h.openFiles(page, "saved.txt");
    await page.keyboard.press("Control+n");
    await page.keyboard.type("draft one\nline two");
    await page.keyboard.press("Control+n");
    await page.keyboard.type("closed later");
    await page.keyboard.press("Control+w");
    await h.dialogButton(page, "Don't save");
    await page.locator(".np-tab", { hasText: "draft one" }).click();
    await h.editor(page).press("Control+Home");
    await page.keyboard.press("ArrowDown");
    await persisted(page);

    await reload(page);
    assert.deepEqual(await names(page), ["saved.txt", "draft one"]);
    assert.equal(await activeName(page), "draft one");
    assert.equal(await h.value(page), "draft one\nline two");
    assert.match(await h.status(page).innerText(), /Ln 2, Col 1/);
    assert.equal(await dots(page), 1, "the untitled draft is still unsaved; the file is not");
    assert.match(await h.status(page).innerText(), /Windows \(CRLF\)/);

    await page.keyboard.press("Control+Shift+t");
    await page.locator(".np-tab").nth(2).waitFor();
    await h.settle(page, 300);
    assert.equal(await h.value(page), "closed later");

    // (Reconnecting a restored tab to its file handle needs real, storable handles; the mock's
    // in-memory handles can't be put in IndexedDB, so that part is checked manually in Chromium.)
    await context.close();
});

test("edits made just before a reload are restored as unsaved", async () => {
    const { page, context } = await h.openNotepad();
    await h.putFile(page, "quick.txt", Buffer.from("saved"));
    await h.openFiles(page, "quick.txt");
    await persisted(page);
    await h.editor(page).press("End");
    await page.keyboard.type(" + edit");
    await reload(page); // no wait: only the page-hide flush has run
    assert.equal(await h.value(page), "saved + edit");
    assert.equal(await dots(page), 1);
    await page.keyboard.press("Control+w");
    await page.locator(".np-dialog", { hasText: "Do you want to save changes" }).waitFor();
    await context.close();
});

test("leaving Notepad within the site and coming back keeps the same session", async () => {
    const { page, context, url } = await h.openNotepad();
    await page.keyboard.type("survives navigation");
    await page.keyboard.press("Control+n");
    await page.keyboard.type("second");
    // Close a tab and leave immediately, while the debounced session save is still pending.
    await page.keyboard.press("Control+w");
    await h.dialogButton(page, "Don't save");
    await page.click(".np-home-link");
    await page.waitForURL(u => !u.pathname.endsWith("/notepad"));
    await page.locator("a[href='notepad']").first().click();
    await h.editor(page).waitFor();
    await h.settle(page, 500);
    assert.ok(!page.url().includes("window="), `same session, not a new window: ${page.url()}`);
    assert.deepEqual(await names(page), ["survives navigation"]);
    assert.equal(await h.value(page), "survives navigation");

    // And after a full reload as well.
    await reload(page);
    assert.equal(await h.value(page), "survives navigation");
    void url;
    await context.close();
});

test("a second browser tab gets its own session", async () => {
    const { page, context, url } = await h.openNotepad();
    await page.keyboard.type("tab A");
    const second = await context.newPage();
    await second.goto(url + "notepad");
    await h.editor(second).waitFor({ timeout: 60_000 });
    await h.settle(second, 300);
    assert.match(second.url(), /window=w-/);
    assert.equal(await h.value(second), "");
    await second.close();
    await context.close();
});

test("with session recovery off: nothing is stored, and leaving with unsaved text asks first", async () => {
    const { page, context } = await h.openNotepad();
    await page.keyboard.type("keep me?");
    await page.click(".np-settings-button");
    await page.locator(".np-toggle", { hasText: "Session recovery" }).locator("input").uncheck();
    await h.dialogButton(page, "Close");
    await h.settle(page, 300);
    const stored = await page.evaluate(() => new Promise(resolve => {
        const open = indexedDB.open("sotolabs-notepad");
        open.onsuccess = () => {
            const tx = open.result.transaction(["texts", "sessions"], "readonly");
            const texts = tx.objectStore("texts").count();
            const sessions = tx.objectStore("sessions").count();
            tx.oncomplete = () => { resolve({ texts: texts.result, sessions: sessions.result }); open.result.close(); };
        };
    }));
    assert.deepEqual(stored, { texts: 0, sessions: 0 });

    // In-app navigation prompts.
    await page.click(".np-home-link");
    const leave = page.locator(".np-dialog", { hasText: "session recovery is off" });
    await leave.waitFor();
    await h.dialogButton(page, "Stay");
    assert.ok(page.url().endsWith("/notepad"));
    assert.equal(await h.value(page), "keep me?");

    // Closing the browser tab prompts too (beforeunload).
    const dialog = new Promise(resolve => page.once("dialog", d => { resolve(d.type()); d.dismiss(); }));
    await page.close({ runBeforeUnload: true });
    assert.equal(await dialog, "beforeunload");
    await context.close();
});

test("with recovery off, a reload starts fresh", async () => {
    const { page, context } = await h.openNotepad();
    await page.click(".np-settings-button");
    await page.locator(".np-toggle", { hasText: "Session recovery" }).locator("input").uncheck();
    await h.dialogButton(page, "Close");
    await page.keyboard.type("gone after reload");
    page.on("dialog", d => d.accept());
    await reload(page);
    assert.equal(await h.value(page), "");
    assert.equal(await h.tabs(page).count(), 1);
    await context.close();
});

test("Clear session data removes stored text; theme and preferences persist; Reset restores defaults", async () => {
    const { page, context } = await h.openNotepad();
    // A recently closed tab is kept in storage for "Reopen closed tab".
    await page.keyboard.type("private draft");
    await page.keyboard.press("Control+n");
    await page.locator(".np-tab").first().click();
    await page.keyboard.press("Control+w");
    await h.dialogButton(page, "Don't save");
    await persisted(page);
    await page.click(".np-settings-button");
    await page.locator("label.np-radio", { hasText: "Dark" }).click();
    assert.equal(await page.locator(".np-app").getAttribute("data-theme"), "dark");
    await page.selectOption("#np-font-size", "16");
    await page.locator("button", { hasText: "Clear session data" }).click();
    await h.settle(page, 300);
    const hasDraft = await page.evaluate(() => new Promise(resolve => {
        const open = indexedDB.open("sotolabs-notepad");
        open.onsuccess = () => {
            const req = open.result.transaction("texts").objectStore("texts").getAll();
            req.onsuccess = () => { resolve(req.result.some(r => r.text.includes("private draft"))); open.result.close(); };
        };
    }));
    assert.equal(hasDraft, false);
    await h.dialogButton(page, "Close");
    await page.keyboard.press("Control+Shift+t");
    await page.locator(".np-infobar", { hasText: "no recently closed tabs" }).waitFor();

    await reload(page);
    assert.equal(await page.locator(".np-app").getAttribute("data-theme"), "dark");
    const fontSize = parseFloat(await h.editor(page).evaluate(e => getComputedStyle(e).fontSize));
    assert.ok(Math.abs(fontSize - (16 * 96) / 72) < 0.1, `16pt font (${fontSize}px)`);

    await page.click(".np-settings-button");
    await page.locator("button", { hasText: "Reset preferences" }).click();
    const confirm = page.locator(".np-dialog button", { hasText: "Reset" });
    if (await confirm.count()) await confirm.last().click();
    await h.settle(page, 300);
    assert.equal(await page.locator(".np-app").getAttribute("data-theme"), "system");
    await context.close();
});

test("when browser storage is unavailable the app still works and says recovery is off", async () => {
    const { page, context } = await h.openNotepad({
        init: () => {
            Object.defineProperty(window, "indexedDB", { get() { throw new DOMException("blocked", "SecurityError"); } });
        },
    });
    await page.locator(".np-infobar", { hasText: "Session recovery is unavailable" }).waitFor();
    await page.keyboard.type("still works");
    assert.equal(await h.value(page), "still works");
    await context.close();
});

test("an untitled tab is named after its first words until it is saved", async () => {
    const { page, context } = await h.openNotepad();
    assert.deepEqual(await names(page), ["Untitled"]);

    // Blank lines are skipped and Markdown-style formatting is left out.
    await page.keyboard.type("\n  # Shopping *list*: milk/eggs?\nsecond line");
    await namesAre(page, ["Shopping list milk eggs"]);
    await page.waitForFunction(() => document.title === "*Shopping list milk eggs - Notepad");

    // The name follows the first line as it changes, and falls back when the text is cleared.
    await h.editor(page).press("Control+Home");
    await page.keyboard.press("Shift+ArrowDown");
    await page.keyboard.press("Shift+End");
    await page.keyboard.type("Groceries");
    await namesAre(page, ["Groceries"]);
    await page.keyboard.press("Control+a");
    await page.keyboard.press("Delete");
    await namesAre(page, ["Untitled"]);
    await page.keyboard.type("Trip plan for June, with a lot of extra words after the limit");
    await namesAre(page, ["Trip plan for June, with a lot of extra"]);

    // It survives a reload.
    await persisted(page);
    await reload(page);
    await namesAre(page, ["Trip plan for June, with a lot of extra"]);

    // A name chosen with Rename wins over the text.
    await page.keyboard.press("Control+n");
    await page.keyboard.type("Some idea");
    await namesAre(page, ["Trip plan for June, with a lot of extra", "Some idea"]);
    await page.locator(".np-tab").nth(1).dblclick();
    await page.locator("#np-rename-input").fill("Mine");
    await page.keyboard.press("Enter");
    await namesAre(page, ["Trip plan for June, with a lot of extra", "Mine"]);
    await h.editor(page).press("End");
    await page.keyboard.type(" changed");
    await h.settle(page, 400);
    assert.deepEqual(await names(page), ["Trip plan for June, with a lot of extra", "Mine"]);

    // Saving suggests the temporary name; afterwards the tab shows the real file name.
    await page.locator(".np-tab").nth(0).click();
    await page.keyboard.press("Control+s");
    const saved = "Trip plan for June, with a lot of extra.txt";
    await page.waitForFunction(n => window.__fs.get(n) !== null, saved);
    await namesAre(page, [saved, "Mine"]);
    await page.waitForFunction(n => document.title === n + " - Notepad", saved);
    await h.editor(page).press("Control+Home");
    await page.keyboard.type("New first line\n");
    await h.settle(page, 400);
    assert.deepEqual(await names(page), [saved, "Mine"], "saved files keep their file name");
    await context.close();
});
