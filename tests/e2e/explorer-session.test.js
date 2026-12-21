// File Explorer tabs, session restore, dual pane, view modes, settings persistence and permission
// revocation after a reload.
//
// NOTE: the native OS directory picker and real permission prompts are NOT exercised. The
// explorer-fs-mock.js init script serves generated fixture folders from the Origin Private File
// System through a mocked window.showDirectoryPicker, and fakes queryPermission/requestPermission
// (window.__explorer.permission / requestResult) to simulate a browser revoking access.
const { test, after } = require("node:test");
const assert = require("node:assert/strict");
const x = require("./explorer-helpers");
const { teardown } = require("./helpers");

after(teardown);

const FILES = {
    "alpha/a1.txt": "a1\n",
    "alpha/a2.txt": "a2\n",
    "beta/b1.txt": "b1\n",
    "gamma/g1.txt": "g1\n",
    "gamma/sub/g2.txt": "g2\n",
    "top.md": "# top\n",
};

const tabTitles = async page => (await page.locator(".sx-tab .sx-tab-title").allInnerTexts()).map(s => s.trim());
const activeTabTitle = async page => (await page.locator(".sx-tab.sx-on .sx-tab-title").innerText()).trim();

async function waitTabs(page, titles, active) {
    await page.waitForFunction(([t, a]) => {
        const got = [...document.querySelectorAll(".sx-tab .sx-tab-title")].map(e => e.textContent.trim());
        const on = document.querySelector(".sx-tab.sx-on .sx-tab-title")?.textContent.trim();
        return JSON.stringify(got) === JSON.stringify(t) && (a === undefined || on === a);
    }, [titles, active]).catch(async e => {
        throw new Error(`tabs: expected ${JSON.stringify(titles)} (active ${active}), got ${JSON.stringify(await tabTitles(page))} (active ${await activeTabTitle(page)})\n${e.message}`);
    });
}

/** Reads a document the app keeps in its IndexedDB key-value store. */
async function stored(page, key) {
    return page.evaluate(async k => {
        const db = await import(new URL("js/explorer/db.js", document.baseURI).href);
        return db.kvGet(k);
    }, key);
}

/** Polls until the stored document satisfies the predicate (Blazor saves after a short debounce). */
async function waitStored(page, key, predicate, what) {
    const deadline = Date.now() + 10_000;
    let value;
    while (Date.now() < deadline) {
        value = await stored(page, key);
        if (value && predicate(value)) return value;
        await x.settle(page, 200);
    }
    throw new Error(`${what}: stored "${key}" is ${value}`);
}

/** Waits until the app has written its workspace (tabs) and it mentions every given string. */
async function waitWorkspaceSaved(page, ...mentions) {
    return waitStored(page, "workspace", ws => mentions.every(m => ws.includes(m)), "workspace saved");
}

async function go(page, address) {
    await page.keyboard.press("Control+l");
    await page.locator(".sx-address-input").fill(address);
    await page.keyboard.press("Enter");
}

async function open(options) {
    const s = await x.openExplorer(options);
    await x.build(s.page, "ws", FILES);
    await x.addLocation(s.page, "ws");
    return s;
}

