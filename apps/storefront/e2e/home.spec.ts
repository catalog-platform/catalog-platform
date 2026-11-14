import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { DEMO_PHONE_LABEL, DEMO_WA_PREFIX } from "./demo-config";

const axe = (page: Page) => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze();
const violations = async (page: Page) => (await axe(page)).violations.map((v) => `${v.id}: ${v.help}`);
const noOverflow = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);

const ROUTES = ["/", "/cardapio", "/encomendar", "/contato"];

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

test("fontes são auto-hospedadas: sem requisição externa, famílias carregadas e woff2 com 200", async ({ page }) => {
  const external: string[] = [];
  const woff2: { url: string; status: number }[] = [];
  page.on("request", (r) => {
    if (new URL(r.url()).hostname !== "localhost") external.push(r.url());
  });
  page.on("response", (r) => {
    if (r.url().includes(".woff2")) woff2.push({ url: r.url(), status: r.status() });
  });
  await page.goto("/", { waitUntil: "networkidle" });
  // Só as duas famílias reais (os fallbacks com size-adjust do next/font não têm arquivo para baixar).
  const loaded = await page.evaluate(async () => {
    const out: Record<string, boolean> = {};
    for (const [family, weight] of [["bitter", 400], ["bigShoulders", 900]] as const) {
      try {
        await document.fonts.load(`${weight} 1em ${family}`);
      } catch {
        // a rejeição é tratada abaixo, pelo estado das FontFace
      }
      out[family] = Array.from(document.fonts).some((f) => f.family === family && f.status === "loaded");
    }
    await document.fonts.ready;
    return out;
  });
  expect(external).toEqual([]);
  expect(loaded).toEqual({ bitter: true, bigShoulders: true });
  expect(woff2.length).toBeGreaterThanOrEqual(2);
  expect(woff2.every((f) => f.status === 200)).toBe(true);
});

test("WhatsApp real da Lena no demo: número legível no contato e link wa.me com texto codificado (sem abrir)", async ({ page }) => {
  const toWa: string[] = [];
  page.on("request", (r) => new URL(r.url()).hostname.endsWith("wa.me") && toWa.push(r.url()));
  await page.goto("/contato");
  await expect(page.locator("#contato")).toContainText(DEMO_PHONE_LABEL);
  await expect(page.locator("#contato")).not.toContainText("+55");
  const btn = page.locator("#contato").getByRole("link", { name: "Chamar no WhatsApp" });
  const href = (await btn.getAttribute("href"))!;
  expect(href.startsWith(DEMO_WA_PREFIX)).toBe(true);
  expect(decodeURIComponent(href.split("?text=")[1]!)).toContain("Olá! Quero encomendar empadas.");
  await expect(page.locator(".etiqueta-btn.is-off")).toHaveCount(0);
  await expect(page.locator("#contato")).not.toContainText("ativa quando o número for aprovado");
  expect(toWa).toEqual([]); // o teste nunca abre nem envia nada ao wa.me
});

test("home: hero com CTAs 'Encomendar' e 'Ver cardápio' levando às páginas", async ({ page }) => {
  await page.goto("/");
  await expect(page.locator(".tampa").getByRole("link", { name: /Encomendar/ })).toHaveAttribute("href", "/encomendar");
  await expect(page.locator(".tampa").getByRole("link", { name: /Ver cardápio/ })).toHaveAttribute("href", "/cardapio");
  // sem bloco de destaques ("Para começar"): a home é só o hero
  await expect(page.locator(".destaques, #highlights-title")).toHaveCount(0);
  await expect(page.locator("main > section")).toHaveCount(1);
});

test("cardápio demo mostra sabores de exemplo, preços de exemplo e a nota de valores fictícios", async ({ page }) => {
  await page.goto("/cardapio");
  await expect(page.locator("#cardapio .talao").first()).toBeVisible();
  await expect(page.locator("#cardapio .tags")).toBeVisible();
  await expect(page.locator("#cardapio .mini .fila")).toBeVisible();
  await expect(page.locator("#cardapio .talao.curto")).toBeVisible();
  for (const nome of ["Frango", "Palmito", "Carne seca", "Queijo"]) {
    await expect(page.locator("#cardapio .cat-talao").getByRole("heading", { name: nome, exact: true })).toBeVisible();
  }
  for (const nome of ["Camarão", "Bacalhau", "Frango com requeijão", "Escarola com queijo"]) {
    await expect(page.locator("#cardapio .cat-etiquetas").getByRole("heading", { name: nome, exact: true })).toBeVisible();
  }
  await expect(page.locator("#cardapio .mini .fila li")).toHaveText([/Mini frango/, /Mini palmito/, /Mini carne/, /Mini camarão/, /Mini queijo/, /Mini ervas/]);
  await expect(page.locator("#cardapio").getByText("Frango desfiado com temperos da casa.")).toBeVisible();
  await expect(page.locator("#cardapio")).not.toContainText("PENDENTE");
  await expect(page.locator(".nota-menu")).toContainText(
    "Sabores, descrições e valores de exemplo, só para visualizar. O cardápio e os preços reais serão definidos pela Lena.",
  );
  await expect(page.locator("#cardapio .talao").first().locator(".pr").first()).toHaveText(/R\$\s7,50/);
  await expect(page.locator("#cardapio .talao.curto .pr")).toHaveText([/7,00/, /8,00/, /9,00/]);
  await expect(page.locator("#cardapio").getByText("R$ —")).toHaveCount(0);
});

