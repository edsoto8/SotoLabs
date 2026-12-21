// File Explorer: adding a location, keyboard browsing, address bar, command palette, Quick Open,
// bookmarks, the read-only command surface and typing in text fields.
//
// NOTE: the native OS directory picker and real permission prompts are NOT exercised. The
// explorer-fs-mock.js init script makes window.showDirectoryPicker return generated fixture
// folders stored in the Origin Private File System, so the app reads real
// FileSystemDirectoryHandle objects, but no OS dialog or browser permission UI is involved.
const { test, after } = require("node:test");
const assert = require("node:assert/strict");
const x = require("./explorer-helpers");
const { teardown } = require("./helpers");

after(teardown);

const DEMO = {
    "README.md": "# Demo\n\nSome text.\n",
    "src/Program.cs": "using System;\nclass P { static void Main() { } }\n// TODO: thing\n",
    "src/Util.cs": "namespace X;\npublic static class Util { }\n",
    "src/deep/Inner.txt": "inner text\n",
    "docs/guide.md": "# Guide\n",
    "notes/note-0.txt": "note 0\n",
    "notes/note-1.txt": "note 1\n",
    "notes/hidden-gem.txt": "a gem\n",
};

async function demo(options) {
    const s = await x.openExplorer(options);
    await x.build(s.page, "demo", DEMO);
    await x.addLocation(s.page, "demo");
    return s;
}

