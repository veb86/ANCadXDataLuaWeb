// Playwright MCP, on a fresh Workbench page.
async page => {
  page.setDefaultTimeout(5000);
  await page.reload();
  await page.click('[data-page="catalog"]');
  await page.locator("#devices button").nth(1).click();
  await page.fill("#handles", "1A52");
  await page.click("#preview");
  await page.waitForSelector("#commit:enabled");
  if (await page.locator("#operations div").count() !== 2) throw Error("preview");
  if (!await page.locator("#devices img").first().evaluate(img => img.naturalWidth > 0)) throw Error("SVG");
  if (await page.evaluate(() => document.documentElement.scrollWidth > innerWidth)) throw Error("overflow");
  await page.setViewportSize({width: 1480, height: 980});
  await page.screenshot({path: "docs/screenshots/catalog.png", fullPage:true});
  await page.click("#commit");
  await page.locator("#notice").filter({hasText:"Записано объектов · 1"}).waitFor();
  await page.click('[data-page="designer"]');
  await page.locator("#designer").waitFor();
  return "OK";
}