test("mocked picker: tabs — new (Ctrl+T / Alt+T), switch, close, reopen closed, and restore after reload", async () => {
    const { page, context, errors } = await open();
    await waitTabs(page, ["ws"], "ws");

    await go(page, "alpha");
    await x.waitCrumbs(page, ["ws", "alpha"]);
    await page.keyboard.press("Control+t");
    await waitTabs(page, ["alpha", "alpha"], "alpha");
    await go(page, "../beta");
    await x.waitCrumbs(page, ["ws", "beta"]);
    await waitTabs(page, ["alpha", "beta"], "beta");

    await page.keyboard.press("Alt+t");
    await waitTabs(page, ["alpha", "beta", "beta"]);
    await go(page, "ws/gamma/sub");
    await waitTabs(page, ["alpha", "beta", "sub"], "sub");
    await x.waitRows(page, ["g2.txt"]);

    // Switching: Alt+PageUp / Alt+PageDown / Ctrl+Tab and clicking a tab.
    await page.keyboard.press("Alt+PageUp");
    await waitTabs(page, ["alpha", "beta", "sub"], "beta");
    await x.waitCrumbs(page, ["ws", "beta"]);
    await page.keyboard.press("Control+Tab");
    await waitTabs(page, ["alpha", "beta", "sub"], "sub");
    await page.locator(".sx-tab", { hasText: "alpha" }).click();
    await waitTabs(page, ["alpha", "beta", "sub"], "alpha");
    await x.waitRows(page, ["a1.txt", "a2.txt"]);
    // Each tab keeps its own history.
    assert.equal(await page.getByRole("button", { name: "Back", exact: true }).isEnabled(), true);

    // Close the "beta" tab, then reopen it.
    await page.keyboard.press("Alt+PageDown");
    await waitTabs(page, ["alpha", "beta", "sub"], "beta");
    await page.locator(".sx-list").first().focus();
    await page.keyboard.press("Control+w");
    await waitTabs(page, ["alpha", "sub"], "sub");
    // Ctrl+Shift+T reopens it (next to the active tab) at the folder it showed.
    await page.keyboard.press("Control+Shift+t");
    await waitTabs(page, ["alpha", "sub", "beta"], "beta");
    await x.waitCrumbs(page, ["ws", "beta"]);
    await x.waitRows(page, ["b1.txt"]);

    // Close via the tab's close button too.
    await page.locator(".sx-tab", { hasText: "sub" }).locator(".sx-tab-close").click();
    await waitTabs(page, ["alpha", "beta"], "beta");
    await page.keyboard.press("Control+Shift+t");
    await waitTabs(page, ["alpha", "beta", "sub"], "sub");
    await x.waitCrumbs(page, ["ws", "gamma", "sub"]);

    // Reload in the same browser context: tabs, their folders and the active tab come back.
    await page.locator(".sx-tab", { hasText: "beta" }).click();
    await waitTabs(page, ["alpha", "beta", "sub"], "beta");
    await waitWorkspaceSaved(page, "alpha", "beta", "gamma/sub");
    await x.reload(page);
    await waitTabs(page, ["alpha", "beta", "sub"], "beta");
    await x.waitCrumbs(page, ["ws", "beta"]);
    await x.waitRows(page, ["b1.txt"]);
    await page.locator(".sx-tab", { hasText: "sub" }).click();
    await x.waitCrumbs(page, ["ws", "gamma", "sub"]);
    await x.waitRows(page, ["g2.txt"]);

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: dual pane (Ctrl+\\, Tab) and details / list / grid / column views render", async () => {
    const { page, context, errors } = await open();
    const root = ["alpha", "beta", "gamma", "top.md"];
    await x.waitRows(page, root);
    const viewPressed = name => page.getByRole("button", { name: `${name} view`, exact: true });

    // Details: header with columns.
    assert.equal(await viewPressed("Details").getAttribute("aria-pressed"), "true");
    assert.ok((await page.locator(".sx-list.sx-mode-details .sx-header .sx-hcell").count()) >= 3);

    await page.keyboard.press("Control+Alt+2");
    await page.locator(".sx-pane-active .sx-list.sx-mode-list").waitFor();
    await x.waitRows(page, root);
    assert.equal(await viewPressed("List").getAttribute("aria-pressed"), "true");

    await page.keyboard.press("Control+Alt+3");
    await page.locator(".sx-pane-active .sx-list.sx-mode-grid").waitFor();
    await x.waitRows(page, root);
    assert.equal(await page.locator(".sx-pane-active .sx-tile").count(), 4);
    // Arrow keys move through the grid.
    await page.keyboard.press("ArrowRight");
    await x.waitCursor(page, "beta");

    await page.keyboard.press("Control+Alt+4");
    await page.locator(".sx-pane-active .sx-columns").waitFor();
    await x.waitRows(page, root);
    await page.keyboard.type("gam");
    await x.waitCursor(page, "gamma");
    await page.keyboard.press("ArrowRight");
    await x.waitCrumbs(page, ["ws", "gamma"]);
    // The parent folder stays visible as a column with "gamma" highlighted.
    await page.locator(".sx-pane-active .sx-column.sx-ancestor .sx-row.sx-trail", { hasText: "gamma" }).waitFor();
    await x.waitRows(page, ["sub", "g1.txt"]);

    await page.keyboard.press("Control+Alt+1");
    await page.locator(".sx-pane-active .sx-list.sx-mode-details").waitFor();
    await x.waitRows(page, ["sub", "g1.txt"]);

    // Dual pane: two independent panes, Tab switches between them.
    await page.keyboard.press("Control+\\");
    await page.locator(".sx-panes.sx-dual").waitFor();
    assert.equal(await page.locator(".sx-pane").count(), 2);
    assert.equal(await page.getByRole("button", { name: "Dual pane", exact: true }).getAttribute("aria-pressed"), "true");
    const activeIndex = async () => page.locator(".sx-pane.sx-pane-active").getAttribute("data-pane");
    const first = await activeIndex();
    await page.keyboard.press("Tab");
    await page.waitForFunction(f => document.querySelector(".sx-pane.sx-pane-active")?.getAttribute("data-pane") !== f, first);
    const second = await activeIndex();
    await page.waitForFunction(p => document.activeElement?.closest(".sx-pane")?.getAttribute("data-pane") === p, second);
    // Navigate only the now-active pane.
    await go(page, "ws/alpha");
    await x.waitCrumbs(page, ["ws", "alpha"]);
    await x.waitRows(page, ["a1.txt", "a2.txt"]);
    const otherPane = page.locator(`.sx-pane[data-pane="${first}"]`);
    assert.deepEqual((await otherPane.locator(".sx-list [role=option] .sx-name").allInnerTexts()).map(s => s.trim()), ["sub", "g1.txt"]);
    assert.match(await otherPane.getAttribute("aria-label"), /gamma/);
    await page.keyboard.press("Tab");
    await page.waitForFunction(f => document.querySelector(".sx-pane.sx-pane-active")?.getAttribute("data-pane") === f, first);
    await x.waitCrumbs(page, ["ws", "gamma"]);

    await page.keyboard.press("Control+\\");
    await page.locator(".sx-panes.sx-dual").waitFor({ state: "detached" });
    assert.equal(await page.locator(".sx-pane").count(), 1);

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: the settings dialog (Ctrl+,) changes the theme and it persists after reload", async () => {
    const { page, context, errors } = await open({ contextOptions: { colorScheme: "light" } });
    const app = page.locator(".sx-app");
    assert.match(await app.getAttribute("class"), /\bsx-light\b/);

    await page.keyboard.press("Control+,");
    const dialog = page.locator(".sx-dialog.sx-settings");
    await dialog.waitFor();
    await dialog.getByLabel("Theme").selectOption({ label: "Dark" });
    await page.waitForFunction(() => document.querySelector(".sx-app")?.classList.contains("sx-dark"));
    await page.keyboard.press("Escape");
    await dialog.waitFor({ state: "detached" });

    // Settings are saved to localStorage.
    const settings = await page.evaluate(() => localStorage.getItem("sotolabs.explorer.settings"));
    assert.match(settings ?? "", /"theme"\s*:\s*"Dark"/i);
    await x.reload(page);
    assert.match(await app.getAttribute("class"), /\bsx-dark\b/);

    // And back to light through the dialog.
    await page.keyboard.press("Control+,");
    await dialog.waitFor();
    assert.equal(await dialog.getByLabel("Theme").inputValue(), "Dark");
    await dialog.getByLabel("Theme").selectOption({ label: "Light" });
    await page.waitForFunction(() => document.querySelector(".sx-app")?.classList.contains("sx-light"));
    await dialog.getByRole("button", { name: "Close", exact: true }).click();
    await dialog.waitFor({ state: "detached" });

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked permissions: after a reload with permission revoked the location asks to reconnect; reconnecting restores browsing", async () => {
    const { page, context, errors } = await open();
    await go(page, "gamma");
    await x.waitCrumbs(page, ["ws", "gamma"]);
    await x.waitRows(page, ["sub", "g1.txt"]);
    await waitWorkspaceSaved(page, "gamma");

    // From the next page load on, the browser reports read permission as "prompt" (as Chrome does after a restart).
    await context.addInitScript(() => { window.__explorer.permission = "prompt"; });
    await x.reload(page);
    assert.equal(await page.evaluate(() => window.__explorer.permission), "prompt");

    const banner = page.locator(".sx-pane-active .sx-banner-warn");
    await banner.waitFor();
    assert.match(await banner.innerText(), /ws needs read permission again/);
    const reconnect = banner.getByRole("button", { name: "Reconnect", exact: true });
    await reconnect.waitFor();
    await page.locator(".sx-sidebar .sx-node-mount", { hasText: "ws" }).locator(".sx-badge", { hasText: "Reconnect" }).waitFor();
    assert.deepEqual(await x.rows(page), [], "nothing is listed without permission");
    assert.deepEqual(await x.crumbs(page), ["ws", "gamma"], "the restored location is kept");
    const palette = await x.palette(page, "reconnect");
    assert.ok(palette.includes("Reconnect this location"), JSON.stringify(palette));
    await x.closePalette(page);

    // The user declines the prompt: still in the reconnect state, with a message.
    await page.evaluate(() => { window.__explorer.requestResult = "denied"; });
    await reconnect.click();
    await page.locator(".sx-toast", { hasText: "Read access was not granted." }).waitFor();
    await banner.waitFor();
    assert.deepEqual(await x.rows(page), []);

    // The user allows it (a click is a user gesture): browsing works again.
    await page.evaluate(() => { window.__explorer.requestResult = "granted"; });
    await reconnect.click();
    await page.locator(".sx-toast", { hasText: "Reconnected “ws”." }).waitFor();
    await banner.waitFor({ state: "detached" });
    await x.waitRows(page, ["sub", "g1.txt"]);
    await page.locator(".sx-pane-active .sx-list").focus();
    await page.keyboard.press("Enter");
    await x.waitCrumbs(page, ["ws", "gamma", "sub"]);
    await x.waitRows(page, ["g2.txt"]);
    const requests = await page.evaluate(() => window.__explorer.pickerCalls.length);
    assert.equal(requests, 0, "reconnecting did not need the folder picker");

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: with “Restore tabs” off, a reload starts at the Locations view and it lists the saved locations", async () => {
    const { page, context, errors } = await open();
    await go(page, "beta");
    await x.waitCrumbs(page, ["ws", "beta"]);

    await page.keyboard.press("Control+,");
    const dialog = page.locator(".sx-dialog.sx-settings");
    await dialog.waitFor();
    await dialog.getByRole("button", { name: "Navigation", exact: true }).click();
    const restore = dialog.getByLabel("Restore tabs and folders after reload");
    assert.equal(await restore.isChecked(), true);
    await restore.uncheck();
    await page.waitForFunction(() => /"restoreTabs"\s*:\s*false/i.test(localStorage.getItem("sotolabs.explorer.settings") ?? ""));
    await page.keyboard.press("Escape");
    await dialog.waitFor({ state: "detached" });

    await x.reload(page);
    await page.locator(".sx-crumbs .sx-crumb-current", { hasText: "Locations" }).waitFor();
    // The saved location is listed (not “No locations”), and opens with Enter.
    await x.waitRows(page, ["ws"]);
    assert.match(await x.activePane(page).locator(".sx-row").first().innerText(), /Connected \(read-only\)/);
    await page.locator(".sx-pane-active .sx-list").focus();
    await page.keyboard.press("Enter");
    await x.waitCrumbs(page, ["ws"]);
    await x.waitRows(page, ["alpha", "beta", "gamma", "top.md"]);

    await x.assertClean(page, errors);
    await context.close();
});
