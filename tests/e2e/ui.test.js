// Site integration, layout, keyboard access, themes, mobile and safety of rendered text.
const { test, after } = require("node:test");
const assert = require("node:assert/strict");
const h = require("./helpers");

after(h.teardown);

test("the rest of the site still works and links to Notepad", async () => {
    const { url, browser } = await h.setup();
    const context = await browser.newContext();
    const page = await context.newPage();
    const errors = [];
    page.on("pageerror", e => errors.push(e.message));
    page.on("console", m => {
        if (m.type() === "error" && !/status of 404/.test(m.text())) errors.push(m.text());
    });

    await page.goto(url);
    await page.locator("h1").first().waitFor({ timeout: 60_000 });
    await page.locator("a.nav-link[href='notepad']").waitFor();
    assert.ok(await page.locator("main a[href='notepad'], article a[href='notepad']").count() >= 1, "home page lists Notepad");

    await page.click("a.nav-link[href='calculator']");
    await page.locator(".calculator").waitFor();
    await page.locator(".calculator").focus();
    await page.keyboard.type("2+3=");
    assert.match(await page.locator(".calculator .display").innerText(), /^5$/);

    await page.click("a.nav-link[href='rocket-hop']");
    await page.locator(".game svg").waitFor();

    await page.click("a.nav-link[href='csv-explorer']");
    await page.locator("h1", { hasText: "CSV Explorer" }).waitFor();

    await page.click("a.nav-link[href='notepad']");
    await h.editor(page).waitFor();
    // Notepad replaces the site layout: no sidebar, and the app fills the window without scrolling.
    assert.equal(await page.locator(".sidebar").count(), 0);
    const overflow = await page.evaluate(() => ({
        x: document.documentElement.scrollWidth > window.innerWidth,
        y: document.documentElement.scrollHeight > window.innerHeight,
    }));
    assert.deepEqual(overflow, { x: false, y: false });

    await page.click(".np-home-link");
    await page.locator("a.nav-link[href='calculator']").waitFor();
    assert.deepEqual(errors, []);
    await context.close();
});

test("deep link to /SotoLabs/notepad loads directly (404.html fallback) and sets the title", async () => {
    const { page, context, errors } = await h.openNotepad();
    assert.equal(await page.title(), "Untitled - Notepad");
    await page.keyboard.type("a");
    await page.waitForFunction(() => document.title === "*Untitled - Notepad");
    assert.equal(await h.editor(page).getAttribute("spellcheck"), "true");
    assert.deepEqual(errors, []);
    await context.close();
});

test("menus work from the keyboard: F10, arrows, Enter and Escape", async () => {
    const { page, context } = await h.openNotepad();
    // F10 opens the File menu with the keyboard focus in it; arrows move between menus.
    await page.keyboard.press("F10");
    const menu = page.locator(".np-menu[role=menu]");
    await menu.waitFor();
    assert.equal(await menu.getAttribute("aria-label"), "File");
    await page.waitForFunction(() => document.activeElement?.getAttribute("role") === "menu");
    await page.keyboard.press("ArrowRight");
    await page.waitForFunction(() => document.querySelector(".np-menu[role=menu]")?.getAttribute("aria-label") === "Edit");
    assert.equal(await page.locator(".np-menubar-item[aria-expanded=true]").innerText(), "Edit");
    // Type-ahead jumps to "Go to line", Enter runs it.
    await page.keyboard.press("g");
    await page.keyboard.press("Enter");
    await page.locator("#np-goto-input").waitFor();
    await page.keyboard.press("Escape");
    await page.waitForFunction(() => document.activeElement?.classList.contains("np-textarea"));

    await page.keyboard.press("F10");
    await menu.waitFor();
    await page.keyboard.press("ArrowLeft"); // wraps around to View
    await page.waitForFunction(() => document.querySelector(".np-menu[role=menu]")?.getAttribute("aria-label") === "View");
    await page.keyboard.press("Escape");
    await page.keyboard.press("Escape");
    await page.waitForFunction(() => document.activeElement?.classList.contains("np-textarea"));
    await context.close();
});

