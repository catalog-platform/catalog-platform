import AxeBuilder from "@axe-core/playwright";
import { expect, test } from "@playwright/test";

test("demo rotulada, noindex e sem overflow horizontal", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("note")).toContainText("Demonstração");
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /noindex/);
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth);
  expect(overflow).toBe(false);
});

test("estado de cardápio vazio orienta o usuário", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByText("O cardápio ainda está sendo preparado.")).toBeVisible();
  await expect(page.getByText("O canal de contato ainda não foi configurado.")).toBeVisible();
});

test("navegação por teclado e menu acessível", async ({ page, isMobile }) => {
  await page.goto("/");
  await page.keyboard.press("Tab");
  await expect(page.getByRole("link", { name: "Ir para o conteúdo" })).toBeFocused();
  if (isMobile) {
    const toggle = page.getByRole("button", { name: "Abrir menu" });
    await expect(toggle).toHaveAttribute("aria-expanded", "false");
    await expect(page.getByRole("link", { name: "Contato" })).toBeHidden();
    await toggle.click();
    await expect(page.getByRole("button", { name: "Fechar menu" })).toHaveAttribute("aria-expanded", "true");
    await expect(page.getByRole("link", { name: "Contato" })).toBeVisible();
  } else {
    await expect(page.getByRole("link", { name: "Contato" })).toBeVisible();
    await expect(page.getByRole("button", { name: /menu/i })).toBeHidden();
  }
});

test("sem violações automáticas de acessibilidade (axe, WCAG AA)", async ({ page }) => {
  await page.goto("/");
  const results = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"]).analyze();
  expect(results.violations.map((v) => `${v.id}: ${v.help}`)).toEqual([]);
});

test("404 tem feedback e caminho de volta", async ({ page }) => {
  const res = await page.goto("/nao-existe");
  expect(res?.status()).toBe(404);
  await expect(page.getByRole("link", { name: "Voltar para o início" })).toBeVisible();
});
