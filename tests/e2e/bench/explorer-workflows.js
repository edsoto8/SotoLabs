// Keyboard workflow evaluation (spec workflows A–H) against the published app with the mocked
// directory picker. Counts key presses (typed characters count individually) and wall-clock time.
// Run after publishing: node tests/e2e/bench/explorer-workflows.js
const path = require("path");
const { chromium } = require("playwright");
const { startServer } = require("../server.js");
const ROOT = process.env.NOTEPAD_PUBLISH_DIR ?? path.resolve(__dirname, "../../../artifacts/e2e-publish/wwwroot");

(async () => {
  const { server, url } = await startServer(ROOT, "/SotoLabs/");
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1360, height: 820 } });
  await context.addInitScript({ path: path.join(__dirname, "../explorer-fs-mock.js") });
  const page = await context.newPage();
  const errors = [];
  page.on("pageerror", e => errors.push(e.message));
  await page.goto(url + "explorer");
  await page.waitForSelector(".sx-app .sx-welcome", { timeout: 60000 });
  await page.evaluate(async () => {
    const files = {
      "app/src/Program.cs": "class P { } // TODO: start\n",
      "app/src/Services/SettlementService.cs": "class S { } // TODO: rounding\n",
      "app/src/Services/InvoiceParser.cs": "class I { }\n",
      "app/sql/settlement_report.sql": "select 1;\n",
      "app/README.md": "# app\n",
      "media/video.mp4": { size: 30 * 1024 * 1024, byte: 0 },
      "media/backup.zip": { size: 120 * 1024 * 1024, byte: 0 },
      "notes/a.txt": "a\n", "notes/b.txt": "b\n", "notes/c.txt": "c\n", "notes/d.txt": "d\n",
    };
    await window.__explorer.build({ name: "work", files });
    await window.__explorer.build({ name: "other", files: { "x.md": "# x\n" } });
    window.__explorer.queue.push("work", "other");
  });
  const rows = [];
  let keys = 0;
  const press = async (k, n = 1) => { for (let i = 0; i < n; i++) { await page.keyboard.press(k); keys++; } };
  const type = async (t) => { await page.keyboard.type(t); keys += t.length; };
  const until = (fn, arg) => page.waitForFunction(fn, arg, { polling: "raf", timeout: 20000 });
  const crumbs = () => page.evaluate(() => [...document.querySelectorAll(".sx-crumb, .sx-crumbs button")].map(b => b.textContent.trim()).filter(Boolean).join("/"));
  const workflow = async (name, steps, check) => {
    keys = 0;
    const t0 = Date.now();
    let ok = true, note = "";
    try { await steps(); note = (await check()) ?? ""; } catch (e) {
      ok = false;
      const state = await page.evaluate(() => `title="${document.title}" active=${document.activeElement?.className} region=${document.activeElement?.closest("[data-region]")?.dataset.region}`);
      note = e.message.split("\n")[0] + " | " + state;
    }
    rows.push({ name, ok, keys, ms: Date.now() - t0, note });
  };

  // Setup (not measured): add both locations (auto-indexed), bookmark and pin "work/app/src/Services".
  await page.keyboard.press("Control+o"); await page.waitForTimeout(600);
  await page.keyboard.press("Control+o"); await page.waitForTimeout(1500);
  await page.keyboard.press("Control+l"); await page.keyboard.type("work/app/src/Services"); await page.keyboard.press("Enter");
  await page.waitForTimeout(500);
  await page.keyboard.press("Control+d"); await page.waitForTimeout(400);
  await page.keyboard.press("Escape"); await page.waitForTimeout(200);
  await page.keyboard.press("Control+l"); await page.keyboard.type("work"); await page.keyboard.press("Enter");
  await page.waitForTimeout(500);

  await workflow("A. Open a pinned favourite", async () => {
    await press("Alt+1");
    await until(() => /Services$/.test(document.title.split(" — ")[0]));
  }, async () => (await crumbs()));

  await workflow("B. Quick Open a source file and preview it", async () => {
    await press("Control+p"); await type("settlserv"); await until(() => document.querySelector(".sx-palette [role=option]")?.textContent.includes("SettlementService"));
    await press("Enter");
    await until(() => document.querySelector(".ql-dialog")?.getAttribute("aria-label")?.includes("SettlementService.cs"));
    await press("Escape");
  }, async () => "Quick Look showed SettlementService.cs");

  await workflow("C. Walk a nested tree with arrows, Enter and Backspace", async () => {
    await press("Control+l"); await type("work"); await press("Enter");
    await until(() => document.title.startsWith("work"));
    // work: app, media, notes → app (first) → sql, src → src (second) → Services (first; folders first), then back up twice.
    await press("Home"); await press("Enter"); await until(() => document.title.startsWith("app"));
    await press("ArrowDown"); await press("Enter"); await until(() => document.title.startsWith("src"));
    await press("Home"); await press("Enter"); await until(() => document.title.startsWith("Services"));
    await press("Backspace"); await until(() => document.title.startsWith("src"));
    await press("Backspace"); await until(() => document.title.startsWith("app"));
  }, async () => "work → app → src → Services → back to app (address typed once to start)");

  await workflow("D. Inspect four files with Quick Look", async () => {
    await press("Control+l"); await type("work/notes"); await press("Enter");
    await until(() => document.title.startsWith("notes"));
    // Like a person, wait until focus has moved from the address bar to the list before going on.
    await until(() => document.activeElement?.closest("[data-region]")?.dataset.region === "list");
    await press("Home"); await press("Space");
    for (const n of ["b.txt", "c.txt", "d.txt"]) {
      await press("ArrowDown");
      await until(name => document.querySelector(".ql-dialog")?.getAttribute("aria-label")?.includes(name), n);
    }
    await press("Escape");
  }, async () => "a.txt → d.txt previewed");

  await workflow("E. Two projects in tabs, switch without losing place", async () => {
    await press("Alt+t"); await press("Control+l"); await type("other"); await press("Enter");
    await until(() => document.title.startsWith("other"));
    await press("Alt+PageDown"); await until(() => document.title.startsWith("notes"));
    await press("Alt+PageDown"); await until(() => document.title.startsWith("other"));
  }, async () => {
    const tabs = await page.evaluate(() => [...document.querySelectorAll("[role=tab]")].map(t => t.textContent.trim()));
    return "tabs: " + tabs.join(", ");
  });

  await workflow("F. Find files over 10 MB, largest first", async () => {
    await press("Control+Shift+f"); await press("Control+a"); await type("size:>10MB"); await press("Enter");
    await until(() => document.querySelectorAll(".sx-list .sx-row").length === 2 && /complete|partial/.test(document.querySelector(".sx-search-status")?.textContent ?? ""));
    await press("Control+k"); await type("sort size"); await press("Enter");
    await until(() => document.querySelector(".sx-list .sx-row")?.textContent.includes("backup.zip"));
  }, async () => page.evaluate(() => [...document.querySelectorAll(".sx-list .sx-row .sx-name")].map(n => n.textContent).join(", ")));

  await workflow("H. Search source code for a string and read the matches", async () => {
    await press("Escape"); await press("Escape");
    await press("Control+Shift+h"); await press("Control+a"); await type("ext:cs TODO"); await press("Enter");
    await until(() => document.querySelectorAll(".sx-list .sx-row").length === 2);
    await press("ArrowDown");
  }, async () => page.evaluate(() => document.querySelector(".sx-banner, .sx-search-banner")?.parentElement?.textContent.match(/\d+\s*\/\/ TODO[^\n]*/)?.[0] ?? "matches listed"));

  await workflow("G. Close and reopen: restore tabs, bookmarks, locations", async () => {
    await page.waitForTimeout(800); // workspace is saved shortly after navigation
    await page.reload();
    await page.waitForSelector(".sx-app [role=tab]", { timeout: 60000 });
    await page.waitForTimeout(1200);
  }, async () => page.evaluate(() => {
    const tabs = [...document.querySelectorAll("[role=tab]")].map(t => t.textContent.trim());
    const pinned = [...document.querySelectorAll(".sx-node-label")].map(n => n.textContent).filter(t => t === "Services");
    return `tabs: ${tabs.join(", ")}; bookmark in sidebar: ${pinned.length > 0}; reconnect needed: ${!!document.querySelector(".sx-banner-warn")}`;
  }));

  const writes = await page.evaluate(() => window.__explorer.writes.length);
  for (const r of rows) console.log(`${r.ok ? "PASS" : "FAIL"} | ${r.name} | ${r.keys} keys | ${r.ms} ms | ${r.note}`);
  console.log("write attempts:", writes, "| page errors:", errors.length ? errors.join("; ") : "none");
  await browser.close(); server.close();
})();