test("accessibility structure: landmarks, roles and names", async () => {
    const { page, context } = await h.openNotepad();
    const snapshot = await page.evaluate(() => ({
        menubar: !!document.querySelector("[role=menubar][aria-label]"),
        tablist: !!document.querySelector("[role=tablist][aria-label]"),
        tab: document.querySelector("[role=tab][aria-selected=true]")?.getAttribute("aria-controls"),
        editorLabel: document.querySelector("textarea.np-textarea:not([hidden])")?.getAttribute("aria-label"),
        // A labelled footer landmark, not a live region (that would announce every caret move).
        status: document.querySelector("footer.np-statusbar")?.getAttribute("aria-label") === "Status bar",
        lang: document.documentElement.lang,
        buttonsWithoutName: [...document.querySelectorAll(".np-app button")]
            .filter(b => !b.closest("[aria-hidden=true]") && !(b.textContent.trim() || b.getAttribute("aria-label") || b.getAttribute("title"))).length,
    }));
    assert.equal(snapshot.menubar, true);
    assert.equal(snapshot.tablist, true);
    assert.equal(snapshot.tab, "np-editor-panel");
    assert.ok(snapshot.editorLabel, "editor has an accessible name");
    assert.equal(snapshot.status, true);
    assert.ok(snapshot.lang);
    assert.equal(snapshot.buttonsWithoutName, 0);
    await context.close();
});

test("dark mode follows the system setting; the Light theme overrides it", async () => {
    const { page, context } = await h.openNotepad({ contextOptions: { colorScheme: "dark" } });
    const background = () => page.locator(".np-editor-area").evaluate(e => getComputedStyle(e).backgroundColor);
    const luminance = c => { const [r, g, b] = c.match(/\d+/g).map(Number); return (r + g + b) / 3; };
    assert.ok(luminance(await background()) < 80, "dark background");
    await page.click(".np-settings-button");
    await page.locator("label.np-radio", { hasText: "Light" }).click();
    await h.dialogButton(page, "Close");
    assert.ok(luminance(await background()) > 200, "light background");
    await context.close();
});

test("phone-sized screen: no horizontal scrolling, menus fit, typing works", async () => {
    const { page, context } = await h.openNotepad({ viewport: { width: 390, height: 844 }, contextOptions: { hasTouch: true, isMobile: true } });
    await page.keyboard.type("phone");
    assert.equal(await h.value(page), "phone");
    const wide = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
    assert.equal(wide, false);
    await page.locator(".np-menubar-item", { hasText: "View" }).tap();
    const box = await page.locator(".np-menu").boundingBox();
    assert.ok(box.x >= 0 && box.x + box.width <= 390, `menu inside the screen (${JSON.stringify(box)})`);
    await page.keyboard.press("Escape");
    await page.click(".np-settings-button");
    const dialog = await page.locator(".np-dialog").boundingBox();
    assert.ok(dialog.width <= 390 && dialog.height <= 844);
    await context.close();
});

test("file names and contents are shown as text, never as HTML", async () => {
    const { page, context } = await h.openNotepad();
    const name = "<img src=x onerror=window.__xss=1>.txt";
    await h.putFile(page, name, Buffer.from("<script>window.__xss=2</script>"));
    await h.openFiles(page, name);
    assert.equal(await page.locator(".np-tab-name").last().innerText(), name);
    assert.equal(await page.locator(".np-app img").count(), 0);
    await page.keyboard.press("Control+w");
    await h.settle(page, 300);
    assert.equal(await page.evaluate(() => window.__xss), undefined);
    await context.close();
});

test("New window opens a separate Notepad window with its own session", async () => {
    const { page, context } = await h.openNotepad();
    const popup = context.waitForEvent("page");
    await page.keyboard.press("Control+Shift+n");
    const win = await popup;
    await h.editor(win).waitFor({ timeout: 60_000 });
    assert.match(win.url(), /\/SotoLabs\/notepad\?window=w-[a-z0-9]+/);
    await win.keyboard.type("other window");
    assert.equal(await h.value(page), "");
    await context.close();
});
