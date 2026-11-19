import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

/** Espera o fim das animações (ex.: a revelação do endereço usa opacidade e o axe leria um contraste intermediário). */
const settle = (page: Page) =>
  page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => undefined)))).then(() => undefined);

// Busca e filtro do /cardapio (demo das empadas, :3101). Roda em desktop 1440 e mobile 390; o bloco final cobre 360 com fonte 130%.
test.use({ baseURL: "http://localhost:3105", timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

const axe = async (page: Page) =>
  (await settle(page).then(() => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze())).violations.map(
    (v) => `${v.id}: ${v.help} :: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`,
  );

const ready = (page: Page) => page.locator(".mt[data-ready=true]").waitFor();
const search = (page: Page) => page.getByRole("searchbox", { name: "Buscar sabor" });
const visibleItems = (page: Page) => page.locator("#cardapio .product:visible");
const names = (page: Page) => visibleItems(page).locator("h3").evaluateAll((els) => els.map((e) => e.textContent ?? ""));
const ficha = (page: Page, name: RegExp) => page.getByRole("group", { name: "Filtrar por categoria" }).getByRole("button", { name });

async function overflow(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const out: string[] = [];
    const doc = document.documentElement;
    if (doc.scrollWidth > doc.clientWidth) out.push(`pagina ${doc.scrollWidth}>${doc.clientWidth}`);
    for (const el of Array.from(document.querySelectorAll<HTMLElement>(".mt *, .mt-vazio *, .mt-lista h2, .mt-lista h3"))) {
      const cs = getComputedStyle(el);
      const r = el.getBoundingClientRect();
      if (cs.display === "none" || r.width === 0 || el.closest(".visually-hidden")) continue;
      if (r.right > window.innerWidth + 1 || r.left < -1) out.push(`${el.tagName}.${el.className} fora ${Math.round(r.left)}..${Math.round(r.right)}`);
      if (cs.display !== "inline" && el.scrollWidth > el.clientWidth + 1) out.push(`${el.tagName}.${el.className} cortado ${el.scrollWidth}>${el.clientWidth}`);
    }
    return out;
  });
}
async function small(page: Page): Promise<string[]> {
  return page.evaluate(() =>
    Array.from(document.querySelectorAll<HTMLElement>(".mt button, .mt input, .mt-vazio button"))
      .filter((e) => e.getBoundingClientRect().width > 0 && !e.closest("[hidden]"))
      .map((e) => ({ n: `${e.tagName}.${e.className}`, r: e.getBoundingClientRect() }))
      .filter((x) => x.r.height < 43.5 || x.r.width < 43.5)
      .map((x) => `${x.n} ${Math.round(x.r.width)}x${Math.round(x.r.height)}`),
  );
}

test("estado inicial: todos os sabores, fichas com contagem e resumo", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  expect(await visibleItems(page).count()).toBe(17);
  await expect(ficha(page, /^Todos \(17\)$/)).toHaveAttribute("aria-pressed", "true");
  for (const [n, c] of [["Tradicionais", 4], ["Especiais", 4], ["Mini", 6], ["Doces", 3]] as const) {
    await expect(ficha(page, new RegExp(`^${n} \\(${c}\\)$`))).toHaveAttribute("aria-pressed", "false");
  }
  await expect(page.getByRole("status")).toHaveText("17 sabores");
  await expect(page.getByRole("link", { name: /^Encomendar estes sabores/ })).toHaveCount(4);
  await expect(page.getByRole("heading", { name: "Do tamanho da fome" })).toBeVisible();
});

