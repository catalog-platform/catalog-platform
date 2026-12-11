import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { pickDate } from "./pick-date";

/** Espera o fim das animações (ex.: a revelação do endereço usa opacidade e o axe leria um contraste intermediário). */
const settle = (page: Page) =>
  page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => undefined)))).then(() => undefined);

// Revisão de UX mobile e de tema dos campos (demo das empadas, :3101): nada de texto cortado, alvos de toque
// pequenos, campos brancos nem barra fixa cobrindo controles, em 360 e 390 px, em todas as rotas e estados.
test.use({ baseURL: "http://localhost:3105", timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

const WIDTHS = [360, 390];
/** Rotas verificadas em dois sites: o demo novo da Lena (:3101) e a fixture no formato antigo, com muitos sabores (:3105). */
const SERVERS = [
  { label: "demo", base: "http://localhost:3101", routes: ["/", "/cardapio", "/cardapio?q=frango", "/cardapio?cat=tortas-doces", "/cardapio?cat=empadas", "/cardapio?cat=quiches", "/cardapio?cat=salgados", "/cardapio?q=pizza", "/encomendar", "/contato", "/nao-existe"] },
  { label: "busca", base: "http://localhost:3105", routes: ["/", "/cardapio", "/cardapio?q=fran", "/cardapio?cat=mini", "/cardapio?cat=especiais&q=queijo", "/cardapio?q=pizza", "/encomendar", "/contato", "/nao-existe"] },
];
const NOW = new Date("2026-11-13T10:10:00-03:00");

const axe = async (page: Page) =>
  (await settle(page).then(() => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze())).violations.map(
    (v) => `${v.id}: ${v.help} :: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`,
  );

/** Elementos visíveis (não inline) cujo conteúdo é mais largo que a caixa: texto cortado ou vazando. */
async function clipped(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const out: string[] = [];
    const sel = "button, a, label, legend, h1, h2, h3, dt, dd, small, strong, .ob-btn, .etiqueta-btn, .cat-cta a, .ob-chips button, .link, li, p, span";
    for (const el of Array.from(document.querySelectorAll<HTMLElement>(sel))) {
      const cs = getComputedStyle(el);
      if (cs.display === "inline" || cs.display === "none" || cs.visibility === "hidden" || el.closest("[hidden], .visually-hidden, .skip-link")) continue;
      const r = el.getBoundingClientRect();
      if (r.width === 0 || r.height === 0) continue;
      if (el.scrollWidth > el.clientWidth + 1 && cs.overflowX !== "auto" && cs.overflowX !== "scroll") {
        out.push(`${el.tagName.toLowerCase()}.${el.className} "${(el.textContent ?? "").trim().slice(0, 40)}" (${el.scrollWidth}>${el.clientWidth})`);
      }
      if (r.right > window.innerWidth + 1 || r.left < -1) {
        out.push(`${el.tagName.toLowerCase()}.${el.className} fora da tela (${Math.round(r.left)}..${Math.round(r.right)})`);
      }
    }
    return out;
  });
}

/** Controles de toque com menos de 44 px (altura ou largura). */
async function smallTargets(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const out: string[] = [];
    const sel = [
      "button",
      "input:not([type=hidden])",
      "select",
      "textarea",
      ".ob-radio",
      ".ob-btn",
      ".etiqueta-btn",
      ".cat-cta a",
      ".act .link",
      ".link-sub",
      ".nav-toggle",
      ".brand",
      'nav[aria-label="Principal"] a',
    ].join(",");
    for (const el of Array.from(document.querySelectorAll<HTMLElement>(sel))) {
      const cs = getComputedStyle(el);
      if (cs.display === "none" || cs.visibility === "hidden" || el.closest(".visually-hidden, .skip-link")) continue;
      // O rádio nativo fica dentro da ficha (label.ob-radio), que é o alvo de toque.
      if (el instanceof HTMLInputElement && el.type === "radio") continue;
      const r = el.getBoundingClientRect();
      if (r.width === 0 || r.height === 0) continue;
      if (r.height < 43.5 || r.width < 43.5) out.push(`${el.tagName.toLowerCase()}.${el.className} "${(el.textContent ?? "").trim().slice(0, 30)}" ${Math.round(r.width)}x${Math.round(r.height)}`);
    }
    return out;
  });
}

