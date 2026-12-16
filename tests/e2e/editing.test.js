// Editing, undo/redo, clipboard, status bar, view options, find/replace and Go to line.
const { test, after } = require("node:test");
const assert = require("node:assert/strict");
const h = require("./helpers");

after(h.teardown);

test("typing updates the status bar, Tab inserts a tab, Unicode and emoji are kept", async () => {
    const { page, context, errors } = await h.openNotepad();
    await page.keyboard.type("Hello\nwörld 😀 中文");
    await page.keyboard.press("Tab");
    await page.keyboard.type("end");
    await h.settle(page);
    assert.equal(await h.value(page), "Hello\nwörld 😀 中文\tend");
    const text = await h.status(page).innerText();
    assert.match(text, /Ln 2, Col 16/);
    assert.match(text, /21 characters/);
    assert.match(text, /Windows \(CRLF\)/);
    assert.match(text, /UTF-8/);
    assert.match(text, /100%/);

    await page.keyboard.press("Shift+Home");
    await h.settle(page);
    assert.match(await h.status(page).innerText(), /15 of 21 characters/);
    assert.deepEqual(errors, []);
    await context.close();
});

test("multi-level undo and redo, with menu and keyboard", async () => {
    const { page, context } = await h.openNotepad();
    await page.keyboard.type("one");
    await page.keyboard.press("Enter");
    await page.waitForTimeout(1700); // a pause ends an undo step, like native typing
    await page.keyboard.type("two");
    await page.keyboard.press("Control+z");
    assert.equal(await h.value(page), "one\n");
    await page.keyboard.press("Control+z");
    assert.equal(await h.value(page), "one");
    await page.keyboard.press("Control+y");
    assert.equal(await h.value(page), "one\n");
    await page.keyboard.press("Control+Shift+z");
    assert.equal(await h.value(page), "one\ntwo");
    await h.menu(page, "Edit", "Undo");
    assert.equal(await h.value(page), "one\n");
    await h.menu(page, "Edit", "Redo");
    assert.equal(await h.value(page), "one\ntwo");
    // A new edit clears the redo stack.
    await page.keyboard.press("Control+z");
    await page.keyboard.type("!");
    await page.keyboard.press("Control+y");
    assert.equal(await h.value(page), "one\n!");
    await context.close();
});

test("backspace runs and selections are undone as single steps", async () => {
    const { page, context } = await h.openNotepad();
    await page.keyboard.type("abcdef");
    await page.waitForTimeout(1700);
    for (let i = 0; i < 3; i++) await page.keyboard.press("Backspace");
    assert.equal(await h.value(page), "abc");
    await page.keyboard.press("Control+z");
    assert.equal(await h.value(page), "abcdef");
    await page.keyboard.press("Control+a");
    await page.keyboard.type("X");
    assert.equal(await h.value(page), "X");
    await page.keyboard.press("Control+z");
    assert.equal(await h.value(page), "abcdef");
    await context.close();
});

test("clipboard: cut, copy, paste from menus and the context menu", async () => {
    const { page, context } = await h.openNotepad({ contextOptions: { permissions: ["clipboard-read", "clipboard-write"] } });
    await page.keyboard.type("alpha beta");
    await page.keyboard.press("Home");
    await page.keyboard.press("Shift+ArrowRight");
    await page.keyboard.press("Shift+ArrowRight");
    await page.keyboard.press("Shift+ArrowRight");
    await page.keyboard.press("Shift+ArrowRight");
    await page.keyboard.press("Shift+ArrowRight");
    await h.settle(page);
    await h.menu(page, "Edit", "Cut");
    await h.settle(page);
    assert.equal(await h.value(page), " beta");
    await page.keyboard.press("End");
    await h.menu(page, "Edit", "Paste");
    await h.settle(page);
    assert.equal(await h.value(page), " betaalpha");
    // Paste is undoable.
    await page.keyboard.press("Control+z");
    assert.equal(await h.value(page), " beta");

    // Right-click shows the editor context menu with standard commands.
    await h.editor(page).click({ button: "right" });
    const items = await page.locator(".np-menu [role=menuitem]").allInnerTexts();
    for (const label of ["Undo", "Cut", "Copy", "Paste", "Delete", "Select all"]) {
        assert.ok(items.some(i => i.startsWith(label)), `context menu has ${label}`);
    }
    await page.locator(".np-menu [role=menuitem]", { hasText: "Select all" }).click();
    await h.settle(page);
    assert.match(await h.status(page).innerText(), /5 of 5 characters/);
    await context.close();
});