test("buscar 'fran' acha Frango sem depender de acento ou maiúscula; URL muda sem recarregar", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  await page.evaluate(() => ((window as unknown as { __marca: number }).__marca = 1));
  await search(page).fill("FRAN");
  await expect.poll(() => names(page)).toEqual(["Frango", "Frango com requeijão", "Mini frango"]);
  expect(new URL(page.url()).searchParams.get("q")).toBe("FRAN");
  expect(await page.evaluate(() => (window as unknown as { __marca?: number }).__marca)).toBe(1); // sem recarregar
  await expect(page.locator("#cardapio mark").first()).toHaveText("Fran");
  await expect(page.getByRole("heading", { name: "Tradicionais" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Doces" })).toBeHidden();
  await expect(page.getByRole("link", { name: /^Encomendar estes sabores/ })).toHaveCount(3);
  await expect(page.getByRole("heading", { name: "Do tamanho da fome" })).toHaveCount(0);
  await search(page).fill("camarao");
  await expect.poll(() => names(page)).toEqual(["Camarão", "Mini camarão"]);
  await search(page).fill("LIMAO");
  await expect.poll(() => names(page)).toEqual(["Limão"]);
});

test("filtra por categoria, combina com a busca e mantém as fichas coerentes", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  await ficha(page, /^Mini/).click();
  await expect(ficha(page, /^Mini/)).toHaveAttribute("aria-pressed", "true");
  await expect.poll(async () => (await names(page)).length).toBe(6);
  expect(new URL(page.url()).searchParams.get("cat")).toBe("mini");
  await expect(page.getByRole("status")).toHaveText("6 sabores em Mini");
  await search(page).fill("fran");
  await expect.poll(() => names(page)).toEqual(["Mini frango"]);
  await expect(ficha(page, /^Tradicionais \(1\)$/)).toBeVisible(); // contagem da ficha segue a busca
  await expect(ficha(page, /^Doces \(0\)$/)).toBeVisible();
  await expect(page.getByRole("status")).toHaveText('1 sabor em Mini para "fran"');
  // 'Pedir' continua levando ao montador com o sabor
  await page.getByRole("link", { name: "Pedir Mini frango" }).click();
  await expect(page).toHaveURL(/\/encomendar\/?$/); // o ?sabor= é consumido e sai da URL
});

test("sem resultado: mensagem, orientação, limpar busca devolve o foco ao campo", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  await search(page).fill("pizza");
  const vazio = page.getByTestId("menu-vazio");
  await expect(vazio).toContainText('Nenhum sabor encontrado para "pizza"');
  await expect(vazio).toContainText("Tente outra palavra ou limpe a busca para ver todos os sabores.");
  await expect(vazio.getByRole("button")).toHaveText(["Limpar busca"]); // só busca: nada de botão que não existe
  await expect(page.locator(".mt-count")).toHaveText(""); // o aviso aparece uma vez só (na caixa)
  expect(await visibleItems(page).count()).toBe(0);
  await expect(page.getByRole("link", { name: /^Encomendar estes sabores/ })).toHaveCount(0);
  expect(await axe(page)).toEqual([]);
  await vazio.getByRole("button", { name: "Limpar busca" }).click();
  await expect(search(page)).toBeFocused();
  await expect(search(page)).toHaveValue("");
  expect(await visibleItems(page).count()).toBe(17);
  expect(new URL(page.url()).search).toBe("");
  // com categoria: "Ver todas as categorias"
  await ficha(page, /^Doces/).click();
  await search(page).fill("fran");
  await expect(vazio).toContainText("Tente outra palavra ou procure em todas as categorias.");
  await expect(vazio.getByRole("button")).toHaveText(["Limpar busca", "Buscar em todas as categorias"]);
  await vazio.getByRole("button", { name: "Buscar em todas as categorias" }).click();
  await expect(ficha(page, /^Todos/)).toHaveAttribute("aria-pressed", "true");
  await expect(search(page)).toBeFocused();
  await expect(search(page)).toHaveValue("fran"); // mantém a busca
  await expect.poll(() => names(page)).toEqual(["Frango", "Frango com requeijão", "Mini frango"]);
});

test("botão apagar, Escape e 'Limpar filtros'", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  await expect(page.getByRole("button", { name: "Apagar busca" })).toHaveCount(0);
  await search(page).fill("queijo");
  await page.getByRole("button", { name: "Apagar busca" }).click();
  await expect(search(page)).toHaveValue("");
  await expect(search(page)).toBeFocused();
  await search(page).fill("queijo");
  await search(page).press("Escape");
  await expect(search(page)).toHaveValue("");
  await ficha(page, /^Doces/).click();
  await page.getByRole("button", { name: "Limpar filtros" }).click();
  expect(await visibleItems(page).count()).toBe(17);
  await expect(page.getByRole("button", { name: "Limpar filtros" })).toBeHidden();
});