/** Campos de formulário com fundo branco puro (fora do tema). */
async function whiteFields(page: Page): Promise<string[]> {
  return page.evaluate(() =>
    Array.from(document.querySelectorAll<HTMLElement>("input, select, textarea"))
      .filter((el) => getComputedStyle(el).backgroundColor === "rgb(255, 255, 255)")
      .map((el) => `${el.tagName.toLowerCase()}#${el.id}`),
  );
}

async function fillOrderStates(page: Page) {
  await page.goto("/encomendar");
  await page.locator(".ob[data-ready=true]").waitFor();
}

for (const width of WIDTHS) {
  test.describe(`viewport ${width}`, () => {
    test.beforeEach(async ({ page }) => {
      await page.setViewportSize({ width, height: 800 });
      await page.clock.setFixedTime(NOW);
    });

    for (const { label, base, routes } of SERVERS) {
      for (const route of routes) {
      test(`${label} ${route}: sem texto cortado, alvos >= 44px, sem campo branco e axe limpo`, async ({ page }) => {
        await page.goto(base + route);
        await page.waitForLoadState("networkidle");
        expect(await clipped(page)).toEqual([]);
        expect(await smallTargets(page)).toEqual([]);
        expect(await whiteFields(page)).toEqual([]);
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
        expect(await axe(page)).toEqual([]);
      });
    }
      }

    test("/encomendar com Entrega, erros e sabores: mesma verificação em cada estado", async ({ page }) => {
      await fillOrderStates(page);
      // 1) entrega selecionada (campo de endereço aberto)
      await page.getByRole("radio", { name: /Entrega/ }).check();
      expect(await clipped(page)).toEqual([]);
      expect(await smallTargets(page)).toEqual([]);
      expect(await whiteFields(page)).toEqual([]);
      expect(await axe(page)).toEqual([]);
      // 2) com erros de validação
      await page.getByRole("button", { name: "Copiar mensagem" }).click();
      await expect(page.locator("#err-address")).toBeVisible();
      expect(await clipped(page)).toEqual([]);
      expect(await smallTargets(page)).toEqual([]);
      expect(await whiteFields(page)).toEqual([]);
      expect(await axe(page)).toEqual([]);
      // 3) preenchido, com sabores (barra fixa visível)
      await pickDate(page, "2026-11-20");
      await page.locator("#ob-time").selectOption("15:30");
      await page.locator("#ob-address").fill("Rua das Flores, 123, Centro");
      await page.getByRole("button", { name: "Aumentar Limão" }).click();
      await page.getByRole("button", { name: "+12 dúzia" }).click();
      await page.locator("body").click({ position: { x: 2, y: 2 } });
      await expect(page.getByTestId("ob-bar")).toBeVisible();
      expect(await clipped(page)).toEqual([]);
      expect(await smallTargets(page)).toEqual([]);
      expect(await whiteFields(page)).toEqual([]);
      expect(await axe(page)).toEqual([]);
    });

    test("/encomendar: avisos de limite, pedido restaurado, confirmação de limpar e sabor inexistente", async ({ page }) => {
      test.setTimeout(75_000); // seis passagens do axe em estados diferentes
      await page.goto("/encomendar?sabor=nao-existe");
      await page.locator(".ob[data-ready=true]").waitFor();
      await expect(page.locator(".ob-pre-warn")).toBeVisible();
      expect(await clipped(page)).toEqual([]);
      expect(await axe(page)).toEqual([]);
      await page.getByRole("textbox", { name: "Quantidade de Palmito", exact: true }).fill("400");
      await page.getByRole("textbox", { name: "Quantidade de Frango", exact: true }).fill("1200");
      await page.locator("#ob-notes").fill("n".repeat(400));
      for (const t of ["Máximo de 999 por sabor", "Texto cortado em 280 caracteres", "Pedido grande: combine prazo e entrega na conversa"]) {
        await expect(page.getByText(t).first()).toBeVisible();
      }
      expect(await clipped(page)).toEqual([]);
      expect(await smallTargets(page)).toEqual([]);
      expect(await whiteFields(page)).toEqual([]);
      expect(await axe(page)).toEqual([]);
      await page.getByRole("button", { name: "Limpar pedido" }).click();
      await expect(page.getByRole("button", { name: "Sim, limpar" })).toBeVisible();
      expect(await clipped(page)).toEqual([]);
      expect(await smallTargets(page)).toEqual([]);
      expect(await axe(page)).toEqual([]);
      await page.getByRole("button", { name: "Manter" }).click();
      await page.getByRole("button", { name: "Copiar mensagem" }).click();
      await expect(page.locator(".ob-errsum")).toBeVisible();
      expect(await clipped(page)).toEqual([]);
      expect(await smallTargets(page)).toEqual([]);
      expect(await axe(page)).toEqual([]);
      await page.reload();
      await page.locator(".ob[data-ready=true]").waitFor();
      await expect(page.locator(".ob-restored")).toBeVisible();
      expect(await clipped(page)).toEqual([]);
      expect(await axe(page)).toEqual([]);
    });

    test("atalhos de caixa: colunas iguais, mesma altura e rótulo curto", async ({ page }) => {
      await fillOrderStates(page);
      const boxes = await page.locator(".ob-chips button").evaluateAll((els) => els.map((e) => e.getBoundingClientRect()));
      expect(boxes).toHaveLength(3);
      expect(new Set(boxes.map((b) => Math.round(b.top))).size).toBe(1); // uma linha só
      expect(new Set(boxes.map((b) => Math.round(b.height))).size).toBe(1);
      expect(new Set(boxes.map((b) => Math.round(b.width))).size).toBe(1);
      await expect(page.locator(".ob-chips button strong")).toHaveText(["+6", "+12", "+100"]);
      await expect(page.locator(".ob-chips button small")).toHaveText(["meia dúzia", "dúzia", "cento"]);
    });

    test("barra fixa: some sem itens e com o teclado aberto, e nunca cobre o controle em foco", async ({ page }) => {
      await fillOrderStates(page);
      const bar = page.getByTestId("ob-bar");
      await expect(bar).toBeHidden();
      await page.getByRole("button", { name: "Aumentar Frango", exact: true }).click();
      await page.evaluate(() => window.scrollTo(0, 0)); // longe do resumo (que esconde a barra por conta própria)
      await expect(bar).toBeVisible();
      // campo de texto em foco = teclado aberto: a barra sai da frente
      await page.locator("#ob-name").focus();
      await expect(bar).toBeHidden();
      await page.locator("#ob-name").blur();
      await page.evaluate(() => window.scrollTo(0, 0));
      await expect(bar).toBeVisible();
      // foco por teclado em controles perto do rodapé não fica sob a barra
      for (const radio of await page.getByRole("radio").all()) {
        await radio.focus();
        await expect
          .poll(async () => {
            const [r, b] = await Promise.all([radio.boundingBox(), bar.boundingBox()]);
            return !b || !r || r.y + r.height <= b.y + 1; // sem barra visível, nada a cobrir
          })
          .toBe(true);
      }
    });

    test("botões do resumo: largura total, mesma altura e sem vazio abaixo", async ({ page }) => {
      await fillOrderStates(page);
      const boxes = await page.locator(".ob-actions .ob-btn").evaluateAll((els) => els.map((e) => e.getBoundingClientRect()));
      expect(boxes.length).toBe(2);
      expect(Math.round(boxes[0]!.width)).toBe(Math.round(boxes[1]!.width));
      expect(Math.round(boxes[0]!.height)).toBe(Math.round(boxes[1]!.height));
      const sum = (await page.locator(".ob-sum").boundingBox())!;
      expect(boxes[0]!.width).toBeGreaterThan(sum.width - 60); // ocupa a largura do cartão
      // a região de status vazia não reserva altura
      expect(await page.locator(".ob-status").evaluate((e) => e.getBoundingClientRect().height)).toBeLessThan(2);
    });

    test("cardápio: Mini em 2 colunas, preço em uma linha, um CTA por categoria e nada de 'Perguntar pelo WhatsApp'", async ({ page }) => {
      await page.goto("/cardapio");
      const cols = await page.locator(".mini .fila li").evaluateAll((els) => new Set(els.map((e) => Math.round(e.getBoundingClientRect().left))).size);
      expect(cols).toBe(2);
      const price = page.locator(".mini .fila li").first().locator(".pr");
      await expect(price).toContainText("R$ 4,50");
      expect(await price.locator("small").evaluate((e) => e.getBoundingClientRect().top)).toBeGreaterThan(
        await price.evaluate((e) => e.getBoundingClientRect().top),
      );
      await expect(page.getByText("Perguntar pelo WhatsApp")).toHaveCount(0);
      await expect(page.getByRole("link", { name: /^Encomendar estes sabores/ })).toHaveCount(4);
      await expect(page.getByRole("link", { name: "Pedir Frango", exact: true })).toHaveAttribute("href", "/encomendar?sabor=frango");
    });

    test("home: o carimbo não cobre nenhuma empada, fica na largura da caixa e a legenda ocupa a largura toda", async ({ page }) => {
      await page.goto("/");
      // mede a posição final: o carimbo entra com "bate" (escala 1,6 e opacidade 0) e a caixa girada dele cresce durante a animação
      await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => undefined))));
      const [tray, stamp, caption] = await Promise.all([
        page.locator(".bandeja").boundingBox(),
        page.locator(".carimbo").boundingBox(),
        page.locator(".legenda").boundingBox(),
      ]);
      expect(stamp!.x).toBeGreaterThanOrEqual(tray!.x - 1);
      expect(stamp!.x + stamp!.width).toBeLessThanOrEqual(tray!.x + tray!.width + 1);
      // o carimbo pende para baixo da bandeja: nenhuma empada (casa da bandeja) fica coberta por ele
      const covered = await page.evaluate(() => {
        const s = document.querySelector(".carimbo")!.getBoundingClientRect();
        // o selo é redondo: usa o círculo inscrito (centro e raio) em vez do retângulo da caixa girada
        const cx = s.left + s.width / 2;
        const cy = s.top + s.height / 2;
        const r = Math.min(s.width, s.height) / 2 - 6;
        return Array.from(document.querySelectorAll<SVGElement>(".bandeja .c svg"))
          .map((e) => e.getBoundingClientRect())
          .filter((b) => {
            const nx = Math.max(b.left, Math.min(cx, b.right));
            const ny = Math.max(b.top, Math.min(cy, b.bottom));
            return Math.hypot(cx - nx, cy - ny) < r - 4;
          }).length;
      });
      expect(covered).toBe(0);
      expect(caption!.width).toBeGreaterThan(width - 70);
    });

    test("contato: nenhum colchete de placeholder visível na comanda", async ({ page }) => {
      await page.goto("/contato");
      expect(await page.locator("body").innerText()).not.toMatch(/\[[^\]]+\]/);
      await page.goto("/cardapio");
      expect(await page.locator("body").innerText()).not.toMatch(/\[[^\]]+\]/);
    });
  });
}

