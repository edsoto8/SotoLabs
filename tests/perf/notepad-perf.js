// Measures open, typing, find, replace-all and save times for generated files of several sizes.
// Needs the Release output from scripts/e2e.sh (artifacts/e2e-publish). Prints one JSON line per size.
const path = require('path');
const { chromium } = require('playwright');
const { startServer } = require('../e2e/server');
const ROOT = process.env.NOTEPAD_PUBLISH_DIR ?? path.resolve(__dirname, '../../artifacts/e2e-publish/wwwroot');
const sizes = (process.env.SIZES || '1024,102400,1048576,5242880,10485760,26214400,52428800').split(',').map(Number);
(async () => {
  const { server, url: BASE } = await startServer(ROOT, '/SotoLabs/');
  const b = await chromium.launch({ args: ['--enable-precise-memory-info'] });
  const results = [];
  for (const size of sizes) {
    const ctx = await b.newContext({viewport:{width:1200,height:800}});
    await ctx.addInitScript({ path: path.join(__dirname, '../e2e/fs-mock.js') });
    const p = await ctx.newPage();
    const ta = () => p.locator('textarea.np-textarea:not([hidden])');
    await p.goto(BASE + 'notepad'); await ta().waitFor({timeout:60000});
    await p.evaluate(size => {
      const line = 'The quick brown fox jumps over the lazy dog 0123456789 lorem ipsum dolor sit amet.\r\n';
      const n = Math.ceil(size / line.length); let s = line.repeat(n).slice(0, size - 6) + 'NEEDLE';
      window.__fs.put('big.txt', new TextEncoder().encode(s)); window.__fs.nextOpen = ['big.txt'];
    }, size);
    const r = { size };
    let t0 = Date.now();
    await p.keyboard.press('Control+o');
    const dlg = p.locator('.np-dialog button:has-text("Open")');
    const opened = await Promise.race([
      p.waitForSelector('.np-tab:has-text("big.txt")', {timeout: 120000}).then(()=> 'tab'),
      dlg.waitFor({timeout: 120000}).then(()=> 'dialog'),
      p.waitForSelector('.np-infobar:has-text("can open files up to")', {timeout: 120000}).then(()=> 'refused'),
    ]);
    if (opened === 'refused') { r.open = 'refused'; results.push(r); console.log(JSON.stringify(r)); await ctx.close(); continue; }
    if (opened === 'dialog') { r.warned = true; t0 = Date.now(); await dlg.click(); await p.waitForSelector('.np-tab:has-text("big.txt")', {timeout: 120000}); }
    await p.waitForFunction(() => /characters/.test(document.querySelector('.np-status-count')?.textContent ?? '') && !/^0 /.test(document.querySelector('.np-status-count').textContent), null, {timeout:120000});
    r.openMs = Date.now() - t0;
    // typing latency: keydown -> next animation frame after input
    await ta().focus(); await p.keyboard.press('Control+End');
    await p.evaluate(() => { window.__lat = []; const ta = document.querySelector('textarea.np-textarea:not([hidden])');
      ta.addEventListener('keydown', () => { const t = performance.now(); requestAnimationFrame(() => setTimeout(() => window.__lat.push(performance.now() - t), 0)); }); });
    for (let i = 0; i < 20; i++) { await p.keyboard.type('x'); await p.waitForTimeout(30); }
    await p.waitForTimeout(400);
    const lat = await p.evaluate(() => window.__lat.sort((a,b)=>a-b));
    r.typeMedianMs = +lat[Math.floor(lat.length/2)].toFixed(1); r.typeMaxMs = +lat[lat.length-1].toFixed(1);
    // status update after typing
    t0 = Date.now(); await p.keyboard.type('y');
    await p.waitForFunction(len => document.querySelector('.np-status-count').textContent.replace(/[^0-9]/g,'') >= String(len), size, {timeout: 10000}).catch(()=>{});
    // find
    await p.keyboard.press('Control+Home');
    await p.keyboard.press('Control+f'); await p.waitForSelector('.np-find');
    t0 = Date.now(); await p.keyboard.type('NEEDLE');
    await p.waitForFunction(() => /of 1/.test(document.querySelector('.np-find-status')?.textContent ?? ''), null, {timeout: 60000});
    r.findMs = Date.now() - t0 - 200; // minus debounce
    // replace all of a common word
    await p.keyboard.press('Control+h'); await p.locator('.np-replace-row input').fill('fox');
    await p.locator('.np-find-input').first().fill('dog'); await p.waitForTimeout(400);
    t0 = Date.now(); await p.click('button:has-text("Replace all")');
    await p.waitForFunction(() => /Replaced/.test(document.querySelector('.np-find-status')?.textContent ?? ''), null, {timeout: 120000});
    r.replaceAllMs = Date.now() - t0;
    await p.keyboard.press('Escape');
    // save
    const writes = await p.evaluate(() => __fs.writes);
    t0 = Date.now(); await p.keyboard.press('Control+s');
    await p.waitForFunction(w => __fs.writes > w, writes, {timeout: 120000});
    r.saveMs = Date.now() - t0;
    r.heapMB = await p.evaluate(() => performance.memory ? +(performance.memory.usedJSHeapSize/1048576).toFixed(0) : null);
    results.push(r); console.log(JSON.stringify(r));
    await ctx.close();
  }
  await b.close();
  server.close();
})();
