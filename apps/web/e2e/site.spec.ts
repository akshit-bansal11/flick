import AxeBuilder from "@axe-core/playwright";
import { type APIRequestContext, expect, test } from "@playwright/test";

const TAGS = ["wcag2a", "wcag2aa", "wcag22aa"];

async function sitemapPaths(request: APIRequestContext): Promise<string[]> {
  const xml = await (await request.get("/sitemap.xml")).text();
  return [...xml.matchAll(/<loc>([^<]+)<\/loc>/g)].map((m) => new URL(m[1] ?? "").pathname);
}

test("home has one h1 with the tagline", async ({ page }) => {
  await page.goto("/");
  await expect(page.locator("h1")).toHaveCount(1);
  await expect(page.locator("h1")).toHaveText("Flick to anything.");
});

test("skip link is first and focuses main", async ({ page }) => {
  await page.goto("/");
  await page.keyboard.press("Tab");
  const skip = page.getByRole("link", { name: "Skip to content" });
  await expect(skip).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(page.locator("main#main")).toBeFocused();
});

test("sitemap pages: 200, one h1, own canonical, unique title", async ({ page, request }) => {
  const paths = await sitemapPaths(request);
  expect(paths.length).toBeGreaterThan(3);
  const titles = new Set<string>();
  for (const path of paths) {
    const res = await page.goto(path);
    expect(res?.status(), path).toBe(200);
    await expect(page.locator("h1"), path).toHaveCount(1);
    const canonical = await page.locator('link[rel="canonical"]').getAttribute("href");
    expect(new URL(canonical ?? "").pathname, path).toBe(path);
    titles.add(await page.title());
  }
  expect(titles.size).toBe(paths.length);
});

test("download section shows the verification steps", async ({ page }) => {
  await page.goto("/");
  const section = page.locator("#download");
  await expect(section.getByText("Get-FileHash")).toBeVisible();
  await expect(section.getByText("gh attestation verify")).toBeVisible();
  await expect(section.getByText("winget install AkshitBansal.Flick")).toBeVisible();
});

test("no horizontal scroll at 320 px", async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 800 });
  for (const path of ["/", "/docs", "/docs/quick-start", "/docs/feature-snip"]) {
    await page.goto(path);
    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    );
    expect(overflow, path).toBeLessThanOrEqual(0);
  }
});

test("axe finds no WCAG A/AA violations on any sitemap page", async ({ page, request }) => {
  // One scan per page, and every published doc is a page.
  test.setTimeout(120_000);
  for (const path of await sitemapPaths(request)) {
    await page.goto(path);
    const { violations } = await new AxeBuilder({ page }).withTags(TAGS).analyze();
    expect(violations, path).toEqual([]);
  }
});

test("demo video: its file, poster and captions are served", async ({ page, request }) => {
  await page.goto("/");
  const video = page.locator("#demo video");
  await expect(video).toBeVisible();
  const files = [
    await video.getAttribute("src"),
    await video.getAttribute("poster"),
    await video.locator("track").getAttribute("src"),
  ];
  for (const file of files) expect((await request.head(file ?? "")).status(), file ?? "").toBe(200);
});

test("a link to a heading in a doc finds it", async ({ page }) => {
  await page.goto("/docs/user-guide");
  await expect(page.locator("#moving-from-snipslate")).toHaveText("Moving from Snipslate");
});
