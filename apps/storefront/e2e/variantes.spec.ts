import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

// Variantes de produto (tamanho, caixa fechada, mínimo), fotos e pedido por versão. Desktop 1440 e mobile 390
// (projetos do Playwright) + 360 com fonte 130%. Fixture :3104 (com foto, foto quebrada, caixa fechada, mínimo) e demo :3101.
const settle = (page: Page) =>
  page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => undefined)))).then(() => undefined);
const axe = async (page: Page) =>
  (await settle(page).then(() => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze())).violations.map(
    (v) => `${v.id}: ${v.help} ${v.nodes.map((n) => n.html.slice(0, 100)).join(" || ")}`,
  );
const noOverflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);
const NOW = new Date("2026-11-13T10:00:00-03:00");
const qty = (page: Page, name: string) => page.getByRole("textbox", { name: `Quantidade de ${name}` });
const preview = (page: Page) => page.locator(".ob-preview");
async function openOrder(page: Page, search = "") {
  await page.goto(`/encomendar${search}`);
  await page.locator(".ob[data-ready=true]").waitFor();
}

test.use({ timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

test.describe("fixture com variantes (:3104)", () => {
  test.use({ baseURL: "http://localhost:3104" });

  test("cardápio: versões com peso, preço, caixa fechada, mínimo e pendências", async ({ page }) => {
    await page.goto("/cardapio");
    const torta = page.locator("li.product", { hasText: "Torta A Teste" });
    await expect(torta.locator(".var")).toHaveCount(2);
    await expect(torta).toContainText("≈ 50 g");
    await expect(torta).toContainText("≈ 1,5 kg");
    await expect(torta).toContainText("R$ 12,00");
    const b = page.locator("li.product", { hasText: "Torta B Teste" });
    await expect(b.locator(".var", { hasText: "Grande" })).toContainText("Consulte");
    // sem variantes: preço único de sempre, sem bloco de versões
    const simples = page.locator("li.product", { hasText: "Item Simples Teste" });
    await expect(simples.locator(".vars")).toHaveCount(0);
    await expect(simples).toContainText("R$ 7,00");
    // caixa fechada: sem regra = mínimo a confirmar; com regra = mínimo de 50
    const a = page.locator("li.product", { hasText: "Empadinha A Teste" });
    await expect(a).toContainText("só em caixa fechada");
    await expect(a).toContainText("quantidade mínima a confirmar");
    await expect(a).toContainText("forminha de ≈ 45 ml");
    await expect(page.locator("li.product", { hasText: "Empadinha B Teste" })).toContainText("mínimo de 50");
    // vaga de sabor pendente: legível e sem "Pedir"
    const slot = page.locator("li.product", { hasText: "Sabor 3 a confirmar" });
    await expect(slot).toBeVisible();
    await expect(slot.getByRole("link", { name: /Pedir/ })).toHaveCount(0);
    expect(await noOverflow(page)).toBe(true);
  });

  test("foto: aparece só em quem tem, com alt e aviso de versão; foto quebrada vira ilustração", async ({ page }) => {
    await page.goto("/cardapio");
    await expect(page.locator("li.product", { hasText: "Torta A Teste" }).locator("img")).toHaveCount(1);
    await expect(page.locator("li.product", { hasText: "Torta B Teste" }).locator("img")).toHaveCount(0);
    const ok = page.locator("li.product", { hasText: "Torta A Teste" }).locator("figure.pm");
    await expect(ok.locator("img")).toHaveAttribute("alt", "Logo usada como foto de teste da torta A");
    await expect(ok.locator("figcaption")).toHaveText("Foto da versão mini");
    await expect(page.locator("li.product", { hasText: "Torta B Teste" }).locator("figure")).toHaveCount(0);
    const broken = page.locator("li.product", { hasText: "Quiche A Teste" }).locator("figure.pm");
    await expect(broken).toHaveAttribute("data-failed", "true");
    await expect(broken.locator("svg[data-art=quiche]")).toBeVisible();
    await expect(broken.locator("img")).toHaveCount(0);
    await expect(broken).toContainText("Foto ilustrativa");
  });

  test("axe no cardápio e no montador", async ({ page }) => {
    await page.goto("/cardapio");
    expect(await axe(page)).toEqual([]);
    await openOrder(page);
    expect(await axe(page)).toEqual([]);
  });

  test("pedido: 'Pedir' leva à versão, mensagem com a variante e total só com todos os preços", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await page.goto("/cardapio");
    await page.getByRole("link", { name: "Pedir Torta A Teste (Mini)" }).click();
    await page.locator(".ob[data-ready=true]").waitFor();
    await expect(qty(page, "Torta A Teste (Mini)")).toHaveValue("1");
    await expect(page).not.toHaveURL(/variante=/); // a URL é limpa depois de ler
    await page.getByRole("button", { name: "Aumentar Torta A Teste (Mini)" }).click();
    await page.getByRole("button", { name: "Aumentar Torta A Teste (Grande)" }).click();
    await page.getByRole("button", { name: "Aumentar Item Simples Teste" }).click();
    const text = (await preview(page).textContent())!;
    expect(text).toContain("2 × Torta A Teste (Mini)");
    expect(text).toContain("1 × Torta A Teste (Grande)");
    expect(text).toContain("1 × Item Simples Teste");
    expect(text).toMatch(/Total estimado: R\$\s121,00/); // 2x12 + 90 + 7
    // preço pendente: sem total, "consulte pelo WhatsApp"
    await page.getByRole("button", { name: "Aumentar Torta B Teste (Grande)" }).click();
    await expect(preview(page)).not.toContainText("Total estimado");
    await expect(page.locator(".ob-totals")).toContainText("consulte pelo WhatsApp");
    await expect(page.locator("#item-torta-b\\~grande")).toContainText("consulte pelo WhatsApp");
  });

  test("caixa fechada: primeiro + vai ao mínimo; abaixo dele a mensagem aparece; sem regra nada é inventado", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page);
    await page.getByRole("button", { name: "Aumentar Empadinha B Teste (Coquetel)" }).click();
    await expect(qty(page, "Empadinha B Teste (Coquetel)")).toHaveValue("50");
    await qty(page, "Empadinha B Teste (Coquetel)").fill("20");
    await expect(page.locator("#item-emp-b\\~coquetel .ob-row-warn")).toHaveText("Empadinha B Teste, Coquetel: venda em caixa fechada, mínimo de 50.");
    // sem regra definida: aceita qualquer quantidade e avisa que o mínimo está a confirmar
    await qty(page, "Empadinha A Teste (Coquetel)").fill("7");
    await expect(page.locator("#item-emp-a\\~coquetel .ob-row-warn")).toHaveText("");
    await expect(page.locator("#item-emp-a\\~coquetel")).toContainText("quantidade mínima a confirmar");
    // enviar com quantidade abaixo do mínimo: o resumo "Faltam" aponta os sabores
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator(".ob-errsum")).toContainText("sabores");
    await expect(page.locator("#err-items")).toContainText("mínimo de 50");
  });

  test("estado antigo (v1) na aba é descartado sem quebrar o montador", async ({ page }) => {
    await page.goto("/encomendar");
    await page.evaluate(() => sessionStorage.setItem("catalog-order:tenant-variantes", JSON.stringify({ v: 1, name: "Ana", quantities: { simples: 3 } })));
    await openOrder(page);
    await expect(qty(page, "Item Simples Teste")).toHaveValue("0");
    await expect(page.locator("#ob-name")).toHaveValue("");
  });

  test("360 px, fonte 130%: sem rolagem lateral no cardápio e no montador", async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 800 });
    await page.addInitScript(() => {
      const s = document.createElement("style");
      s.textContent = "html{font-size:130% !important}";
      document.addEventListener("DOMContentLoaded", () => document.head.appendChild(s));
    });
    for (const route of ["/cardapio", "/encomendar"]) {
      await page.goto(route);
      expect(await noOverflow(page)).toBe(true);
    }
  });
});

