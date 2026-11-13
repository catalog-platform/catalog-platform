import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

const axe = (page: Page) => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"]).analyze();
const violations = async (page: Page) => (await axe(page)).violations.map((v) => `${v.id}: ${v.help}`);
const noOverflow = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);

// Site demo das empadas (clients/empadas/site-config.example.json), preview.
test.use({ baseURL: "http://localhost:3101" });

test("demo rotulada, noindex, direção A e sem overflow horizontal", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("note")).toContainText("Demonstração");
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /noindex/);
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await expect(page.locator(".site.cc")).toBeVisible();
  expect(await noOverflow(page)).toBe(true);
});

test("fontes são auto-hospedadas: nenhuma requisição a CDN do Google", async ({ page }) => {
  const external: string[] = [];
  page.on("request", (r) => {
    const host = new URL(r.url()).hostname;
    if (host !== "localhost") external.push(r.url());
  });
  await page.goto("/");
  await page.evaluate(() => Promise.all(Array.from(document.fonts).map((f) => f.load())));
  expect(external).toEqual([]);
  const families = await page.evaluate(() =>
    Array.from(document.fonts)
      .filter((f) => f.status === "loaded")
      .map((f) => f.family),
  );
  expect(families.join(" ")).toMatch(/Bitter/i);
  expect(families.join(" ")).toMatch(/bigShoulders/i);
});

test("WhatsApp desabilitado com rótulo visível quando não há número", async ({ page }) => {
  await page.goto("/");
  const btn = page.locator("#conteudo .tampa .etiqueta-btn");
  await expect(btn).toHaveAttribute("aria-disabled", "true");
  await expect(btn).toContainText("ativa quando o número for aprovado");
  expect(await btn.evaluate((el) => el.tagName === "BUTTON" && !el.hasAttribute("href"))).toBe(true);
  await expect(page.locator('a[href*="wa.me"]')).toHaveCount(0);
});

test("cardápio demo mostra rótulos pendentes nos quatro layouts, sem preço inventado", async ({ page }) => {
  await page.goto("/");
  await expect(page.locator("#cardapio .talao").first()).toBeVisible();
  await expect(page.locator("#cardapio .tags")).toBeVisible();
  await expect(page.locator("#cardapio .mini .fila")).toBeVisible();
  await expect(page.locator("#cardapio .talao.curto")).toBeVisible();
  await expect(page.locator("#cardapio").getByText("[PRODUTO A1 — PENDENTE]")).toBeVisible();
  await expect(page.locator("#cardapio").getByText("R$ —").first()).toBeVisible();
});

test("marca Lena e doces reais (Limão, Maracujá, Morango) no demo; resto continua pendente", async ({ page }) => {
  await page.goto("/");
  await expect(page).toHaveTitle(/Lena/);
  await expect(page.getByRole("link", { name: "Lena" }).first()).toHaveAttribute("href", "/");
  await expect(page.locator("#contato")).toContainText("Lena");
  await expect(page.locator("body")).not.toContainText("NOME DA MARCA");
  for (const nome of ["Limão", "Maracujá", "Morango"]) {
    await expect(page.locator("#cardapio .talao.curto").getByRole("heading", { name: nome })).toBeVisible();
  }
  await expect(page.locator("#cardapio .talao.curto li")).toHaveCount(3);
});

test("logo da Lena carrega, tem alt, não desloca o layout nem estoura o cabeçalho", async ({ page }) => {
  await page.goto("/", { waitUntil: "networkidle" });
  const logo = page.locator(".brand-img");
  await expect(logo).toHaveAttribute("alt", "Lena");
  expect(await logo.evaluate((i: HTMLImageElement) => i.complete && i.naturalWidth > 0)).toBe(true);
  const box = (await logo.boundingBox())!;
  expect(box.width).toBe(64);
  expect(box.height).toBe(64);
  await expect(page.locator('link[rel~="icon"]').first()).toHaveAttribute("href", "/brand/lena-logo.webp");
  expect((await page.request.get("/brand/lena-logo.webp")).status()).toBe(200);
  const headerFits = await page.evaluate(() => {
    const h = document.querySelector("header.header")!;
    return h.scrollWidth <= h.clientWidth;
  });
  expect(headerFits).toBe(true);
});

test("com a logo, o foco do teclado chega ao link da marca e o skip-link continua primeiro", async ({ page }) => {
  await page.goto("/", { waitUntil: "networkidle" });
  await page.keyboard.press("Tab");
  await expect(page.getByRole("link", { name: "Ir para o conteúdo" })).toBeFocused();
  await page.keyboard.press("Tab");
  await expect(page.locator("a.brand-logo")).toBeFocused();
});

test("skip-link leva o foco ao conteúdo principal", async ({ page }) => {
  await page.goto("/", { waitUntil: "networkidle" });
  await page.keyboard.press("Tab");
  const skip = page.getByRole("link", { name: "Ir para o conteúdo" });
  await expect(skip).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(page.locator("main#conteudo")).toBeFocused();
});

test("menu: desktop inline, mobile com disclosure, Escape fecha e devolve o foco", async ({ page, isMobile }) => {
  await page.goto("/");
  if (!isMobile) {
    await expect(page.getByRole("link", { name: "Contato" })).toBeVisible();
    await expect(page.getByRole("button", { name: "Menu" })).toBeHidden();
    return;
  }
  const toggle = page.getByRole("button", { name: "Menu" });
  await expect(toggle).toHaveAttribute("aria-expanded", "false");
  await expect(page.getByRole("link", { name: "Contato" })).toBeHidden();
  await toggle.click();
  await expect(toggle).toHaveAttribute("aria-expanded", "true");
  await expect(page.getByRole("link", { name: "Contato" })).toBeVisible();
  expect(await violations(page)).toEqual([]);
  await page.keyboard.press("Escape");
  await expect(toggle).toHaveAttribute("aria-expanded", "false");
  await expect(toggle).toBeFocused();
});

test("sem violações automáticas de acessibilidade (axe, WCAG 2.2 AA)", async ({ page }) => {
  await page.goto("/");
  expect(await violations(page)).toEqual([]);
});

test("prefers-reduced-motion desliga a animação do carimbo", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  const name = await page.locator(".carimbo").evaluate((el) => getComputedStyle(el).animationName);
  expect(name).toBe("none");
});

test("sem overflow horizontal de 360 a 1920", async ({ page }) => {
  for (const width of [360, 390, 768, 1280, 1440, 1920]) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto("/");
    expect(await noOverflow(page), `overflow em ${width}px`).toBe(true);
  }
});

test("404 usa o tema do site, tem feedback, caminho de volta e passa no axe", async ({ page }) => {
  const res = await page.goto("/nao-existe");
  expect(res?.status()).toBe(404);
  await expect(page.getByRole("link", { name: "Voltar para o início" })).toBeVisible();
  const bg = await page.evaluate(() => getComputedStyle(document.body).backgroundColor);
  expect(bg).not.toBe("rgb(255, 255, 255)");
  expect(await violations(page)).toEqual([]);
});
