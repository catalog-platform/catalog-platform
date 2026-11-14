import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

// Fixture fictícia (e2e/fixtures/loja-gama.json): produtos publicados e WhatsApp configurado.
test.use({ baseURL: "http://localhost:3102" });

const violations = async (page: Page) =>
  (await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze()).violations.map(
    (v) => `${v.id}: ${v.help}`,
  );

test("loja real: sem banner de demonstração e indexável", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("note")).toHaveCount(0);
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /^index/);
  await expect(page.getByRole("heading", { level: 1 })).toContainText("Título gama um.");
});

test("CTA do hero leva ao montador; o contato abre conversa real no WhatsApp com a mensagem da comanda", async ({ page }) => {
  await page.goto("/");
  await expect(page.locator(".tampa").getByRole("link", { name: "Montar minha caixa" })).toHaveAttribute("href", "/encomendar");
  await page.goto("/contato");
  const cta = page.locator("#contato").getByRole("link", { name: "Chamar no WhatsApp" });
  const href = (await cta.getAttribute("href"))!;
  expect(href.startsWith("https://wa.me/5511922223333?text=")).toBe(true);
  expect(decodeURIComponent(href)).toContain("Quero encomendar");
  await expect(page.locator(".etiqueta-btn.is-off")).toHaveCount(0);
});

test("cardápio: 'Pedir' por item leva ao montador com 1 unidade e há um CTA por categoria", async ({ page }) => {
  await page.goto("/cardapio");
  await expect(page.getByText("Perguntar pelo WhatsApp")).toHaveCount(0);
  await expect(page.getByRole("link", { name: /^Encomendar estes sabores/ })).toHaveCount(4);
  for (const name of ["Produto Talão 1 Gama", "Produto Etiqueta 1 Gama", "Produto Bandeja 1 Gama", "Produto Prosa 1 Gama"]) {
    const link = page.getByRole("link", { name: `Pedir ${name}`, exact: true });
    await expect(link).toBeVisible();
    await expect(link).toHaveAttribute("href", /^\/encomendar\?sabor=/);
  }
  await page.getByRole("link", { name: "Pedir Produto Talão 1 Gama", exact: true }).click();
  await expect(page).toHaveURL(/\/encomendar\/?$/); // o ?sabor= é consumido e sai da URL
  await page.locator(".ob[data-ready=true]").waitFor();
  await expect(page.getByRole("textbox", { name: "Quantidade de Produto Talão 1 Gama" })).toHaveValue("1");
  await expect(page.locator(".ob-pre")).toContainText("+1 Produto Talão 1 Gama (agora 1 de Produto Talão 1 Gama). Pedido:");
  await expect(page.locator("#item-produto-a-1")).toHaveAttribute("data-picked", "true");
  await page.goto("/cardapio");
  await expect(page.locator("#cardapio").getByText("R$ 5,00 / unidade")).toBeVisible();
  await expect(page.locator("#cardapio").getByText("Descrição do produto produto-a-1 gama.")).toBeVisible();
});

test("etiquetas com recheio escuro e claro trocam a cor do texto e passam no axe", async ({ page }) => {
  await page.goto("/cardapio");
  const colorOf = (name: string) =>
    page.locator("#cardapio .tag", { hasText: name }).evaluate((el) => getComputedStyle(el).color);
  expect(await colorOf("Produto Etiqueta 1 Gama")).toBe("rgb(235, 215, 176)"); // fundo #4A4424: texto papel
  expect(await colorOf("Produto Etiqueta 2 Gama")).toBe("rgb(28, 21, 17)"); // fundo #F1B52E: texto tinta
  expect((await new AxeBuilder({ page }).include("#cardapio").withTags(["wcag2aa"]).analyze()).violations).toEqual([]);
});

test("bandeja: peças em uma faixa, com legenda curta alinhada", async ({ page, isMobile }) => {
  await page.goto("/cardapio");
  const items = page.locator("#cardapio .mini .fila li");
  await expect(items).toHaveCount(6);
  if (!isMobile) {
    const tops = await items.evaluateAll((els) => els.map((e) => Math.round(e.getBoundingClientRect().top)));
    expect(new Set(tops).size).toBe(1);
  }
});

test("tamanhos de caixa (cardápio), comanda e remetente (contato) vêm da config", async ({ page }) => {
  await page.goto("/cardapio");
  await expect(page.getByRole("img", { name: /meia dúzia: 6 pontos/ })).toBeVisible();
  await expect(page.getByRole("img", { name: /cento: 100 pontos/ })).toBeVisible();
  await expect(page.locator("#caixas circle")).toHaveCount(6 + 12 + 100);
  await page.goto("/contato");
  await expect(page.locator(".comanda li")).toHaveCount(4);
  await expect(page.locator("#contato")).toContainText("(11) 92222-3333");
  await expect(page.locator("#contato")).toContainText("Retirada na loja (fictício)");
  await expect(page.locator("#contato")).toContainText("não reserva produtos");
});

test("navegação leva ao contato e marca a página atual", async ({ page, isMobile }) => {
  await page.goto("/");
  if (isMobile) await page.getByRole("button", { name: "Menu" }).click();
  await page.locator('nav[aria-label="Principal"]').getByRole("link", { name: "Contato" }).click();
  await expect(page).toHaveURL(/contato$/);
  await expect(page.locator('nav [aria-current="page"]')).toHaveText("Contato");
  await expect(page.locator("#contato")).toBeInViewport();
});

for (const route of ["/", "/cardapio", "/encomendar", "/contato"]) {
  test(route + ": sem overflow horizontal e sem violações de acessibilidade (axe WCAG 2.2 AA)", async ({ page }) => {
    await page.goto(route);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
    expect(await violations(page)).toEqual([]);
  });
}

test("loja real: título próprio, indexável e canonical por página", async ({ page }) => {
  for (const route of ["/cardapio", "/encomendar", "/contato"]) {
    await page.goto(route);
    expect(await page.title()).toContain("Forneria Gama Teste");
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /^index/);
    await expect(page.locator('link[rel="canonical"]')).toHaveAttribute("href", "https://gama.example.com" + route);
  }
});
