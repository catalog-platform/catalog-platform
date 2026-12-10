import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { pickDate } from "./pick-date";

// Fixture fictícia SEM número de WhatsApp (e2e/fixtures/loja-sem-whatsapp.json): estado desabilitado.
test.use({ baseURL: "http://localhost:3103", timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

async function openOrder(page: Page) {
  await page.goto("/encomendar");
  await page.locator(".ob[data-ready=true]").waitFor();
}

const violations = async (page: Page) =>
  (await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze()).violations.map(
    (v) => `${v.id}: ${v.help}`,
  );

test("contato: WhatsApp desabilitado com nota visível e sem link", async ({ page }) => {
  await page.goto("/contato");
  const btn = page.locator("#contato .etiqueta-btn");
  await expect(btn).toHaveAttribute("aria-disabled", "true");
  await expect(btn).toContainText("ativa quando o número for aprovado");
  expect(await btn.evaluate((el) => el.tagName === "BUTTON" && !el.hasAttribute("href"))).toBe(true);
  await expect(page.locator('a[href*="wa.me"]')).toHaveCount(0);
  expect(await violations(page)).toEqual([]);
});

test("montador: Copiar mensagem é o botão primário e o WhatsApp fica desabilitado com nota", async ({ page, context }) => {
  await context.grantPermissions(["clipboard-read", "clipboard-write"], { origin: "http://localhost:3103" });
  await page.clock.setFixedTime(new Date("2026-11-13T10:00:00-03:00"));
  await openOrder(page);
  const off = page.getByRole("button", { name: /Enviar pelo WhatsApp/ });
  await expect(off).toHaveAttribute("aria-disabled", "true");
  await expect(off).toContainText("ativa quando o número for aprovado");
  expect(await off.evaluate((el) => !el.hasAttribute("href"))).toBe(true);
  await expect(page.locator(".ob-actions .ob-btn").first()).toHaveText("Copiar mensagem");
  await expect(page.locator(".ob-actions .ob-primary")).toHaveText("Copiar mensagem");
  await expect(page.locator('a[href*="wa.me"]')).toHaveCount(0);
  await pickDate(page, "2026-11-20");
  await page.locator("#ob-time").selectOption("15:00");
  await page.getByRole("radio", { name: "Entrega" }).check();
  await page.locator("#ob-address").fill("89010-000");
  await page.getByRole("button", { name: "Aumentar Produto Talão 1 Gama" }).click();
  await page.getByRole("button", { name: "Copiar mensagem" }).click();
  await expect(page.locator(".ob-status")).toHaveText("Mensagem copiada. Cole no WhatsApp.");
  const clip = (await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, "\n");
  expect(clip).toContain("1 × Produto Talão 1 Gama");
  expect(await violations(page)).toEqual([]);
});