test("mocked picker: Ctrl+O adds a location; arrows, Enter, Backspace, Alt+Up and Alt+Left/Right browse it", async () => {
    const { page, context, errors } = await demo();
    const { pickerCalls } = await page.evaluate(() => window.__explorer);
    assert.equal(pickerCalls.length, 1);
    assert.equal(pickerCalls[0].mode, "read", "the picker is asked for read-only access");

    assert.deepEqual(await x.crumbs(page), ["demo"]);
    await x.waitRows(page, ["docs", "notes", "src", "README.md"]);
    assert.equal(await x.cursor(page), "docs");
    assert.equal((await x.activeElement(page)).region, "list", "the file list has focus after adding");
    await page.locator(".sx-sidebar .sx-node-mount", { hasText: "demo" }).waitFor();

    // Arrow keys move the cursor; Enter opens the folder under it.
    await x.keys(page, "ArrowDown", "ArrowDown");
    await x.waitCursor(page, "src");
    await page.keyboard.press("Enter");
    await x.waitCrumbs(page, ["demo", "src"]);
    await x.waitRows(page, ["deep", "Program.cs", "Util.cs"]);
    await page.keyboard.press("Enter");
    await x.waitCrumbs(page, ["demo", "src", "deep"]);
    await x.waitRows(page, ["Inner.txt"]);

    // Backspace and Alt+Up go to the parent and put the cursor on the folder we came from.
    await page.keyboard.press("Backspace");
    await x.waitCrumbs(page, ["demo", "src"]);
    await x.waitCursor(page, "deep");
    await page.keyboard.press("Alt+ArrowUp");
    await x.waitCrumbs(page, ["demo"]);
    await x.waitCursor(page, "src");

    // History: demo → src → deep → src → demo.
    await page.keyboard.press("Alt+ArrowLeft");
    await x.waitCrumbs(page, ["demo", "src"]);
    await page.keyboard.press("Alt+ArrowLeft");
    await x.waitCrumbs(page, ["demo", "src", "deep"]);
    await page.keyboard.press("Alt+ArrowRight");
    await x.waitCrumbs(page, ["demo", "src"]);
    assert.equal(await page.getByRole("button", { name: "Forward", exact: true }).isEnabled(), true);

    // Type-to-find in the list.
    await page.keyboard.press("Alt+ArrowUp");
    await x.waitCrumbs(page, ["demo"]);
    await page.keyboard.type("no");
    await x.waitCursor(page, "notes");
    await page.keyboard.press("Enter");
    await x.waitRows(page, ["hidden-gem.txt", "note-0.txt", "note-1.txt"]);

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: address bar (Ctrl+L) navigates by relative and location paths, rejects paths above the root", async () => {
    const { page, context, errors } = await demo();
    await page.keyboard.press("Control+l");
    const input = page.locator(".sx-address-input");
    await input.waitFor();
    await page.waitForFunction(() => document.activeElement?.classList.contains("sx-address-input"));
    assert.equal(await input.inputValue(), "demo/");

    // Relative to the current folder; suggestions list subfolders.
    await page.keyboard.type("sr");
    await page.locator("#sx-address-suggestions [role=option]", { hasText: "src" }).waitFor();
    await page.keyboard.type("c/deep");
    await page.keyboard.press("Enter");
    await x.waitCrumbs(page, ["demo", "src", "deep"]);
    await x.waitRows(page, ["Inner.txt"]);
    await page.waitForFunction(() => document.activeElement?.closest("[data-region]")?.getAttribute("data-region") === "list");

    // ".." works; starting with the location name works from anywhere.
    await page.keyboard.press("Control+l");
    await input.waitFor();
    await input.fill("../../docs");
    await input.press("Enter");
    await x.waitCrumbs(page, ["demo", "docs"]);
    await x.waitRows(page, ["guide.md"]);

    await page.keyboard.press("Control+l");
    await input.fill("demo/notes");
    await input.press("Enter");
    await x.waitCrumbs(page, ["demo", "notes"]);

    // Leaving the mounted root is refused with a message; Escape cancels editing.
    await page.keyboard.press("Control+l");
    await input.fill("../..");
    await input.press("Enter");
    await page.locator(".sx-address-error", { hasText: "above the location's root" }).waitFor();
    await input.press("Escape");
    await input.waitFor({ state: "detached" });
    assert.deepEqual(await x.crumbs(page), ["demo", "notes"]);

    // Clicking a breadcrumb segment navigates there.
    await page.locator(".sx-crumbs .sx-crumb", { hasText: "demo" }).click();
    await x.waitCrumbs(page, ["demo"]);

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: command palette finds “tog pre”, Enter toggles the preview pane and focus returns to the list", async () => {
    const { page, context, errors } = await demo();
    const previewButton = page.getByRole("button", { name: "Preview pane", exact: true });
    const before = await previewButton.getAttribute("aria-pressed");
    const hadPreview = await page.locator(".sx-main > .sx-resizer[aria-label='Resize preview']").count();
    assert.equal(hadPreview > 0, before === "true");

    const titles = await x.palette(page, "tog pre");
    assert.equal(titles[0], "Toggle preview pane");
    await page.keyboard.press("Enter");
    await page.locator(".sx-palette").waitFor({ state: "detached" });
    await page.waitForFunction(b => document.querySelector("[aria-label='Preview pane']")?.getAttribute("aria-pressed") !== b, before);
    assert.equal(await page.locator(".sx-main > .sx-resizer[aria-label='Resize preview']").count() > 0, before !== "true");
    await page.waitForFunction(() => document.activeElement?.closest("[data-region]")?.getAttribute("data-region") === "list");

    // The list still reacts to keys, i.e. focus really is back.
    await page.keyboard.press("ArrowDown");
    await x.waitCursor(page, "notes");

    // And back again.
    await x.palette(page, "tog pre");
    await page.keyboard.press("Enter");
    await page.waitForFunction(b => document.querySelector("[aria-label='Preview pane']")?.getAttribute("aria-pressed") === b, before);

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: Quick Open (Ctrl+P) finds a file in a folder that was never opened once the location is indexed", async () => {
    const { page, context, errors } = await demo();
    // addLocation waited for the automatic index ("Indexed N entries").
    assert.deepEqual(await x.crumbs(page), ["demo"]);
    const titles = await x.palette(page, "inner", "Control+p");
    assert.ok(titles.includes("Inner.txt"), `Quick Open lists Inner.txt: ${JSON.stringify(titles)}`);
    assert.equal(titles[0], "Inner.txt");
    const detail = await page.locator(".sx-palette-item.sx-highlighted .sx-pi-detail").innerText();
    assert.match(detail, /src\/deep/);
    await page.keyboard.press("Enter");
    await page.locator(".sx-palette").waitFor({ state: "detached" });
    // The file is revealed in its folder with the cursor on it.
    await x.waitCrumbs(page, ["demo", "src", "deep"]);
    await x.waitCursor(page, "Inner.txt");
    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: Ctrl+D bookmarks a folder, it shows in the sidebar, Alt+1 opens it once pinned, removing it deletes nothing", async () => {
    const { page, context, errors } = await demo();
    const tree = await x.opfsTree(page, "demo");

    await page.keyboard.type("src");
    await x.waitCursor(page, "src");
    await page.keyboard.press("Enter");
    await x.waitCrumbs(page, ["demo", "src"]);
    await page.keyboard.press("Control+d");
    await page.locator(".sx-toast", { hasText: "Bookmarked “src”" }).waitFor();
    const node = page.locator(".sx-sidebar .sx-node-bookmark", { hasText: "src" });
    await node.waitFor();

    // Ctrl+D again edits the bookmark; pin it so it gets Alt+1.
    await page.keyboard.press("Control+d");
    const dialog = page.locator(".sx-dialog", { hasText: "Edit bookmark" });
    await dialog.waitFor();
    await dialog.getByLabel(/Pin to sidebar top/).check();
    await dialog.getByRole("button", { name: "Save", exact: true }).click();
    await dialog.waitFor({ state: "detached" });
    await page.locator(".sx-sidebar .sx-node-bookmark", { hasText: "src" }).locator(".sx-badge").first().waitFor();

    // Go elsewhere, then Alt+1.
    await page.keyboard.press("Control+l");
    await page.locator(".sx-address-input").fill("demo/docs");
    await page.keyboard.press("Enter");
    await x.waitCrumbs(page, ["demo", "docs"]);
    await page.keyboard.press("Alt+1");
    await x.waitCrumbs(page, ["demo", "src"]);
    await x.waitRows(page, ["deep", "Program.cs", "Util.cs"]);

    // Remove it from the sidebar with the keyboard (Ctrl+Shift+E, move to it, Delete, confirm).
    await page.keyboard.press("Control+Shift+e");
    await page.waitForFunction(() => document.activeElement?.closest("[data-region]")?.getAttribute("data-region") === "sidebar");
    await page.keyboard.press("Home");
    for (let i = 0; i < 20; i++) {
        const cur = page.locator(".sx-sidebar .sx-node.sx-cursor");
        if ((await cur.getAttribute("class")).includes("sx-node-bookmark")) break;
        await page.keyboard.press("ArrowDown");
        await x.settle(page, 60);
    }
    assert.match(await page.locator(".sx-sidebar .sx-node.sx-cursor").innerText(), /src/);
    await page.keyboard.press("Delete");
    const confirm = page.locator(".sx-dialog", { hasText: "Remove bookmark?" });
    await confirm.waitFor();
    assert.match(await confirm.innerText(), /folder itself is not affected/);
    await confirm.getByRole("button", { name: "Remove bookmark" }).click();
    await page.locator(".sx-toast", { hasText: "Removed bookmark “src”" }).waitFor();
    await page.locator(".sx-sidebar .sx-node-bookmark").waitFor({ state: "detached" });

    // The folder and its files are untouched and still browsable.
    assert.deepEqual(await x.opfsTree(page, "demo"), tree);
    await page.keyboard.press("Control+Shift+l");
    await x.waitRows(page, ["deep", "Program.cs", "Util.cs"]);
    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: the palette offers no delete / rename / new folder / move file operations", async () => {
    const { page, context, errors } = await demo();
    // Put the cursor on a file so file commands are available.
    await page.keyboard.type("README");
    await x.waitCursor(page, "README.md");

    // Every palette command title, unfiltered.
    const all = await x.palette(page, "");
    assert.ok(all.length > 40, `palette lists commands (${all.length})`);
    await x.closePalette(page);

    const fileOps = /\b(delete|remove|rename|new folder|create|move|copy to|cut|paste|trash|write|save as)\b/i;
    // Allowed: managing the app's own data (bookmarks, locations, indexes, tabs, saved searches,
    // copying names/paths to the clipboard, download a copy), never the files themselves.
    const allowed = new Set([
        "Move tab left", "Move tab right", "Save this search…",
    ]);
    const suspicious = all.filter(t => fileOps.test(t) && !allowed.has(t));
    assert.deepEqual(suspicious, [], "no command title names a file-modifying operation");

    for (const q of ["delete", "rename", "new folder", "move"]) {
        const titles = await x.palette(page, q);
        const bad = titles.filter(t => /\b(delete|rename|new folder)\b/i.test(t) || (/\bmove\b/i.test(t) && !/^Move (tab|bookmark) /.test(t)));
        assert.deepEqual(bad, [], `“${q}” finds no file operation: ${JSON.stringify(titles)}`);
        await x.closePalette(page);
    }

    // The search terms really reach the palette: "move" finds tab reordering.
    const moves = await x.palette(page, "move tab");
    assert.ok(moves.includes("Move tab right") || moves.includes("Move tab left"), JSON.stringify(moves));
    await x.closePalette(page);

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: typing in the search box or address bar never triggers list shortcuts", async () => {
    const { page, context, errors } = await demo();
    assert.equal(await x.cursor(page), "docs");

    await page.keyboard.press("Control+f");
    await page.waitForFunction(() => document.activeElement?.classList.contains("sx-search-input"));
    // j/k (Vim moves), ? (help), Space (Quick Look), Backspace (parent), / (filter), letters (type-to-find).
    await page.keyboard.type("j?k / gem");
    await page.keyboard.press("Backspace");
    assert.equal(await page.locator(".sx-search-input").inputValue(), "j?k / ge");
    // Search-as-you-type runs a search for exactly the typed text (the keys reached the input).
    await page.waitForFunction(() => (document.querySelector(".sx-crumb-search")?.textContent ?? "").includes("Search: j?k / ge"));
    await x.waitSearchDone(page);
    assert.equal(await page.locator(".sx-dialog").count(), 0, "help did not open");
    assert.equal(await page.locator(".ql-dialog").count(), 0, "Quick Look did not open");
    assert.equal(await page.locator(".sx-search-input").inputValue(), "j?k / ge");
    assert.ok(await page.evaluate(() => document.activeElement?.classList.contains("sx-search-input")), "focus stayed in the search box");
    await page.keyboard.press("Escape");
    await page.waitForFunction(() => document.activeElement?.closest("[data-region]")?.getAttribute("data-region") === "list");
    await page.keyboard.press("Alt+ArrowLeft");
    await x.waitCrumbs(page, ["demo"]);
    await x.waitCursor(page, "docs");

    await page.keyboard.press("Control+l");
    const input = page.locator(".sx-address-input");
    await page.waitForFunction(() => document.activeElement?.classList.contains("sx-address-input"));
    await page.keyboard.type("?j k");
    await page.keyboard.press("Backspace");
    assert.equal(await input.inputValue(), "?j ");
    assert.equal(await page.locator(".sx-dialog").count(), 0, "help did not open from the address bar");
    await page.keyboard.press("Escape");
    await input.waitFor({ state: "detached" });
    assert.deepEqual(await x.crumbs(page), ["demo"]);
    assert.equal(await x.cursor(page), "docs");

    // In the list itself "?" does open help (so the check above is meaningful).
    await page.keyboard.press("?");
    await page.locator(".sx-dialog", { hasText: "Keyboard" }).first().waitFor();
    await page.keyboard.press("Escape");
    await page.locator(".sx-dialog").waitFor({ state: "detached" });

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: letters typed right after Ctrl+Shift+F / Ctrl+K reach the field that shortcut focuses", async () => {
    const { page, context, errors } = await demo();
    assert.equal(await x.cursor(page), "docs");

    // The shortcut and the letters are dispatched in one task, so .NET cannot have moved focus
    // before the letters arrive: they must be held and then delivered to the field, in order.
    const burst = keys => page.evaluate(keys => {
        const el = document.activeElement;
        for (const k of keys) {
            const code = k.key.length === 1 && /[a-z]/i.test(k.key) ? `Key${k.key.toUpperCase()}` : k.key;
            el.dispatchEvent(new KeyboardEvent("keydown", { ...k, code, bubbles: true, cancelable: true }));
        }
    }, keys);
    const letters = word => [...word].map(key => ({ key }));

    await burst([{ key: "F", ctrlKey: true, shiftKey: true }, ...letters("note")]);
    await page.waitForFunction(() => document.querySelector(".sx-search-input")?.value === "note", null, { timeout: 5_000 });
    assert.ok(await page.evaluate(() => document.activeElement?.classList.contains("sx-search-input")));
    // The held letters went through the input's normal path, so search-as-you-type ran for them.
    await page.waitForFunction(() => (document.querySelector(".sx-crumb-search")?.textContent ?? "").includes("Search: note"));
    await x.waitSearchDone(page);
    await page.keyboard.press("Escape");
    await page.waitForFunction(() => document.activeElement?.closest("[data-region]")?.getAttribute("data-region") === "list");

    await burst([{ key: "k", ctrlKey: true }, ...letters("tog pre")]);
    await page.waitForFunction(() => document.querySelector(".sx-palette input")?.value === "tog pre", null, { timeout: 5_000 });
    await page.keyboard.press("Escape");
    await page.locator(".sx-palette").waitFor({ state: "detached" });

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: Ctrl+L right after an address-bar navigation keeps the address bar open", async () => {
    // Slows folder listing down (test-only) so the navigation is still finishing when Ctrl+L is pressed.
    const { page, context, errors } = await demo({
        init: () => {
            const proto = window.FileSystemDirectoryHandle?.prototype;
            if (!proto) return;
            const entries = proto.entries;
            proto.entries = async function* () {
                if (window.__slowList) await new Promise(r => setTimeout(r, window.__slowList));
                yield* entries.call(this);
            };
        },
    });
    const input = page.locator(".sx-address-input");

    await page.evaluate(() => { window.__slowList = 800; });
    await page.keyboard.press("Control+l");
    await input.fill("notes");
    await input.press("Enter");
    // The breadcrumbs show the new folder before its listing (and the focus move to the list) finishes.
    await x.waitCrumbs(page, ["demo", "notes"]);
    await page.keyboard.press("Control+l");
    await input.waitFor();
    await page.waitForTimeout(1_200); // let the slow listing finish
    assert.ok(await input.isVisible(), "the address bar stayed open after the navigation finished");
    assert.ok(await page.evaluate(() => document.activeElement?.classList.contains("sx-address-input")), "focus stayed in it");
    await page.evaluate(() => { window.__slowList = 0; });
    await input.fill("../docs");
    await input.press("Enter");
    await x.waitCrumbs(page, ["demo", "docs"]);

    await x.assertClean(page, errors);
    await context.close();
});
