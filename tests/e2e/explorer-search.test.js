// File Explorer search: name search with operators, content search with snippets, filtering,
// and cancelling a running search.
//
// NOTE: the native OS directory picker and real permission prompts are NOT exercised; the
// explorer-fs-mock.js init script serves generated fixture folders from the Origin Private File
// System through a mocked window.showDirectoryPicker.
const { test, after } = require("node:test");
const assert = require("node:assert/strict");
const x = require("./explorer-helpers");
const { teardown } = require("./helpers");

after(teardown);

const FILES = {
    "README.md": "# Demo\n\nSome text.\n",
    "src/Program.cs": "using System;\nclass P { static void Main() { } }\n// TODO: wire the needle-in-haystack parser\n",
    "src/Util.cs": "namespace X;\npublic static class Util { }\n",
    "src/app.razor": "<h1>Hello</h1>\n",
    "docs/guide.md": "# Guide\n\nTODO write the guide\n",
    "docs/guide-old.txt": "old\n",
    "data/table.csv": "a,b,c\n1,2,3\n",
    "data/big.bin": { size: 200_000, byte: 0 },
    "assets/logo.png": x.tinyPng(),
};

async function open(options) {
    const s = await x.openExplorer(options);
    await x.build(s.page, "proj", FILES);
    await x.addLocation(s.page, "proj");
    return s;
}