test.describe("demo da Lena (:3101)", () => {
  test.use({ baseURL: "http://localhost:3101" });

  test("categorias, pendências discretas, sem R$ falso e sem foto", async ({ page }) => {
    await page.goto("/cardapio");
    for (const name of ["Tortas doces", "Empadinhas", "Quiches"]) await expect(page.getByRole("heading", { level: 2, name })).toBeVisible();
    for (const old of ["Palmito", "Carne seca", "Bacalhau", "Escarola", "Camarão", "Tradicionais", "Especiais"]) {
      await expect(page.locator("main")).not.toContainText(old);
    }
    await expect(page.locator("li.product", { hasText: "Torta de maracujá" }).locator(".var")).toHaveCount(2);
    await expect(page.locator("li.product", { hasText: "Linguiça Blumenau" })).toBeVisible();
    await expect(page.locator("li.product", { hasText: "Frango" }).first()).toBeVisible();
    await expect(page.getByText("Sabor 3 a confirmar")).toHaveCount(2);
    await expect(page.getByText("Sabor 1 a confirmar")).toHaveCount(1); // só nas quiches
    const quiche = page.locator("li.product", { hasText: "Sabor 1 a confirmar" });
    await expect(quiche).toContainText("≈ 1,5 kg");
    await expect(quiche.locator(".var")).toHaveCount(1); // só tamanho grande, sem seletor
    await expect(page.locator(".mt-fichas")).toContainText("Quiches");
    const body = (await page.locator("main").textContent())!;
    expect(body).not.toMatch(/R\$/); // nenhum valor aparece como se fosse da cliente
    expect(body).not.toContain("valor de exemplo");
    expect(body).toContain("Consulte");
    expect(body).not.toMatch(/\[[^\]]+\]/);
    await expect(page.locator("li.product img")).toHaveCount(0);
    await expect(page.locator("li.product", { hasText: "Linguiça Blumenau" }).locator(".var", { hasText: "Coquetel" })).toContainText("só em caixa fechada");
    expect(await axe(page)).toEqual([]);
    expect(await noOverflow(page)).toBe(true);
  });

  test("ficha de categoria filtra e a âncora da categoria existe", async ({ page }) => {
    await page.goto("/cardapio");
    await expect(page.locator("#cat-quiches")).toHaveCount(1);
    await page.goto("/cardapio?cat=tortas-doces");
    await expect(page.locator("#cat-quiches")).toBeHidden();
    await expect(page.locator("#cat-tortas-doces")).toBeVisible();
  });

  test("pedido no demo: torta mini sem preço pede consulta pelo WhatsApp e não calcula total", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page, "?sabor=torta-maracuja&variante=mini");
    await expect(qty(page, "Torta de maracujá (Mini)")).toHaveValue("1");
    await expect(preview(page)).toContainText("1 × Torta de maracujá (Mini)");
    await expect(preview(page)).not.toContainText("Total estimado");
    await expect(page.locator(".ob-totals")).toContainText("consulte pelo WhatsApp");
    // vagas pendentes não aparecem no montador
    await expect(page.getByText(/Sabor d a confirmar/)).toHaveCount(0);
    expect(await axe(page)).toEqual([]);
  });
});