test("marca Lena e doces reais (Limão, Maracujá, Morango) no demo; resto continua pendente", async ({ page }) => {
  await page.goto("/");
  await expect(page).toHaveTitle(/Lena/);
  await expect(page.getByRole("link", { name: "Lena" }).first()).toHaveAttribute("href", "/");
  await expect(page.locator("body")).not.toContainText("NOME DA MARCA");
  await page.goto("/contato");
  await expect(page.locator("#contato")).toContainText("Lena");
  await page.goto("/cardapio");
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

for (const route of ROUTES) {
  test(`sem violações automáticas de acessibilidade em ${route} (axe, WCAG 2.2 AA)`, async ({ page }) => {
    await page.goto(route);
    expect(await violations(page)).toEqual([]);
  });
}

test("cada página tem h1 único, título próprio, noindex e navegação com página atual", async ({ page }) => {
  const titles = new Set<string>();
  for (const [route, label] of [["/", "Início"], ["/cardapio", "Cardápio"], ["/encomendar", "Encomendar"], ["/contato", "Contato"]] as const) {
    await page.goto(route);
    await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1);
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /noindex/);
    titles.add(await page.title());
    await expect(page.locator('nav[aria-label="Principal"] [aria-current="page"]')).toHaveCount(1);
    await expect(page.locator('nav[aria-label="Principal"] [aria-current="page"]')).toHaveText(label);
    await expect(page.locator("meta[name=description]")).toHaveAttribute("content", /.+/);
  }
  expect(titles.size).toBe(4);
});

test("navegar pelo menu troca de página e mantém o skip-link", async ({ page, isMobile }) => {
  await page.goto("/");
  for (const [name, url] of [["Cardápio", /cardapio$/], ["Encomendar", /encomendar$/], ["Contato", /contato$/]] as const) {
    if (isMobile) await page.getByRole("button", { name: "Menu" }).click();
    await page.locator('nav[aria-label="Principal"]').getByRole("link", { name }).click();
    await expect(page).toHaveURL(url);
    await expect(page.getByRole("link", { name: "Ir para o conteúdo" })).toBeAttached();
  }
});

test("prefers-reduced-motion desliga a animação do carimbo", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  const name = await page.locator(".carimbo").evaluate((el) => getComputedStyle(el).animationName);
  expect(name).toBe("none");
});

test("sem overflow horizontal de 360 a 1920 em todas as páginas", async ({ page }) => {
  for (const route of ROUTES) {
    for (const width of [360, 390, 768, 1280, 1440, 1920]) {
      await page.setViewportSize({ width, height: 900 });
      await page.goto(route);
      expect(await noOverflow(page), `overflow em ${route} a ${width}px`).toBe(true);
    }
  }
});

test("404 usa o tema do site, tem feedback, caminho de volta e passa no axe", async ({ page }) => {
  const res = await page.goto("/nao-existe");
  expect(res?.status()).toBe(404);
  const back = page.getByRole("link", { name: "Voltar ao início" });
  await expect(back).toBeVisible();
  const box = (await back.boundingBox())!;
  expect(box.height).toBeGreaterThanOrEqual(48);
  expect(box.width).toBeGreaterThanOrEqual(120);
  // dentro do tema: cabeçalho com logo e menu, faixa de demonstração, rodapé e fonte do site
  await expect(page.locator("header.header .brand-img")).toBeVisible();
  await expect(page.locator("nav[aria-label=Principal]")).toBeVisible();
  await expect(page.locator(".demo-banner")).toBeVisible();
  await expect(page.locator("footer.footer")).toBeVisible();
  await expect(page.getByRole("heading", { level: 1 })).toContainText("Essa caixa");
  await expect(page.getByRole("link", { name: "Ver cardápio" }).last()).toBeVisible();
  expect(await page.locator("main h1").evaluate((e) => getComputedStyle(e).fontFamily)).toMatch(/Big Shoulders|big_shoulders|bigShoulders/i);
  const bg = await page.evaluate(() => getComputedStyle(document.body).backgroundColor);
  expect(bg).not.toBe("rgb(255, 255, 255)");
  expect(await violations(page)).toEqual([]);
});