test("mocked picker: Ctrl+F name search with ext:, name:, size: and type: operators", async () => {
    const { page, context, errors } = await open();

    let status = await x.search(page, "ext:cs");
    assert.match(status, /^2 results — search complete/);
    await x.waitRowSet(page, ["Program.cs", "Util.cs"]);
    assert.match(await page.locator(".sx-crumb-search").innerText(), /Search: ext:cs — in proj/);

    status = await x.search(page, "name:guide*");
    assert.match(status, /^2 results — search complete/);
    await x.waitRowSet(page, ["guide-old.txt", "guide.md"]);

    status = await x.search(page, "size:>100KB");
    assert.match(status, /^1 result — search complete/);
    await x.waitRowSet(page, ["big.bin"]);

    status = await x.search(page, "type:image");
    assert.match(status, /^1 result — search complete/);
    await x.waitRowSet(page, ["logo.png"]);

    status = await x.search(page, "type:folder");
    await x.waitRowSet(page, ["assets", "data", "docs", "src"]);
    assert.match(status, /^4 results — search complete/);

    // Operators combine with free text and negation.
    status = await x.search(page, "guide -ext:txt");
    await x.waitRowSet(page, ["guide.md"]);
    assert.match(status, /^1 result — search complete/);

    // "Show in folder" (Ctrl+Shift+R) reveals a result in its folder.
    await page.keyboard.press("Control+Shift+r");
    await x.waitCrumbs(page, ["proj", "docs"]);
    await x.waitCursor(page, "guide.md");

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: content search (Ctrl+Shift+H) finds text inside files and shows a snippet", async () => {
    const { page, context, errors } = await open();
    const status = await x.search(page, "needle-in-haystack", { content: true });
    assert.match(status, /^1 result — search complete \(.*files read\)/);
    await x.waitRowSet(page, ["Program.cs"]);
    await x.waitCursor(page, "Program.cs");
    const match = page.locator(".sx-matches li").first();
    await match.waitFor();
    assert.equal((await match.locator(".sx-match-line").innerText()).trim(), "3");
    assert.equal(await match.locator("mark").innerText(), "needle-in-haystack");
    assert.match(await match.locator(".sx-match-text").innerText(), /TODO: wire the needle-in-haystack parser/);

    // Several files; binary files are skipped, not matched.
    const todo = await x.search(page, "TODO", { content: true });
    assert.match(todo, /^2 results — search complete/);
    await x.waitRowSet(page, ["guide.md", "Program.cs"]);

    // Content search combines with name operators.
    const scoped = await x.search(page, "ext:md TODO", { content: true });
    assert.match(scoped, /^1 result — search complete/);
    await x.waitRowSet(page, ["guide.md"]);

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: Escape clears a folder filter and cancels a running search", async t => {
    // Slows file reads down (test-only) so a content search is still running when Escape is pressed.
    const { page, context, errors } = await open({
        init: () => {
            const proto = window.FileSystemFileHandle?.prototype;
            if (!proto) return;
            const getFile = proto.getFile;
            proto.getFile = async function () {
                if (window.__slowReads) await new Promise(r => setTimeout(r, window.__slowReads));
                return getFile.call(this);
            };
        },
    });

    // Ctrl+Alt+F filters the current folder as you type; Escape clears it.
    await page.keyboard.press("Control+Alt+f");
    await page.waitForFunction(() => document.activeElement?.classList.contains("sx-search-input"));
    await page.keyboard.type("do");
    await x.waitRows(page, ["docs"]);
    await page.locator(".sx-banner", { hasText: "Filter" }).filter({ hasText: "do" }).waitFor();
    await page.keyboard.press("Escape");
    await x.waitRows(page, ["assets", "data", "docs", "src", "README.md"]);
    assert.equal(await page.locator(".sx-search-input").inputValue(), "");

    // Escape in the box before searching only clears the text.
    await page.keyboard.press("Control+f");
    await page.waitForFunction(() => document.activeElement?.classList.contains("sx-search-input"));
    await page.keyboard.type("zzz");
    await page.keyboard.press("Escape");
    assert.equal(await page.locator(".sx-search-input").inputValue(), "");

    // A slow content search is cancelled by Escape from the result list.
    await page.evaluate(() => { window.__slowReads = 1500; });
    await page.locator(".sx-search-input").fill("");
    await page.keyboard.press("Control+Shift+h");
    await page.locator(".sx-search-input").fill("TODO");
    await page.keyboard.press("Enter");
    await page.waitForFunction(() => /Searching…/.test(document.querySelector(".sx-pane-active .sx-search-status")?.textContent ?? ""));
    // Enter in the search box moves focus to the result list (Escape there cancels the search).
    await page.waitForFunction(() => document.activeElement?.closest("[data-region]")?.getAttribute("data-region") === "list", null, { timeout: 5_000 });
    await page.keyboard.press("Escape");
    const status = await x.waitSearchDone(page);
    assert.match(status, /search cancelled; results are incomplete/);
    await page.evaluate(() => { window.__slowReads = 0; });

    // Searching again after a cancel works.
    const again = await x.search(page, "TODO", { content: true });
    assert.match(again, /^2 results — search complete/);

    await x.assertClean(page, errors);
    await context.close();
});

test("mocked picker: Enter right after Ctrl+Shift+H moves focus to the results and it stays there", async () => {
    const { page, context, errors } = await open();
    await page.keyboard.press("Control+f");
    await page.waitForFunction(() => document.activeElement?.classList.contains("sx-search-input"));

    // Ctrl+Shift+H, the query and Enter arrive in one task, before .NET has handled any of them.
    // The search box's focus from Ctrl+Shift+H must not land after Enter's move to the results.
    await page.evaluate(() => {
        const input = document.activeElement;
        const key = (key, extra = {}) => input.dispatchEvent(new KeyboardEvent("keydown", { key, code: key.length === 1 ? `Key${key.toUpperCase()}` : key, bubbles: true, cancelable: true, ...extra }));
        key("H", { ctrlKey: true, shiftKey: true });
        input.value = "TODO";
        input.dispatchEvent(new Event("input", { bubbles: true }));
        key("Enter");
    });
    await x.waitSearchDone(page);
    await page.waitForTimeout(300);
    assert.equal(await page.evaluate(() => document.activeElement?.closest("[data-region]")?.getAttribute("data-region")), "list");

    await x.assertClean(page, errors);
    await context.close();
});