test("link compartilhável: ?q= e ?cat= abertos direto, e Voltar do navegador", async ({ page }) => {
  await page.goto("/cardapio?q=fran&cat=especiais");
  await ready(page);
  await expect(search(page)).toHaveValue("fran");
  await expect.poll(() => names(page)).toEqual(["Frango com requeijão"]);
  await expect(ficha(page, /^Especiais/)).toHaveAttribute("aria-pressed", "true");
  await page.getByRole("link", { name: "Pedir Frango com requeijão" }).click();
  await expect(page).toHaveURL(/\/encomendar\/?$/); // o ?sabor= é consumido e sai da URL
  await page.goBack();
  await expect(page).toHaveURL(/\/cardapio\?q=fran&cat=especiais$/);
  await ready(page);
  await expect(search(page)).toHaveValue("fran");
  await expect.poll(() => names(page)).toEqual(["Frango com requeijão"]);
  // categoria inexistente na URL é ignorada
  await page.goto("/cardapio?cat=nao-existe&q=%20");
  await ready(page);
  expect(await visibleItems(page).count()).toBe(17);
});

test("o filtro não cria entradas no histórico: Voltar sai do cardápio e Avançar volta filtrado", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("link", { name: /Ver cardápio/ }).first().click();
  await ready(page);
  await search(page).fill("fran");
  await ficha(page, /^Mini/).click();
  await expect(page).toHaveURL(/q=fran/);
  await page.goBack();
  await expect(page).toHaveURL(/localhost:3105\/$/);
  await page.goForward();
  await ready(page);
  await expect(search(page)).toHaveValue("fran");
  await expect(ficha(page, /^Mini/)).toHaveAttribute("aria-pressed", "true");
});

test("resumo para leitor de tela só anuncia depois da pausa", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  const status = page.getByRole("status");
  await search(page).pressSequentially("fran", { delay: 60 });
  await expect(status).toHaveText("17 sabores"); // ainda não anunciou
  await expect(status).toHaveText('3 sabores para "fran"');
});

test("teclado: Tab chega às fichas; Espaço marca a ficha e o foco fica nela", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  await search(page).focus();
  await page.keyboard.press("Tab");
  await expect(ficha(page, /^Todos/)).toBeFocused();
  await page.keyboard.press("Tab");
  await page.keyboard.press("Space");
  await expect(ficha(page, /^Tradicionais/)).toHaveAttribute("aria-pressed", "true");
  await expect(ficha(page, /^Tradicionais/)).toBeFocused();
});

test("sem requisição externa nem erro de console; sem overflow; alvos >= 44px; axe limpo (com resultado e sem)", async ({ page }) => {
  const external: string[] = [];
  const errors: string[] = [];
  page.on("request", (r) => {
    if (!r.url().startsWith("http://localhost:3105") && !r.url().startsWith("data:") && !r.url().startsWith("blob:")) external.push(r.url());
  });
  page.on("console", (m) => m.type() === "error" && errors.push(m.text()));
  await page.goto("/cardapio?q=fran");
  await ready(page);
  expect(await overflow(page)).toEqual([]);
  expect(await small(page)).toEqual([]);
  expect(await axe(page)).toEqual([]);
  await search(page).fill("zzz");
  await expect(page.getByTestId("menu-vazio")).toBeVisible();
  expect(await overflow(page)).toEqual([]);
  expect(await small(page)).toEqual([]);
  expect(await axe(page)).toEqual([]);
  expect(external).toEqual([]);
  expect(errors).toEqual([]);
});

test("movimento reduzido: sem transições nas fichas", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/cardapio");
  await ready(page);
  expect(await ficha(page, /^Mini/).evaluate((e) => getComputedStyle(e).transitionDuration)).toBe("0s");
});

