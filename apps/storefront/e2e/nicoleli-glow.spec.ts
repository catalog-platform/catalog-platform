import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

// Segundo tenant: clients/nicoleli-glow/site-config.example.json (família glow), build próprio em .next-nicoleli.
test.use({ baseURL: "http://localhost:3106", timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

const ROUTES = ["/", "/cardapio", "/encomendar", "/contato"];
const WA = "https://wa.me/5547989165299?text=";

const violations = async (page: Page) =>
  (await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze()).violations.map(
    (v) => `${v.id}: ${v.help}`,
  );
const noOverflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);
const openOrder = async (page: Page) => {
  await page.goto("/encomendar");
  await page.locator(".ob[data-ready=true]").waitFor();
};

test("demo rotulada, noindex, família glow e sem vestígios das empadas", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("note")).toContainText("Demonstração");
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /noindex/);
  await expect(page.locator(".site.cc.glow")).toBeVisible();
  await expect(page.getByRole("heading", { level: 1 })).toContainText("Pincéis e kits");
  await expect(page.locator(".brand")).toHaveText("Nicoleli Glow");
  await expect(page.getByText("Pincéis a R$ 9,00 cada")).toBeVisible();
  await expect(page.locator("body")).not.toContainText(/empada|Cassia/i);
  await expect(page.locator(".etiqueta-btn i")).toHaveCount(0); // sem selo "PEDIDO"/"ZAP"
  expect(await noOverflow(page)).toBe(true);
});

test("fontes Playfair Display e Nunito Sans auto-hospedadas: sem requisição externa", async ({ page }) => {
  const external: string[] = [];
  page.on("request", (r) => {
    if (new URL(r.url()).hostname !== "localhost") external.push(r.url());
  });
  await page.goto("/", { waitUntil: "networkidle" });
  const families = await page.evaluate(async () => {
    await document.fonts.ready;
    return Array.from(document.fonts)
      .filter((f) => f.status === "loaded")
      .map((f) => f.family);
  });
  expect(external).toEqual([]);
  expect(families.some((f) => /playfair/i.test(f))).toBe(true);
  expect(families.some((f) => /nunito/i.test(f))).toBe(true);
});

for (const route of ROUTES) {
  test(`${route}: acessível (axe), sem overflow e com um h1`, async ({ page }) => {
    await page.goto(route);
    await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1);
    expect(await noOverflow(page)).toBe(true);
    expect(await violations(page)).toEqual([]);
  });
}

test("navegação leva às quatro páginas, no menu do celular ou na barra do desktop", async ({ page, isMobile }) => {
  await page.goto("/");
  for (const [name, url] of [["Produtos", "/cardapio"], ["Pedir", "/encomendar"], ["Contato", "/contato"], ["Início", "/"]] as const) {
    if (isMobile) await page.getByRole("button", { name: "Menu" }).click();
    await page.getByRole("navigation", { name: "Principal" }).getByRole("link", { name, exact: true }).click();
    await expect(page).toHaveURL(new RegExp(`${url === "/" ? "/$" : url}/?$`));
  }
});

test("produtos: pincéis em quatro cores a R$ 9,00 e kit a R$ 38,00, ilustração rotulada", async ({ page }) => {
  await page.goto("/cardapio");
  const pinceis = page.locator("#prod-pinceis-maquiagem");
  for (const cor of ["Verde-sálvia", "Azul", "Coral", "Bege-acinzentado"]) {
    await expect(pinceis.locator(".var", { hasText: cor })).toContainText("9,00");
  }
  await expect(pinceis.locator(".v-sw")).toHaveCount(4);
  await expect(page.locator("#prod-kit-completo-maquiagem")).toContainText("38,00");
  await expect(page.getByText("Ilustração própria. Fotos reais em breve.").first()).toBeVisible();
  await expect(page.locator("main")).not.toContainText(/avalia|depoimento/i);
});

test("busca filtra por produto e a ficha de categoria isola o kit", async ({ page }) => {
  await page.goto("/cardapio");
  await page.locator(".mt[data-ready=true]").waitFor();
  await page.getByLabel("Buscar produto").fill("kit");
  await expect(page.locator("#prod-kit-completo-maquiagem")).toBeVisible();
  await expect(page.locator("#prod-pinceis-maquiagem")).toBeHidden();
  await page.getByRole("button", { name: "Limpar filtros" }).click();
  await page.getByRole("button", { name: /^Pincéis \(1\)/ }).click();
  await expect(page.locator("#prod-kit-completo-maquiagem")).toBeHidden();
});

test("fluxo de pedido: cor no cardápio, kit no montador, entrega e link do WhatsApp com a mensagem", async ({ page }) => {
  await page.goto("/cardapio");
  await page.getByRole("link", { name: "Pedir Pincéis de maquiagem (coral)", exact: true }).click();
  await page.locator(".ob[data-ready=true]").waitFor();
  await expect(page).toHaveURL(/\/encomendar\/?$/);
  await expect(page.locator("#ob-date")).toHaveCount(0); // sem pergunta de data e horário neste tenant
  await expect(page.locator("#ob-time")).toHaveCount(0);

  // envio sem escolher o recebimento: diz o que falta
  const wa = page.getByRole("button", { name: "Enviar pelo WhatsApp" });
  await page.getByRole("button", { name: "Aumentar Kit completo de maquiagem" }).click();
  await wa.dispatchEvent("click"); // aria-disabled: o clique mostra o que falta (no celular a barra fixa pode cobrir o botão)
  await expect(page.locator(".ob-errsum")).toContainText("retirada ou entrega");

  await page.getByRole("radio", { name: /terminal de ônibus/ }).check();
  await page.locator("#ob-name").fill("Ana");
  const link = page.getByRole("link", { name: "Enviar pelo WhatsApp" });
  const href = (await link.getAttribute("href"))!;
  expect(href.startsWith(WA)).toBe(true);
  const text = decodeURIComponent(href.slice(WA.length));
  expect(text).toContain("1 × Pincéis de maquiagem (coral)");
  expect(text).toContain("1 × Kit completo de maquiagem");
  expect(text).toContain("Como receber: Entrega em terminal de ônibus de Blumenau/SC (terminal a combinar)");
  expect(text).toContain("Nome: Ana");
  expect(text).not.toMatch(/Para o dia/);
  await expect(page.locator(".ob-preview")).toContainText("Total estimado");
  expect(await violations(page)).toEqual([]);
});

test("contato: WhatsApp real da cliente, entrega pelos terminais e sem horário inventado", async ({ page }) => {
  await page.goto("/contato");
  const contato = page.locator("#contato");
  await expect(contato).toContainText("(47) 98916-5299");
  await expect(contato).toContainText("terminais de ônibus de Blumenau/SC");
  await expect(contato).toContainText("Pendente de aprovação"); // horário
  const href = (await contato.getByRole("link", { name: "Chamar no WhatsApp" }).getAttribute("href"))!;
  expect(href.startsWith(WA)).toBe(true);
});

test("404 dentro do tema e com o texto do tenant", async ({ page }) => {
  const res = await page.goto("/nao-existe");
  expect(res?.status()).toBe(404);
  await expect(page.getByRole("heading", { level: 1 })).toContainText("Esta página");
  await expect(page.locator(".site.cc.glow")).toBeVisible();
});
