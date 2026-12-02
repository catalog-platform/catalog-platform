import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

// Destaque sazonal dirigido por config (sections.seasonal): a Lena (:3101) liga "Cardápio de fim de ano"; a fixture
// fictícia (:3102) não tem o campo e não pode mudar nada.
const LENA = "http://localhost:3101";
const SEM_CAMPO = "http://localhost:3102";

const noOverflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);
const axe = (page: Page) => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze();

test.describe("Lena: destaque ligado", () => {
  test.use({ baseURL: LENA });

  test("home: carimbo e CTA aparecem na primeira dobra e o CTA leva a /cardapio", async ({ page }) => {
    await page.goto("/");
    const selo = page.locator('[data-seasonal="true"] .sazonal-selo');
    await expect(selo).toBeVisible();
    await expect(selo).toHaveText("Cardápio de fim de ano");
    const cta = page.locator('[data-seasonal="true"]').getByRole("link", { name: "Ver o cardápio" });
    await expect(cta).toBeVisible();
    const vh = page.viewportSize()!.height;
    const box = (await cta.boundingBox())!;
    expect(box.y + box.height, "CTA do destaque dentro da primeira dobra").toBeLessThanOrEqual(vh);
    expect(box.height).toBeGreaterThanOrEqual(44);
    await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1);
    await cta.click();
    await expect(page).toHaveURL(/\/cardapio\/?$/);
    await expect.poll(() => page.getByRole("heading", { level: 1 }).innerText()).toMatch(/Cardápio de\s+fim de ano/i); // a quebra de linha (<br>) vira espaço no texto renderizado
  });

  test("home: o carimbo do destaque não cobre kicker nem título, e o carimbo da fornada não cobre o texto de apoio", async ({ page }) => {
    await page.emulateMedia({ reducedMotion: "reduce" }); // sem a animação de "batida" do carimbo (ela começa maior)
    await page.goto("/");
    const r = (sel: string) => page.locator(sel).first().boundingBox();
    const selo = (await r(".sazonal-home"))!;
    const kicker = (await r(".kicker"))!;
    const h1 = (await r(".tampa h1"))!;
    expect(selo.y + selo.height).toBeLessThanOrEqual(kicker.y + 1);
    expect(kicker.y + kicker.height).toBeLessThanOrEqual(h1.y + 1);
    const carimbo = (await r(".carimbo"))!;
    const lede = (await r(".lede"))!;
    const overlap = carimbo.x < lede.x + lede.width && carimbo.x + carimbo.width > lede.x && carimbo.y < lede.y + lede.height && carimbo.y + carimbo.height > lede.y;
    expect(overlap, "carimbo da fornada sobreposto ao lede").toBe(false);
  });

  test("cardápio: título com 'Cardápio de fim de ano' e sem carimbo repetido", async ({ page }) => {
    await page.goto("/cardapio");
    await expect.poll(() => page.getByRole("heading", { level: 1 }).innerText()).toMatch(/Cardápio de\s+fim de ano/i);
    await expect(page.locator("#cardapio .intro, #cardapio .cab-sec p")).toContainText("sabor por sabor");
    await expect(page.locator("[data-seasonal]")).toHaveCount(0);
    await expect(page).toHaveTitle(/Cardápio de fim de ano/);
    await expect(page.locator('meta[name="description"]')).toHaveAttribute("content", /cardápio de fim de ano/);
  });

  test("encomendar: carimbo e introdução citam o cardápio de fim de ano", async ({ page }) => {
    await page.goto("/encomendar");
    await expect(page.locator('.monte [data-seasonal="true"]')).toContainText("Cardápio de fim de ano");
    await expect(page.locator(".monte p").last()).toContainText("cardápio de fim de ano");
  });

  test("metadados da home mencionam o cardápio de fim de ano, sem datas", async ({ page }) => {
    await page.goto("/");
    await expect(page).toHaveTitle(/Cardápio de fim de ano/);
    const d = (await page.locator('meta[name="description"]').getAttribute("content")) ?? "";
    expect(d).toMatch(/cardápio de fim de ano/);
    expect(d).not.toMatch(/natal|\d{1,2}\/\d{1,2}/i);
  });

  test("menu: o item Cardápio mantém o texto e ganha a etiqueta 'fim de ano'", async ({ page }) => {
    await page.goto("/");
    if (await page.locator(".nav-toggle").isVisible()) await page.locator(".nav-toggle").click();
    const link = page.locator("#nav-list a", { hasText: "Cardápio" });
    await expect(link).toContainText("fim de ano");
    await expect(page.getByRole("link", { name: "Cardápio", exact: true })).toBeVisible(); // nome acessível não muda
    await expect(link.locator(".nav-selo")).toBeVisible();
    expect(await noOverflow(page)).toBe(true);
  });

  test("home: axe limpo com o destaque", async ({ page }) => {
    await page.goto("/");
    expect((await axe(page)).violations.map((v) => `${v.id}: ${v.help}`)).toEqual([]);
  });

  for (const [width, pct] of [
    [320, 160],
    [390, 100],
  ] as const) {
    test(`home em ${width}px com fonte ${pct}%: sem overflow e carimbo dentro da tela`, async ({ page }) => {
      await page.setViewportSize({ width, height: 740 });
      await page.goto("/");
      await page.addStyleTag({ content: `html { font-size: ${pct}% !important; }` });
      expect(await noOverflow(page)).toBe(true);
      const b = (await page.locator(".sazonal-selo").boundingBox())!;
      expect(b.x).toBeGreaterThanOrEqual(0);
      expect(b.x + b.width).toBeLessThanOrEqual(width);
      // nenhuma palavra do rótulo é partida: a altura de uma linha cabe um número inteiro de palavras
      const lines = await page.locator(".sazonal-selo").evaluate((el) => {
        const range = document.createRange();
        range.selectNodeContents(el);
        return new Set(Array.from(range.getClientRects()).map((r) => Math.round(r.top))).size;
      });
      expect(lines).toBeLessThanOrEqual(4);
    });
  }
});

test.describe("tenant sem o campo: nada muda", () => {
  test.use({ baseURL: SEM_CAMPO });

  for (const rota of ["/", "/cardapio", "/encomendar", "/contato"]) {
    test(`${rota} sem destaque, sem etiqueta no menu`, async ({ page }) => {
      await page.goto(rota);
      await expect(page.locator("[data-seasonal]")).toHaveCount(0);
      await expect(page.locator(".nav-selo")).toHaveCount(0);
      await expect(page.locator("main")).not.toContainText(/fim de ano/i);
    });
  }
});