test("HTML servido (sem JavaScript) traz todos os sabores, sem hidden nem destaque, e a busca da URL não filtra o servidor", async ({ request }) => {
  const html = await (await request.get("/cardapio?q=fran")).text();
  const nomes = ["Frango", "Palmito", "Carne seca", "Queijo", "Camarão", "Bacalhau", "Frango com requeijão", "Escarola com queijo", "Mini frango", "Mini ervas", "Limão", "Maracujá", "Morango"];
  for (const n of nomes) expect(html, n).toContain(`>${n}</h3>`);
  expect((html.match(/<li class="product/g) ?? []).length).toBe(17);
  expect(html).not.toMatch(/<li class="product[^>]*hidden/);
  expect(html).not.toMatch(/<div class="cat [^>]*hidden/);
  expect(html).not.toContain("<mark");
  expect(html).toContain('data-ready="false"');
});

test("sem JavaScript os sabores ficam visíveis na página (sem esqueleto de loading) e a barra fica oculta", async ({ browser }) => {
  const ctx = await browser.newContext({ javaScriptEnabled: false, baseURL: "http://localhost:3105" });
  const page = await ctx.newPage();
  await page.goto("/cardapio?q=fran");
  expect(await page.locator("#cardapio .product:visible").count()).toBe(17);
  await expect(page.locator(".mt")).toBeHidden();
  await expect(page.getByRole("heading", { name: "Do tamanho da fome" })).toBeVisible();
  await ctx.close();
});

const rgb = (c: string): [number, number, number] => {
  const m = c.match(/-?[\d.]+/g)!.map(Number);
  return c.startsWith("color(") ? [m[0]! * 255, m[1]! * 255, m[2]! * 255] : [m[0]!, m[1]!, m[2]!];
};
const lum = (c: string) => {
  const [r, g, b] = rgb(c).map((v) => {
    const x = v / 255;
    return x <= 0.03928 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4;
  }) as [number, number, number];
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
const ratio = (a: string, b: string) => {
  const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x) as [number, number];
  return (hi + 0.05) / (lo + 0.05);
};

test("destaque do termo aparece nas etiquetas amarela, verde, vermelha e de papel", async ({ page }) => {
  const info: { tag: string; markBg: string; markText: string; line: string; lineW: number }[] = [];
  for (const q of ["camar", "bacalhau", "frango", "escarola"]) {
    await page.goto(`/cardapio?q=${q}&cat=especiais`);
    await ready(page);
    const tag = page.locator("#cardapio .tags .tag:visible");
    expect(await tag.count(), q).toBe(1);
    info.push(
      await tag.evaluate((el) => {
        const m = el.querySelector("mark")!;
        const t = getComputedStyle(el);
        const k = getComputedStyle(m);
        return { tag: t.backgroundColor, markBg: k.backgroundColor, markText: k.color, line: k.borderBottomColor, lineW: parseFloat(k.borderBottomWidth) };
      }),
    );
  }
  expect(new Set(info.map((i) => i.tag)).size).toBeGreaterThanOrEqual(3); // cores de etiqueta diferentes
  for (const i of info) {
    expect(ratio(i.markText, i.markBg), `texto do destaque ${JSON.stringify(i)}`).toBeGreaterThanOrEqual(4.5);
    expect(i.lineW).toBeGreaterThanOrEqual(2);
    expect(ratio(i.line, i.tag), `sublinhado ${JSON.stringify(i)}`).toBeGreaterThanOrEqual(3);
  }
});

test("busca casa o nome da categoria: ?q=doce&cat=doces abre com os 3 doces", async ({ page }) => {
  await page.goto("/cardapio?q=doce&cat=doces");
  await ready(page);
  await expect.poll(() => names(page)).toEqual(["Limão", "Maracujá", "Morango"]);
  await search(page).fill("doces");
  await expect.poll(async () => (await names(page)).length).toBeGreaterThanOrEqual(3);
  await page.goto("/cardapio?q=minis");
  await ready(page);
  await expect.poll(async () => (await names(page)).length).toBe(6);
});

test("palavras naturais: 'empada de frango' acha os frangos; 'frango queijo' mostra parciais com aviso", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  await search(page).fill("empada de frango");
  await expect.poll(() => names(page)).toEqual(["Frango", "Frango com requeijão", "Mini frango"]);
  await expect(page.locator(".mt-parcial")).toHaveCount(0);
  await search(page).fill("frango queijo");
  await expect(page.locator(".mt-parcial")).toHaveText("Mostrando sabores que combinam com parte da busca");
  const n = await names(page);
  expect(n).toContain("Frango");
  expect(n).toContain("Queijo");
  expect(n.length).toBeGreaterThan(2);
  await expect(page.getByRole("status")).toHaveText(/Mostrando sabores que combinam com parte da busca/);
  await search(page).fill("frango");
  await expect(page.locator(".mt-parcial")).toHaveCount(0);
});

test("ficha marcada e zerada continua com visto e contorno", async ({ page }) => {
  await page.goto("/cardapio?q=zzz&cat=doces");
  await ready(page);
  const doces = ficha(page, /^Doces \(0\)$/);
  await expect(doces).toHaveAttribute("aria-pressed", "true");
  expect(await doces.evaluate((e) => getComputedStyle(e, "::before").content)).toContain("✓");
  expect(await doces.evaluate((e) => getComputedStyle(e).boxShadow)).not.toBe("none");
  await page.goto("/cardapio?q=zzz");
  await ready(page);
  const todos = ficha(page, /^Todos \(0\)$/);
  await expect(todos).toHaveAttribute("aria-pressed", "true");
  expect(await todos.evaluate((e) => getComputedStyle(e, "::before").content)).toContain("✓");
  expect(await todos.evaluate((e) => getComputedStyle(e).boxShadow)).not.toBe("none");
});

test("marca e navegação: 100% do alvo clicável (nenhum elemento por cima, nos cantos e no centro)", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  const bad = await page.evaluate(() => {
    const out: string[] = [];
    const targets = [document.querySelector<HTMLElement>(".header .brand"), ...Array.from(document.querySelectorAll<HTMLElement>('.header nav[aria-label="Principal"] a'))];
    for (const el of targets) {
      if (!el) continue;
      const r = el.getBoundingClientRect();
      if (r.width === 0) continue; // nav recolhida no celular
      const cx = r.left + r.width / 2;
      const cy = r.top + r.height / 2;
      // a marca é um selo redondo: cantos do retângulo ficam fora do desenho; testa o centro e o meio de cada lado
      const pts: (readonly [number, number])[] = el.classList.contains("brand")
        ? [[cx, cy], [cx, r.top + 2], [cx, r.bottom - 2], [r.left + 2, cy], [r.right - 2, cy]]
        : [[r.left + 1, r.top + 1], [r.right - 1, r.top + 1], [r.left + 1, r.bottom - 1], [r.right - 1, r.bottom - 1], [cx, cy]];
      for (const [x, y] of pts) {
        const hit = document.elementFromPoint(x, y);
        if (!hit || !(el === hit || el.contains(hit))) out.push(`${el.className || el.textContent} em (${Math.round(x)},${Math.round(y)}) -> ${hit?.tagName}.${(hit as HTMLElement | null)?.className}`);
      }
    }
    return out;
  });
  expect(bad).toEqual([]);
});

test("Mini: fundo da bandeja (faixa + listras) com contraste >= 4,5:1 contra o texto no pior pixel", async ({ page }) => {
  await page.goto("/cardapio?cat=mini");
  await ready(page);
  const fila = page.locator(".mini .fila");
  const ink = await fila.locator("h3").first().evaluate((e) => getComputedStyle(e).color);
  // sem texto nem desenhos: só o fundo, lido pixel a pixel
  await page.addStyleTag({ content: ".mini .fila * { visibility: hidden !important; }" });
  const png = (await fila.screenshot()).toString("base64");
  const worstLum = await page.evaluate(async (b64) => {
    const img = new Image();
    img.src = "data:image/png;base64," + b64;
    await img.decode();
    const c = document.createElement("canvas");
    c.width = img.width;
    c.height = img.height;
    const g = c.getContext("2d")!;
    g.drawImage(img, 0, 0);
    const d = g.getImageData(24, 24, c.width - 48, c.height - 48).data; // sem a borda de tinta
    const lin = (v: number) => ((v /= 255) <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4);
    let min = 9;
    for (let i = 0; i < d.length; i += 4) min = Math.min(min, 0.2126 * lin(d[i]!) + 0.7152 * lin(d[i + 1]!) + 0.0722 * lin(d[i + 2]!));
    return min;
  }, png);
  expect((worstLum + 0.05) / (lum(ink) + 0.05)).toBeGreaterThanOrEqual(4.5);
});

test("celular: ao focar o campo a barra sobe ao topo e o primeiro resultado aparece na dobra (acima do teclado)", async ({ page }) => {
  for (const [w, h] of [[390, 844], [360, 740]] as const) {
    await page.setViewportSize({ width: w, height: h });
    await page.goto("/cardapio");
    await ready(page);
    await search(page).click();
    await search(page).pressSequentially("fran", { delay: 40 });
    await expect.poll(async () => (await names(page)).length).toBe(3);
    await page.waitForTimeout(900); // rolagem suave termina
    const r = await page.evaluate(() => {
      const bar = document.querySelector(".mt")!.getBoundingClientRect();
      const first = document.querySelector(".mt-lista .product:not([hidden]) h3")!.getBoundingClientRect();
      const atEnd = scrollY + innerHeight >= document.documentElement.scrollHeight - 1; // página curta: não há mais o que rolar
      return { barTop: Math.round(bar.top), firstBottom: Math.round(first.bottom), atEnd };
    });
    // o html tem scroll-padding-top de 72px (âncoras) + 12px da barra
    expect(r.atEnd || r.barTop <= 96, `${w}x${h} barra no topo (${r.barTop})`).toBe(true);
    // teclado ocupa ~40% da altura: o nome do primeiro resultado precisa ficar nos 62% de cima
    expect(r.firstBottom, `${w}x${h} primeiro resultado`).toBeLessThanOrEqual(Math.round(h * 0.62));
  }
});

test("celular: rolagem automática só uma vez e respeita movimento reduzido", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto("/cardapio");
  await ready(page);
  await search(page).click();
  await expect.poll(() => page.evaluate(() => Math.round(document.querySelector(".mt")!.getBoundingClientRect().top))).toBeLessThanOrEqual(96);
  await page.evaluate(() => scrollTo(0, 0));
  await search(page).blur();
  await search(page).focus(); // segunda vez: não rola de novo
  await page.waitForTimeout(300);
  expect(await page.evaluate(() => scrollY)).toBe(0);
});

test("estado vazio: sem 'Limpar filtros' na barra, 'Todos (0)' neutra e fichas zeradas desabilitadas", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  await search(page).fill("pizza");
  await expect(page.getByTestId("menu-vazio")).toBeVisible();
  await expect(page.getByRole("button", { name: "Limpar filtros" })).toBeHidden();
  const todos = ficha(page, /^Todos \(0\)$/);
  await expect(todos).toHaveClass(/zero/);
  expect(await todos.evaluate((e) => getComputedStyle(e).backgroundColor)).not.toBe("rgb(241, 181, 46)");
  const doces = ficha(page, /^Doces \(0\)$/);
  await expect(doces).toHaveAttribute("aria-disabled", "true");
  expect(await doces.evaluate((e) => getComputedStyle(e).boxShadow)).toBe("none");
  await doces.click({ force: true });
  expect(new URL(page.url()).searchParams.get("cat")).toBeNull();
});

test("sem layout shift: a lista começa no mesmo lugar em todos os estados da busca", async ({ page }) => {
  await page.goto("/cardapio");
  await ready(page);
  const top = () => page.locator(".mt-lista").evaluate((e) => Math.round(e.getBoundingClientRect().top + scrollY));
  const base = await top();
  for (const q of ["fran", "camarao", "frango com requeijao", "pizza", "x"]) {
    await search(page).fill(q);
    await page.waitForTimeout(350);
    expect(await top(), q).toBe(base);
  }
  await search(page).fill("");
  await page.waitForTimeout(350);
  await ficha(page, /^Mini/).click();
  expect(await top()).toBe(base);
});

test("rodapé encosta no fim da janela quando a página é curta", async ({ page }) => {
  await page.goto("/cardapio?q=pizza");
  await ready(page);
  const bottom = await page.locator("footer").evaluate((e) => Math.round(e.getBoundingClientRect().bottom + scrollY));
  const vh = await page.evaluate(() => innerHeight);
  expect(bottom).toBeGreaterThanOrEqual(vh - 1);
  await page.goto("/nao-existe");
  expect(await page.locator("footer").evaluate((e) => Math.round(e.getBoundingClientRect().bottom + scrollY))).toBeGreaterThanOrEqual(vh - 1);
});

test("360 px: fichas em grade de 2 colunas iguais", async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 });
  await page.goto("/cardapio");
  await ready(page);
  const boxes = await page.locator(".mt-ficha").evaluateAll((els) => els.map((e) => e.getBoundingClientRect()));
  expect(boxes).toHaveLength(5);
  expect(new Set(boxes.map((b) => Math.round(b.width))).size).toBe(1);
  expect(new Set(boxes.map((b) => Math.round(b.left))).size).toBe(2);
  expect(new Set(boxes.map((b) => Math.round(b.top))).size).toBe(3); // 3 linhas: compacto
});

test.describe("360 px com fonte 130%", () => {
  test("estados sem corte, sem overflow, alvos >= 44px e axe limpo", async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 740 });
    for (const url of ["/cardapio", "/cardapio?q=fran", "/cardapio?cat=mini&q=queijo", "/cardapio?q=pizza"]) {
      await page.goto(url);
      await ready(page);
      await page.addStyleTag({ content: "html { font-size: 130% !important; }" });
      expect(await overflow(page), url).toEqual([]);
      expect(await small(page), url).toEqual([]);
      expect(await axe(page), url).toEqual([]);
    }
    // a barra não é fixa: nada cobre o campo em foco nem as âncoras
    await page.goto("/cardapio");
    await ready(page);
    await search(page).fill("limao");
    expect(await page.evaluate(() => getComputedStyle(document.querySelector(".mt")!).position)).toBe("static");
  });
});