test.describe("campos temáticos (desktop e mobile)", () => {
  test("controles: borda de tinta, raio 0, fonte do tema, select sem seta nativa e fichas nos rádios", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await fillOrderStates(page);
    const style = (sel: string) =>
      page.locator(sel).first().evaluate((e) => {
        const c = getComputedStyle(e);
        return { bg: c.backgroundColor, border: c.borderTopWidth + " " + c.borderTopColor, radius: c.borderTopLeftRadius, font: c.fontFamily, app: c.appearance };
      });
    for (const sel of ["#ob-date", "#ob-time", "#ob-target", "#ob-name", "#ob-notes"]) {
      const s = await style(sel);
      expect(s.bg, sel).not.toBe("rgb(255, 255, 255)");
      expect(s.border, sel).toMatch(/^[23]px rgb\(28, 21, 17\)$/);
      expect(s.radius, sel).toBe("0px");
      expect(s.font, sel).toMatch(/Bitter/i);
    }
    expect((await style("#ob-time")).app).toBe("none");
    const radio = await style('input[type="radio"]');
    expect(radio.app).toBe("none");
    expect(radio.radius).toMatch(/50%|\d+px/);
    // a ficha marcada muda de fundo e o cartão inteiro é clicável
    await page.locator(".ob-radio").nth(1).click();
    expect(await page.locator(".ob-radio").nth(1).evaluate((e) => getComputedStyle(e).backgroundColor)).not.toBe("rgb(235, 215, 176)");
    await expect(page.getByRole("radio", { name: /Entrega/ })).toBeChecked();
  });

  test("estado de erro tem texto e barra lateral, não só cor", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await fillOrderStates(page);
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-date")).toContainText("Escolha a data");
    expect(await page.locator("#ob-date").evaluate((e) => getComputedStyle(e).boxShadow)).toContain("inset");
  });
});