test("Delete removes a whole emoji; Time/Date (F5) inserts text", async () => {
    const { page, context } = await h.openNotepad();
    await page.keyboard.type("a😀b");
    await page.keyboard.press("Home");
    await page.keyboard.press("ArrowRight");
    await h.menu(page, "Edit", "Delete");
    assert.equal(await h.value(page), "ab");
    await page.keyboard.press("End");
    await page.keyboard.press("F5");
    await h.settle(page);
    const v = await h.value(page);
    assert.match(v, /^ab\d{1,2}:\d{2}/);
    assert.ok(v.length > 8);
    await context.close();
});

test("zoom shortcuts and limits, word wrap and status bar toggles persist", async () => {
    const { page, context, url } = await h.openNotepad();
    await page.keyboard.press("Control+=");
    await page.keyboard.press("Control+=");
    await h.settle(page);
    assert.match(await h.status(page).innerText(), /120%/);
    await page.keyboard.press("Control+-");
    await h.settle(page);
    assert.match(await h.status(page).innerText(), /110%/);
    for (let i = 0; i < 12; i++) await page.keyboard.press("Control+-");
    await h.settle(page);
    assert.match(await h.status(page).innerText(), /25%/);
    await page.keyboard.press("Control+0");
    await h.settle(page);
    assert.match(await h.status(page).innerText(), /100%/);
    // Ctrl+wheel zooms the text, not the page.
    const box = await h.editor(page).boundingBox();
    await page.mouse.move(box.x + 50, box.y + 50);
    await page.keyboard.down("Control");
    await page.mouse.wheel(0, -100);
    await page.keyboard.up("Control");
    await page.waitForFunction(() => /110%/.test(document.querySelector(".np-statusbar").textContent));
    assert.equal(await page.evaluate(() => window.visualViewport.scale), 1);
    await page.keyboard.press("Control+0");
    await page.keyboard.press("Control+=");
    await h.settle(page);

    assert.equal(await h.editor(page).getAttribute("wrap"), "soft");
    await h.menu(page, "View", "Word wrap");
    await h.settle(page);
    assert.equal(await h.editor(page).getAttribute("wrap"), "off");

    await h.menu(page, "View", "Status bar");
    await h.settle(page);
    assert.equal(await h.status(page).count(), 0);

    await page.reload();
    await h.editor(page).waitFor();
    await h.settle(page, 300);
    assert.equal(await h.editor(page).getAttribute("wrap"), "off");
    assert.equal(await h.status(page).count(), 0);
    await h.menu(page, "View", "Status bar");
    await h.settle(page);
    assert.match(await h.status(page).innerText(), /110%/);
    void url;
    await context.close();
});

