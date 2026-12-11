import { expect, test } from "@playwright/test";

// Abrir /encomendar?sabor=<item> soma 1; recarregar ou voltar (Back) com o parâmetro ainda na barra NUNCA soma de novo.
// Vale para os dois tenants (mesmo componente): empadas (3101) e Nicoleli Glow (3107).
const CASES = [
  { name: "empadas", baseURL: "http://localhost:3101", item: "quiche-caprese", query: "&variante=grande", row: "quiche-caprese~grande" },
  { name: "nicoleli", baseURL: "http://localhost:3107", item: "kit-completo-maquiagem", query: "", row: "kit-completo-maquiagem" },
] as const;

for (const c of CASES) {
  test.describe(`${c.name}: ?sabor= idempotente`, () => {
    test.use({ baseURL: c.baseURL, timezoneId: "America/Sao_Paulo", locale: "pt-BR" });
    const url = `/encomendar?sabor=${c.item}${c.query}`;
    const qty = (page: import("@playwright/test").Page) => page.locator(`[id="item-${c.row}"] input`);
    const ready = (page: import("@playwright/test").Page) => page.locator(".ob[data-ready=true]").waitFor();

    test("recarregar logo depois de abrir não soma de novo", async ({ page }) => {
      await page.goto(url);
      await ready(page);
      await expect(qty(page)).toHaveValue("1");
      await page.reload(); // bem antes de a URL ser limpa
      await ready(page);
      await expect(qty(page)).toHaveValue("1");
      await expect(page).toHaveURL(/\/encomendar\/?$/); // e a URL acaba limpa
    });

    test("sair logo e voltar com Back não soma de novo", async ({ page }) => {
      await page.goto(url);
      await ready(page);
      await expect(qty(page)).toHaveValue("1");
      await page.goto("/contato"); // sai antes de a URL ser limpa
      await page.goBack();
      await ready(page);
      await expect(qty(page)).toHaveValue("1");
    });

    test("depois de limpa, a URL não traz mais o parâmetro e recarregar também mantém 1", async ({ page }) => {
      await page.goto(url);
      await ready(page);
      await expect(page).toHaveURL(/\/encomendar\/?$/);
      await page.reload();
      await ready(page);
      await expect(qty(page)).toHaveValue("1");
    });
  });
}
