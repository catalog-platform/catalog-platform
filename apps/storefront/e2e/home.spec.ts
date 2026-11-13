import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

const axe = (page: Page) => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"]).analyze();

test("demo rotulada, noindex e sem overflow horizontal", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("note")).toContainText("Demonstração");
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /noindex/);
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth);
  expect(overflow).toBe(false);
});

test("estado de cardápio vazio e de contato ausente orientam o usuário", async ({ page }) => {
  await page.goto("/");
  await expect(page.locator("#cardapio .state")).toBeVisible();
  await expect(page.locator("#contato .state")).toBeVisible();
});

test("skip-link leva o foco ao conteúdo principal", async ({ page }) => {
  await page.goto("/");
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
  expect((await axe(page)).violations).toEqual([]);
  await page.keyboard.press("Escape");
  await expect(toggle).toHaveAttribute("aria-expanded", "false");
  await expect(toggle).toBeFocused();
});

test("sem violações automáticas de acessibilidade (axe, WCAG AA)", async ({ page }) => {
  await page.goto("/");
  expect((await axe(page)).violations.map((v) => `${v.id}: ${v.help}`)).toEqual([]);
});

test("404 usa o tema do site, tem feedback, caminho de volta e passa no axe", async ({ page }) => {
  const res = await page.goto("/nao-existe");
  expect(res?.status()).toBe(404);
  await expect(page.getByRole("link", { name: "Voltar para o início" })).toBeVisible();
  // tema do tenant aplicado (cor de fundo vem da config, não do padrão do navegador)
  const bg = await page.evaluate(() => getComputedStyle(document.body).backgroundColor);
  expect(bg).not.toBe("rgb(255, 255, 255)");
  expect((await axe(page)).violations.map((v) => `${v.id}: ${v.help}`)).toEqual([]);
});