test("find: counts, next/previous, match case, wrap around, no results", async () => {
    const { page, context } = await h.openNotepad();
    await page.keyboard.type("Apple apple APPLE\nbanana apple");
    await page.keyboard.press("Control+Home");
    await page.keyboard.press("Control+f");
    await page.locator(".np-find").waitFor();
    await page.keyboard.type("apple");
    const findStatus = page.locator(".np-find-status");
    await page.waitForFunction(() => /1 of 4/.test(document.querySelector(".np-find-status")?.textContent ?? ""));
    await page.keyboard.press("Enter");
    await page.waitForFunction(() => /2 of 4/.test(document.querySelector(".np-find-status").textContent));
    await page.keyboard.press("Shift+Enter");
    await page.waitForFunction(() => /1 of 4/.test(document.querySelector(".np-find-status").textContent));
    await page.keyboard.press("Shift+F3"); // wraps to the last match
    await page.waitForFunction(() => /4 of 4/.test(document.querySelector(".np-find-status").textContent));
    assert.match(await findStatus.innerText(), /wrapped/);

    // The active match is highlighted while focus stays in the find box.
    assert.equal(await page.locator(".np-mirror.np-visible mark").innerText(), "apple");

    await page.click('button[aria-label="Search options"]');
    await page.locator("label", { hasText: "Match case" }).click();
    await page.locator(".np-find-input").first().fill("APPLE");
    await page.waitForFunction(() => /1 of 1/.test(document.querySelector(".np-find-status").textContent));

    await page.locator("label", { hasText: "Wrap around" }).click();
    await page.keyboard.press("F3");
    await page.waitForFunction(() => /No more results/.test(document.querySelector(".np-find-status").textContent));

    await page.locator(".np-find-input").first().fill("zzz");
    await page.waitForFunction(() => /Can't find/.test(document.querySelector(".np-find-status").textContent));

    // Special characters are literal, not regular expressions.
    await page.keyboard.press("Escape");
    await h.editor(page).press("Control+End");
    await page.keyboard.type(" a.*b");
    await page.keyboard.press("Control+Home"); // wrap around is still off
    await page.keyboard.press("Control+f");
    await page.locator(".np-find-input").first().fill(".*");
    await page.waitForFunction(() => /1 of 1/.test(document.querySelector(".np-find-status").textContent));
    await context.close();
});

test("replace one, replace all (undoable as one step), multiline document", async () => {
    const { page, context } = await h.openNotepad();
    await page.keyboard.type("cat dog\ncat bird\nCAT");
    await page.keyboard.press("Control+Home");
    await page.keyboard.press("Control+h");
    await page.locator(".np-replace-row").waitFor();
    await page.locator(".np-find-input").first().fill("cat");
    await page.locator(".np-replace-row input").fill("lion");
    await page.waitForFunction(() => /1 of 3/.test(document.querySelector(".np-find-status")?.textContent ?? ""));
    await page.click("button:has-text('Replace'):not(:has-text('all'))");
    await h.settle(page, 300);
    assert.equal(await h.value(page), "lion dog\ncat bird\nCAT");
    await page.click("button:has-text('Replace all')");
    await page.waitForFunction(() => /Replaced 2 occurrences/.test(document.querySelector(".np-find-status").textContent));
    assert.equal(await h.value(page), "lion dog\nlion bird\nlion");
    await page.keyboard.press("Escape");
    await h.editor(page).focus();
    await page.keyboard.press("Control+z");
    assert.equal(await h.value(page), "lion dog\ncat bird\nCAT");
    await page.keyboard.press("Control+z");
    assert.equal(await h.value(page), "cat dog\ncat bird\nCAT");
    await context.close();
});

test("go to line: shows totals, validates, moves the caret on logical lines with word wrap", async () => {
    const { page, context } = await h.openNotepad({ viewport: { width: 500, height: 600 } });
    const long = "word ".repeat(200);
    await page.keyboard.insertText(`${long}\nsecond\nthird`);
    await page.keyboard.press("Control+g");
    const input = page.locator("#np-goto-input");
    await input.waitFor();
    assert.match(await page.locator("#np-goto-help").innerText(), /line 3 of 3/);
    await input.fill("9");
    await page.keyboard.press("Enter");
    assert.match(await page.locator("#np-goto-help").innerText(), /beyond the total number of lines \(3\)/);
    await input.fill("abc");
    await page.keyboard.press("Enter");
    assert.match(await page.locator("#np-goto-help").innerText(), /whole number/);
    await input.fill("2");
    await page.keyboard.press("Enter");
    await h.settle(page, 300);
    assert.match(await h.status(page).innerText(), /Ln 2, Col 1/);
    assert.equal(await page.evaluate(() => document.activeElement.classList.contains("np-textarea")), true);
    // Escape cancels.
    await page.keyboard.press("Control+g");
    await input.waitFor();
    await page.keyboard.press("Escape");
    assert.equal(await page.locator(".np-dialog").count(), 0);
    await context.close();
});
