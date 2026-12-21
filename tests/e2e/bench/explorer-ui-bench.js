// UI timings for File Explorer. Run after publishing (scripts/e2e.sh or the publish step in it):
//   node tests/e2e/bench/explorer-ui-bench.js
// UI timings in headless Chromium with the OPFS-backed picker mock (not the OS file system).
const { chromium } = require("playwright");
const path = require("path");
const { startServer } = require("../server.js");
const ROOT = process.env.NOTEPAD_PUBLISH_DIR ?? path.resolve(__dirname, "../../../artifacts/e2e-publish/wwwroot");
const SHOTS = process.env.BENCH_SHOTS ?? require("os").tmpdir();
const median = a => { const s = [...a].sort((x, y) => x - y); return s[Math.floor(s.length / 2)]; };
(async () => {
  const { server, url } = await startServer(ROOT, "/SotoLabs/");
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1400, height: 900 } });
  await context.addInitScript({ path: path.join(__dirname, "../explorer-fs-mock.js") });
  const page = await context.newPage();
  const errors = [];
  page.on("pageerror", e => errors.push(e.message));
  let t = Date.now();
  await page.goto(url + "explorer");
  await page.waitForSelector(".sx-app .sx-welcome, .sx-app .sx-list", { timeout: 60000 });
  console.log("cold start to interactive (ms):", Date.now() - t);
  t = Date.now();
  await page.evaluate(() => window.__explorer.buildMany("flat10k", 10000, 10000));
  await page.evaluate(() => window.__explorer.buildMany("tree30k", 30000, 500));
  console.log("fixture build (ms, not app time):", Date.now() - t);
  // Turn off auto-index for the flat folder measurement, so listing is measured alone.
  const res = {};
  const time = async (name, action, cond, arg) => {
    const t0 = Date.now(); await action();
    try { await page.waitForFunction(cond, arg, { polling: "raf", timeout: 60000 }); }
    catch (e) { console.log("FAILED:", name); await page.screenshot({ path: path.join(SHOTS, "bench-fail.png") }); throw e; }
    const dt = Date.now() - t0;
    (res[name] ??= []).push(dt); return dt;
  };
  await page.evaluate(() => window.__explorer.queue.push("flat10k"));
  await time("add folder (10k files) → auto index complete", async () => { await page.keyboard.press("Control+o"); await page.waitForSelector(".sx-status-index", { timeout: 10000 }).catch(() => {}); },
    () => !document.querySelector(".sx-status-index") && document.querySelectorAll(".sx-list .sx-row").length === 1);
  await time("open 10k-file folder → first rows visible", () => page.keyboard.press("Enter"), () => document.querySelectorAll(".sx-list .sx-row").length > 10);
  await time("open 10k-file folder → sizes and dates loaded (cumulative)", async () => {}, () => !document.querySelector(".sx-status")?.textContent.includes("Reading"));
  for (let i = 0; i < 3; i++) {
    await time("back to parent (cached listing)", () => page.keyboard.press("Alt+ArrowLeft"), () => document.querySelectorAll(".sx-list .sx-row").length === 1);
    await time("re-open 10k-file folder (cached, revalidated)", () => page.keyboard.press("Alt+ArrowRight"), () => document.querySelectorAll(".sx-list .sx-row").length > 10 && !document.querySelector(".sx-status")?.textContent.includes("Reading"));
  }
  for (let i = 0; i < 5; i++) {
    await time("End key in 10k list", () => page.keyboard.press("End"), () => document.querySelector(".sx-row[aria-selected=true]")?.textContent.includes("009999"));
    await time("Home key in 10k list", () => page.keyboard.press("Home"), () => document.querySelector(".sx-row[aria-selected=true]")?.textContent.includes("000000"));
  }
  await page.keyboard.press("Home"); await page.waitForTimeout(150);
  for (let i = 0; i < 3; i++) {
    const t0 = Date.now();
    for (let k = 0; k < 100; k++) await page.keyboard.press("ArrowDown");
    await page.waitForFunction(() => document.querySelector(".sx-row[aria-selected=true]")?.textContent.includes("000100"), null, { polling: "raf" });
    (res["100 × ArrowDown (per key)"] ??= []).push((Date.now() - t0) / 100);
    await page.keyboard.press("Home"); await page.waitForTimeout(100);
  }
  for (let i = 0; i < 4; i++) {
    const want = i % 2 === 0 ? "-9999" : "-0";
    await time("re-sort 10k by name (click header; selection follows)", () => page.click(".sx-c-name .sx-hbtn"),
      w => document.querySelector(".sx-row[aria-selected=true]")?.id.endsWith(w), want);
  }
  await page.keyboard.press("Home");
  for (let i = 0; i < 3; i++) {
    await time("filter 10k as you type ('000123')", async () => { await page.keyboard.press("Control+Alt+f"); await page.keyboard.type("000123"); },
      () => /37 of 10,000/.test(document.querySelector(".sx-banner")?.textContent ?? ""));
    await page.keyboard.press("Escape"); await page.keyboard.press("Escape"); await page.waitForTimeout(200);
  }
  await page.evaluate(() => window.__explorer.queue.push("tree30k"));
  await time("add 30k-file tree → auto index complete", async () => { await page.keyboard.press("Control+o"); await page.waitForSelector(".sx-status-index", { timeout: 10000 }).catch(() => {}); },
    () => !document.querySelector(".sx-status-index"));
  for (let i = 0; i < 3; i++) {
    await time("Quick Open over 40k indexed entries ('file 029999')", async () => { await page.keyboard.press("Control+p"); await page.keyboard.type("file-029999"); },
      () => document.querySelector(".sx-palette [role=option]")?.textContent.includes("file-029999"));
    await page.keyboard.press("Escape"); await page.waitForTimeout(200);
  }
  for (let i = 0; i < 3; i++) {
    await page.keyboard.press("Escape");
    await time("search all locations 'ext:cs 0299' (indexed)", async () => {
      await page.keyboard.press("Control+Shift+f"); await page.keyboard.press("Control+a"); await page.keyboard.type("ext:cs 0299"); await page.keyboard.press("Enter");
    }, () => /complete|partial/i.test(document.querySelector(".sx-banner, .sx-pane-banner")?.textContent ?? ""));
  }
  for (const [k, v] of Object.entries(res)) console.log(`${k}: median ${median(v).toFixed(1)} ms (n=${v.length}; ${v.map(x => x.toFixed(0)).join(", ")})`);
  console.log("writes:", await page.evaluate(() => JSON.stringify(window.__explorer.writes)));
  console.log("errors:", errors.join("\n"));
  await page.screenshot({ path: path.join(SHOTS, "bench-end.png") });
  await browser.close(); server.close();
})();
