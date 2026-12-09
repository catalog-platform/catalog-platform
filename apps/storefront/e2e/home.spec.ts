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
  expect(decodeURIComponent(href.split("?text=")[1]!)).toContain("Olá! Quero fazer uma encomenda.");
  await expect(page.locator(".etiqueta-btn.is-off")).toHaveCount(0);
  await expect(page.locator("#contato")).not.toContainText("ativa quando o número for aprovado");
  expect(toWa).toEqual([]); // o teste nunca abre nem envia nada ao wa.me
});

test("home: hero com CTAs 'Encomendar' e 'Ver cardápio' levando às páginas", async ({ page }) => {
  await page.goto("/");
  await expect(page.locator(".tampa").getByRole("link", { name: /Encomendar/ })).toHaveAttribute("href", "/encomendar");
  await expect(page.locator(".tampa").getByRole("link", { name: /Ver cardápio/ })).toHaveAttribute("href", "/cardapio");
  // sem bloco de destaques ("Para começar"): a home é o hero + as "Informações sobre os pedidos" (texto da cliente)
  await expect(page.locator(".destaques, #highlights-title")).toHaveCount(0);
  await expect(page.locator("main > section")).toHaveCount(2);
  const info = page.locator("section.info-pedidos");
  await expect(info.getByRole("heading", { name: "Informações sobre os pedidos" })).toBeVisible();
  await expect(info).toContainText("no mínimo, 2 dias de antecedência");
  await expect(info).toContainText("pronta entrega todas as terças e quartas-feiras");
  await expect(info).toContainText("preferência pela Lená!");
});

test("cardápio demo: quiches, tortas doces, empadas e salgados com os dados da cliente e sem nota de exemplo", async ({ page }) => {
  await page.goto("/cardapio");
  await expect(page.locator("#cardapio .cat-talao").first().locator(".talao")).toBeVisible();
  await expect(page.locator("#cardapio .cat-etiquetas .tags")).toBeVisible();
  await expect(page.locator("#cardapio .cat-talao")).toHaveCount(4); // quiches, bolos no pote, empadas e salgados
  for (const nome of ["Abacaxi com Coco", "Dois Amores", "Chocolate", "Prestígio", "Baunilha com Doce de Leite"]) {
    await expect(page.locator("#cardapio #cat-bolos-no-pote").getByRole("heading", { name: nome, exact: true })).toBeVisible();
  }
  for (const nome of ["Torta de Maracujá", "Torta de Limão", "Torta de Bolacha", "Banoffe"]) {
    await expect(page.locator("#cardapio .cat-etiquetas").getByRole("heading", { name: nome, exact: true })).toBeVisible();
  }
  for (const nome of ["Frango Cremoso", "Presunto com Queijo", "Brócolis com Bacon", "Linguiça Blumenau"]) {
    await expect(page.locator("#cardapio #cat-empadas").getByRole("heading", { name: nome, exact: true })).toBeVisible();
  }
  await expect(page.locator("#cardapio #cat-quiches li.product")).toHaveCount(4);
  await expect(page.locator("#cardapio #cat-salgados li.product")).toHaveCount(4);
  await expect.poll(() => page.locator("#menu-title").innerText()).toMatch(/Cardápio de\s+fim de ano/i);
  await expect(page.locator("#cardapio")).not.toContainText("PENDENTE");
  // sem nota de "valores de exemplo" (os preços são da cliente); a única nota é o aviso geral de disponibilidade
  await expect(page.locator(".nota-menu")).toHaveCount(1);
  await expect(page.locator(".nota-menu")).toHaveText("Sabores sujeitos à disponibilidade.");
  await expect(page.locator("#cardapio")).not.toContainText("exemplo");
  await expect(page.locator(".demo-banner")).toContainText("Demonstração");
});

test("marca Lena Salgados e catálogo real no demo", async ({ page }) => {
  await page.goto("/");
  await expect(page).toHaveTitle(/Lena Salgados/);
  await expect(page.getByRole("link", { name: "Lena Salgados" }).first()).toHaveAttribute("href", "/");
  await expect(page.locator("body")).not.toContainText("NOME DA MARCA");
  await page.goto("/contato");
  await expect(page.locator("#contato")).toContainText("Lena");
  await page.goto("/cardapio");
  await expect(page.locator("#cardapio li.product")).toHaveCount(21); // cardápio de fim de ano: 4 quiches, 4 tortas, 5 bolos no pote, 4 empadas e 4 salgados; Doces e Morango fora
});

test("logo da Lena carrega, tem alt, não desloca o layout nem estoura o cabeçalho", async ({ page }) => {
  await page.goto("/", { waitUntil: "networkidle" });
  const logo = page.locator(".brand-img");
  await expect(logo).toHaveAttribute("alt", "Lena Salgados");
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

test("skip-link focado fica inteiro visível, acima do cabeçalho (WCAG 2.4.11)", async ({ page }) => {
  for (const route of ["/", "/contato"]) {
    await page.goto(route);
    await page.keyboard.press("Tab");
    const skip = page.getByRole("link", { name: "Ir para o conteúdo" });
    await expect(skip).toBeFocused();
    const box = (await skip.boundingBox())!;
    const vw = page.viewportSize()!.width;
    expect(box.x).toBeGreaterThanOrEqual(0);
    expect(box.y).toBeGreaterThanOrEqual(0);
    expect(box.x + box.width).toBeLessThanOrEqual(vw);
    // os quatro cantos e o centro (um pouco para dentro) pertencem ao link: nada o cobre (o cabeçalho tem z-index menor)
    const covered = await skip.evaluate((el) => {
      const r = el.getBoundingClientRect();
      const pts = [[r.left + 4, r.top + 4], [r.right - 4, r.top + 4], [r.left + 4, r.bottom - 4], [r.right - 4, r.bottom - 4], [r.left + r.width / 2, r.top + r.height / 2]];
      return pts.filter(([x, y]) => !el.contains(document.elementFromPoint(x!, y!))).length;
    });
    expect(covered, route).toBe(0);
  }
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
    await expect(page.locator('nav[aria-label="Principal"] [aria-current="page"]')).toHaveText(new RegExp(`^${label}( fim de ano)?$`)); // a Lena põe a etiqueta decorativa "fim de ano" no item Cardápio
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
