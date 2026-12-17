// Blog: listing, tag filter, post pages, deep links and refresh under /SotoLabs/, drafts, narrow screens.
// The app is the real Release publish (scripts/e2e.sh). Its blog-data folder is swapped for one generated
// here from temporary fixture posts by the real builder, so the tests do not depend on what is published.
const { test, before, after } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("fs");
const os = require("os");
const path = require("path");
const { execFileSync } = require("child_process");
const { chromium } = require("playwright");
const { startServer } = require("./server");

const REPO = path.resolve(__dirname, "../..");
const SITE = process.env.NOTEPAD_PUBLISH_DIR ?? path.join(REPO, "artifacts/e2e-publish/wwwroot");
// 1×1 PNG
const PNG = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYPj/HwADAgH/ZP9I5wAAAABJRU5ErkJggg==", "base64");

let tmp, server, url, plainServer, plainUrl, browser;

function post(folder, frontMatter, body, assets = {}) {
    const dir = path.join(tmp, "posts", folder);
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(path.join(dir, "index.md"), `---\n${frontMatter.trim()}\n---\n\n${body}\n`);
    for (const [name, bytes] of Object.entries(assets)) fs.writeFileSync(path.join(dir, name), bytes);
}

function runBuilder(...args) {
    return execFileSync("dotnet", ["run", "--project", path.join(REPO, "tools/SotoLabs.BlogBuilder"), "-c", "Release", "--", ...args],
        { cwd: REPO, encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
}

before(async () => {
    assert.ok(fs.existsSync(path.join(SITE, "index.html")), `no published site in ${SITE}: run scripts/e2e.sh`);
    tmp = fs.mkdtempSync(path.join(os.tmpdir(), "sotolabs-blog-e2e-"));

    post("2026-12-17-hello-blog", `
title: "Hello, blog: a week with Blazor"
slug: "hello-blog"
date: "2026-12-17"
summary: "The first weekly note, with every kind of Markdown."
tags: ["Blazor", ".NET"]`, `
Intro paragraph with a [link to another post](/blog/agents-week) and a [site page](/calculator).

## Lists and quotes

- one
- two

> A blockquote.

## Code

\`\`\`csharp
var aVeryLongLineThatMustScrollInsideTheCodeBlockInsteadOfStretchingThePage = Enumerable.Range(0, 1000).Select(i => i * i).Where(i => i % 3 == 0).ToList();
\`\`\`

| Column one | Column two | Column three | Column four | Column five | Column six |
| ---------- | ---------- | ------------ | ----------- | ----------- | ---------- |
| a long cell value | another long cell value | yet another long value | more | more text | the end |

![A one-pixel test image](pixel.png)

## Notes

${Array.from({ length: 40 }, (_, i) => `Filler paragraph ${i + 1}, so the page is long enough to scroll any heading to the top.`).join("\n\n")}

[Back to the code](#code)`, { "pixel.png": PNG });

    post("2026-12-10-agents-week", `
title: "Agents week"
slug: "agents-week"
date: "2026-12-10"
summary: "Notes on AI coding agents."
tags: ["AI agents"]`, "Short note.");

    // Same date as agents-week: listed first because its slug sorts first.
    post("2026-12-10-aardvark", `
title: "Aardvark"
slug: "aardvark"
date: "2026-12-10"
summary: "A tie on the date."
tags: [".NET"]`, "Tie.");

    post("2026-12-20-secret-draft", `
title: "Secret draft"
slug: "secret-draft"
date: "2026-12-20"
summary: "Not ready."
tags: ["Secret"]
draft: true`, "![Unreleased](secret.png)", { "secret.png": PNG });

    const out = path.join(tmp, "out");
    const log = runBuilder("build", "--content", path.join(tmp, "posts"), "--out", out);
    assert.match(log, /3 posts generated; 1 draft left out/);

    ({ server, url } = await startServer(SITE, "/SotoLabs/", 0, { "blog-data/": out }));
    ({ server: plainServer, url: plainUrl } = await startServer(SITE, "/SotoLabs/"));
    browser = await chromium.launch(process.env.E2E_CHANNEL ? { channel: process.env.E2E_CHANNEL } : {});
});

after(async () => {
    await browser?.close();
    server?.close();
    plainServer?.close();
    if (tmp) fs.rmSync(tmp, { recursive: true, force: true });
});

async function open(pathAndQuery = "", options = {}) {
    const context = await browser.newContext({ viewport: options.viewport ?? { width: 1200, height: 800 } });
    const page = await context.newPage();
    const errors = [];
    page.on("pageerror", e => errors.push(e.message));
    page.on("console", m => {
        // GitHub Pages answers deep links (and unknown posts' JSON) with 404.html and a 404 status; that is expected.
        if (m.type() === "error" && !/status of 404/.test(m.text())) errors.push(m.text());
    });
    await page.goto((options.base ?? url) + pathAndQuery);
    await page.locator("h1").first().waitFor({ timeout: 60_000 });
    return { page, context, errors };
}

const titles = page => page.locator(".post-card .post-title a").allInnerTexts();
const waitForList = page => page.locator(".post-card, .blog-empty").first().waitFor();

test("Blog is in the main navigation and lists published posts newest first", async () => {
    const { page, context, errors } = await open();
    await page.click("a.nav-link[href='blog']");
    await page.waitForURL(/\/SotoLabs\/blog$/);
    await waitForList(page);

    assert.equal(await page.title(), "Blog - SotoLabs");
    assert.equal(await page.locator("a.nav-link[href='blog']").getAttribute("class").then(c => c.includes("active")), true);
    assert.deepEqual(await titles(page), ["Hello, blog: a week with Blazor", "Aardvark", "Agents week"]);

    const first = page.locator(".post-card").first();
    assert.equal(await first.locator("time").getAttribute("datetime"), "2026-12-17");
    assert.equal(await first.locator("time").innerText(), "December 17, 2026");
    assert.equal(await first.locator(".post-summary").innerText(), "The first weekly note, with every kind of Markdown.");
    assert.deepEqual(await first.locator(".blog-tag").allInnerTexts(), ["Blazor", ".NET"]);

    // The draft and its tag are nowhere.
    assert.equal(await page.getByText("Secret draft").count(), 0);
    assert.equal(await page.locator(".filter-tag", { hasText: "Secret" }).count(), 0);
    assert.deepEqual(errors, []);
    await context.close();
});

test("tag filter narrows the list, is shareable, works from the keyboard and has an empty state", async () => {
    const { page, context, errors } = await open("blog");
    await waitForList(page);

    await page.locator(".filter-tag", { hasText: "AI agents" }).click();
    await page.waitForURL(/\?tag=AI%20agents$/);
    await page.waitForFunction(() => document.querySelectorAll(".post-card").length === 1);
    assert.deepEqual(await titles(page), ["Agents week"]);
    assert.match(await page.locator(".filter-status").innerText(), /1 post tagged AI agents/);
    assert.equal(await page.title(), "Posts tagged AI agents - Blog - SotoLabs");

    // A tag on a post card filters too; then Back returns to the previous filter.
    await page.goto(url + "blog?tag=.NET");
    await page.waitForFunction(() => document.querySelectorAll(".post-card").length === 2);
    assert.deepEqual(await titles(page), ["Hello, blog: a week with Blazor", "Aardvark"]);

    // Keyboard: focus the "All" filter and press Enter.
    await page.locator(".filter-tag", { hasText: "All" }).focus();
    await page.keyboard.press("Enter");
    await page.waitForFunction(() => document.querySelectorAll(".post-card").length === 3);

    await page.goBack();
    await page.waitForFunction(() => document.querySelectorAll(".post-card").length === 2);

    // Unknown tag (for example an old link): empty state with a way back.
    await page.goto(url + "blog?tag=Rust");
    await page.locator(".blog-empty").waitFor();
    assert.match(await page.locator(".blog-empty").innerText(), /No posts are tagged “Rust”/);
    await page.getByRole("link", { name: "Show all posts" }).click();
    await page.waitForFunction(() => document.querySelectorAll(".post-card").length === 3);
    assert.deepEqual(errors, []);
    await context.close();
});

test("a post opens directly, survives refresh, and its links and image work under /SotoLabs/", async () => {
    const { page, context, errors } = await open("blog/hello-blog");
    await page.locator("article.blog-post").waitFor();

    assert.equal(await page.locator("h1").innerText(), "Hello, blog: a week with Blazor");
    assert.equal(await page.title(), "Hello, blog: a week with Blazor - SotoLabs Blog");
    assert.equal(await page.locator("meta[name=description]").getAttribute("content"), "The first weekly note, with every kind of Markdown.");
    assert.equal(await page.locator(".post-meta time").innerText(), "December 17, 2026");
    assert.deepEqual(await page.locator(".post-header .blog-tag").allInnerTexts(), ["Blazor", ".NET"]);
    // Focus moves to the title once the post has loaded.
    await page.waitForFunction(() => document.activeElement?.tagName === "H1");

    // Rendered Markdown.
    const body = page.locator(".post-body");
    assert.equal(await body.locator("h2").count(), 3);
    assert.equal(await body.locator("ul li").count(), 2);
    assert.equal(await body.locator("blockquote").count(), 1);
    assert.equal(await body.locator("table").count(), 1);
    assert.equal(await body.locator("pre code").count(), 1);

    // Image: base-relative asset URL that actually loads.
    const img = body.locator("img");
    assert.equal(await img.getAttribute("alt"), "A one-pixel test image");
    assert.equal(await img.evaluate(i => new URL(i.src).pathname), "/SotoLabs/blog-data/assets/hello-blog/pixel.png");
    await img.scrollIntoViewIfNeeded();
    await page.waitForFunction(() => document.querySelector(".post-body img").complete && document.querySelector(".post-body img").naturalWidth === 1);

    // Links resolve under the base path.
    const hrefs = await body.locator("a").evaluateAll(as => as.map(a => new URL(a.href).pathname + new URL(a.href).hash));
    assert.deepEqual(hrefs, ["/SotoLabs/blog/agents-week", "/SotoLabs/calculator", "/SotoLabs/blog/hello-blog#code"]);
    assert.equal(await page.locator(".blog-back a").evaluate(a => new URL(a.href).pathname), "/SotoLabs/blog");

    // An in-post #anchor link scrolls to its heading without leaving the post.
    await body.getByRole("link", { name: "Back to the code" }).click();
    await page.waitForFunction(() => {
        const top = document.getElementById("code").getBoundingClientRect().top;
        return top >= 0 && top < 120;
    });
    assert.match(page.url(), /\/SotoLabs\/blog\/hello-blog#code$/);

    // Refresh keeps the post (GitHub Pages serves 404.html, the app routes it).
    await page.reload();
    await page.locator("article.blog-post h1", { hasText: "Hello, blog" }).waitFor();

    // In-post link to another post navigates in the app.
    await body.getByRole("link", { name: "link to another post" }).click();
    await page.waitForURL(/\/SotoLabs\/blog\/agents-week$/);
    await page.locator("h1", { hasText: "Agents week" }).waitFor();
    assert.equal(await page.title(), "Agents week - SotoLabs Blog");

    // Back to the listing.
    await page.locator(".blog-back a").click();
    await page.waitForURL(/\/SotoLabs\/blog$/);
    await waitForList(page);
    assert.deepEqual(errors, []);
    await context.close();
});

test("unknown slugs show a not-found message with a way back", async () => {
    for (const slug of ["no-such-post", "Not%20A%20Slug"]) {
        const { page, context, errors } = await open("blog/" + slug);
        await page.locator("h1", { hasText: "Post not found" }).waitFor();
        assert.equal(await page.title(), "Post not found - SotoLabs Blog");
        await page.getByRole("link", { name: "Browse all posts" }).click();
        await page.waitForURL(/\/SotoLabs\/blog$/);
        assert.deepEqual(errors, []);
        await context.close();
    }
});

test("drafts and their assets are not served by a production build", async () => {
    const { page, context } = await open("blog/secret-draft");
    await page.locator("h1", { hasText: "Post not found" }).waitFor();
    for (const file of ["blog-data/posts/secret-draft.json", "blog-data/assets/secret-draft/secret.png"]) {
        const response = await page.request.get(url + file);
        assert.equal(response.status(), 404, file);
    }
    const index = await (await page.request.get(url + "blog-data/index.json")).text();
    assert.ok(!index.includes("secret"), "index.json mentions the draft");
    await context.close();
});

test("the real release publish leaves out every draft in content/blog/posts", async () => {
    const postsDir = path.join(REPO, "content/blog/posts");
    const drafts = fs.readdirSync(postsDir, { withFileTypes: true })
        .filter(d => d.isDirectory() && fs.existsSync(path.join(postsDir, d.name, "index.md")))
        .map(d => fs.readFileSync(path.join(postsDir, d.name, "index.md"), "utf8"))
        .filter(text => /^draft:\s*true\s*$/m.test(text.split(/^---\s*$/m)[1] ?? ""))
        .map(text => /^slug:\s*"?([a-z0-9-]+)"?\s*$/m.exec(text)[1]);
    assert.ok(drafts.length > 0, "the repository keeps a sample draft");

    const data = path.join(SITE, "blog-data");
    const index = fs.readFileSync(path.join(data, "index.json"), "utf8");
    for (const slug of drafts) {
        assert.ok(!index.includes(`"${slug}"`), `${slug} is in index.json`);
        assert.ok(!fs.existsSync(path.join(data, "posts", `${slug}.json`)), `${slug}.json was published`);
        assert.ok(!fs.existsSync(path.join(data, "assets", slug)), `${slug} assets were published`);
    }
    // Only generated content is published (no marker or stray files).
    const unexpected = fs.readdirSync(data).filter(name => !["index.json", "index.json.br", "index.json.gz", "posts", "assets"].includes(name));
    assert.deepEqual(unexpected, [], "blog-data holds only index.json, posts/ and assets/");

    // And the published app answers those URLs with not found.
    const { page, context } = await open(`blog/${drafts[0]}`, { base: plainUrl });
    await page.locator("h1", { hasText: "Post not found" }).waitFor();
    await context.close();
});

test("posts read well on a narrow screen: code and tables scroll, the page does not", async () => {
    const { page, context, errors } = await open("blog/hello-blog", { viewport: { width: 360, height: 740 } });
    await page.locator("article.blog-post").waitFor();

    const overflow = await page.evaluate(() => {
        const pre = document.querySelector(".post-body pre");
        const table = document.querySelector(".post-body table");
        return {
            page: document.documentElement.scrollWidth > window.innerWidth,
            pre: pre.scrollWidth > pre.clientWidth,
            table: table.scrollWidth > table.clientWidth,
            preInView: pre.getBoundingClientRect().right <= window.innerWidth,
        };
    });
    assert.deepEqual(overflow, { page: false, pre: true, table: true, preInView: true });

    // The long code block can be focused and scrolled with the keyboard.
    const pre = page.locator(".post-body pre");
    await pre.focus();
    await page.keyboard.press("ArrowRight");
    await page.keyboard.press("End");
    await page.waitForFunction(() => document.querySelector(".post-body pre").scrollLeft > 0);

    // A shared link to a section, opened fresh, scrolls to it once the post has loaded.
    const shared = await open("blog/hello-blog#code", { viewport: { width: 360, height: 740 } });
    await shared.page.locator("article.blog-post").waitFor();
    await shared.page.waitForFunction(() => {
        const top = document.getElementById("code")?.getBoundingClientRect().top;
        return window.scrollY > 0 && top !== undefined && top >= 0 && top < 120;
    });
    assert.deepEqual(shared.errors, []);
    await shared.context.close();

    // The listing too.
    await page.goto(url + "blog");
    await waitForList(page);
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth), false);
    assert.deepEqual(errors, []);
    await context.close();
});

test("the builder fails on duplicate slugs and names the offending file", () => {
    const dir = path.join(tmp, "dupes");
    for (const name of ["2026-12-01-first", "2026-12-17-second"]) {
        fs.mkdirSync(path.join(dir, name), { recursive: true });
        fs.writeFileSync(path.join(dir, name, "index.md"), `---\ntitle: T\nslug: same\ndate: 2026-12-17\nsummary: S\n---\nBody\n`);
    }
    let failure;
    try {
        runBuilder("build", "--content", dir, "--out", path.join(tmp, "dupes-out"));
    } catch (e) {
        failure = e;
    }
    assert.ok(failure, "the build should fail");
    assert.equal(failure.status, 1);
    assert.match(failure.stderr, /2026-12-17-second\/index\.md\(3,1\): error BLOG008: Duplicate slug 'same'.*2026-12-01-first\/index\.md/);
    assert.ok(!fs.existsSync(path.join(tmp, "dupes-out")), "nothing is written when the build fails");
});
