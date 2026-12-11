import { expect, test, type Page } from "@playwright/test";
import { pickDate } from "./pick-date";

// Fonte do sistema ampliada (130% e 160%) em 320 e 360 px: nada pode estourar a largura nem cortar texto, em todas as rotas.
test.use({ baseURL: "http://localhost:3105", timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

/** Rotas verificadas em dois sites: o demo novo da Lena (:3101) e a fixture no formato antigo, com muitos sabores (:3105). */
const SERVERS = [
  { label: "demo", base: "http://localhost:3101", routes: ["/", "/cardapio", "/cardapio?q=frango", "/cardapio?cat=tortas-doces", "/cardapio?cat=empadas", "/cardapio?cat=quiches", "/cardapio?cat=salgados", "/cardapio?q=pizza", "/encomendar", "/contato", "/nao-existe"] },
  { label: "busca", base: "http://localhost:3105", routes: ["/", "/cardapio", "/cardapio?q=fran", "/cardapio?cat=mini", "/cardapio?cat=especiais&q=queijo", "/cardapio?q=pizza", "/encomendar", "/contato", "/nao-existe"] },
];
const NOW = new Date("2026-11-13T10:10:00-03:00");

async function bigFont(page: Page, pct: number) {
  await page.addStyleTag({ content: `html { font-size: ${pct}% !important; }` });
}

/** Overflow horizontal da página e elementos que passam da borda ou cortam o próprio texto. */
async function overflowProblems(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const out: string[] = [];
    const doc = document.documentElement;
    if (doc.scrollWidth > doc.clientWidth) out.push(`página: scrollWidth ${doc.scrollWidth} > ${doc.clientWidth}`);
    for (const el of Array.from(document.querySelectorAll<HTMLElement>("body *"))) {
      const cs = getComputedStyle(el);
      if (cs.display === "none" || cs.visibility === "hidden" || el.closest(".visually-hidden, .skip-link, svg, [hidden]")) continue;
      const r = el.getBoundingClientRect();
      if (r.width === 0 || r.height === 0) continue;
      // Elementos decorativos giram/saem de propósito (carimbo, fita): só importa texto e controles.
      const text = (el.childNodes.length > 0 && Array.from(el.childNodes).some((n) => n.nodeType === 3 && (n.textContent ?? "").trim())) || /^(BUTTON|INPUT|SELECT|TEXTAREA|A)$/.test(el.tagName);
      if (!text) continue;
      if (cs.display !== "inline" && el.scrollWidth > el.clientWidth + 1 && cs.overflowX !== "auto" && cs.overflowX !== "scroll") {
        out.push(`${el.tagName.toLowerCase()}.${el.className} "${(el.textContent ?? "").trim().slice(0, 30)}" scroll ${el.scrollWidth}>${el.clientWidth}`);
      }
      if (r.right > window.innerWidth + 1 || r.left < -1) {
        out.push(`${el.tagName.toLowerCase()}.${el.className} "${(el.textContent ?? "").trim().slice(0, 30)}" fora da tela ${Math.round(r.left)}..${Math.round(r.right)}`);
      }
    }
    return out;
  });
}

for (const width of [320, 360]) {
  for (const pct of [130, 160]) {
    test.describe(`${width}px com fonte ${pct}%`, () => {
      test.beforeEach(async ({ page }) => {
        await page.setViewportSize({ width, height: 740 });
        await page.clock.setFixedTime(NOW);
      });

      for (const { label, base, routes } of SERVERS) {
      for (const route of routes) {
        test(`${label} ${route}: sem overflow horizontal nem texto cortado`, async ({ page }) => {
          await page.goto(base + route);
          await page.waitForLoadState("networkidle");
          await bigFont(page, pct);
          expect(await overflowProblems(page)).toEqual([]);
        });
      }
      }

      test("/encomendar: avisos, resumo de erros, confirmação e pedido restaurado", async ({ page }) => {
        await page.goto("/encomendar?sabor=nao-existe");
        await page.locator(".ob[data-ready=true]").waitFor();
        await bigFont(page, pct);
        expect(await overflowProblems(page)).toEqual([]);
        await page.getByRole("textbox", { name: "Quantidade de Frango", exact: true }).fill("1200");
        await page.getByRole("textbox", { name: "Quantidade de Palmito", exact: true }).fill("400");
        await page.locator("#ob-notes").fill("n".repeat(400));
        expect(await overflowProblems(page)).toEqual([]);
        await page.getByRole("button", { name: "Limpar pedido" }).click();
        expect(await overflowProblems(page)).toEqual([]);
        await page.getByRole("button", { name: "Manter" }).click();
        await page.getByRole("button", { name: "Copiar mensagem" }).click();
        await expect(page.locator(".ob-errsum")).toBeVisible();
        expect(await overflowProblems(page)).toEqual([]);
        await page.reload();
        await page.locator(".ob[data-ready=true]").waitFor();
        await bigFont(page, pct);
        await expect(page.locator(".ob-restored")).toBeVisible();
        expect(await overflowProblems(page)).toEqual([]);
      });

      test("/encomendar com entrega, erros e sabores", async ({ page }) => {
        await page.goto("/encomendar");
        await page.locator(".ob[data-ready=true]").waitFor();
        await bigFont(page, pct);
        await page.getByRole("radio", { name: /Entrega/ }).check();
        expect(await overflowProblems(page)).toEqual([]);
        await page.getByRole("button", { name: "Copiar mensagem" }).click();
        expect(await overflowProblems(page)).toEqual([]);
        await pickDate(page, "2026-11-20");
        await page.locator("#ob-time").selectOption("15:30");
        await page.locator("#ob-address").fill("Rua das Flores, 123, Centro, 89010-000");
        await page.getByRole("button", { name: "Aumentar Limão" }).click();
        await page.getByRole("button", { name: /\+12/ }).click();
        await page.locator("body").click({ position: { x: 2, y: 2 } });
        expect(await overflowProblems(page)).toEqual([]);
        // a barra fixa tem 2 linhas e não passa de ~76 px mesmo com fonte ampliada
        const bar = page.getByTestId("ob-bar");
        await expect(bar).toBeVisible();
        expect((await bar.boundingBox())!.height).toBeLessThanOrEqual(pct === 130 ? 100 : 112);
        await expect(bar.locator(".ob-bar-info")).toContainText("empadas");
      });
    });
  }
}

test.describe("revisão mobile: detalhes", () => {
  test("barra fixa a 360 px, fonte normal: no máximo ~64 px e 2 linhas", async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 740 });
    await page.clock.setFixedTime(NOW);
    await page.goto("/encomendar");
    await page.locator(".ob[data-ready=true]").waitFor();
    await page.getByRole("button", { name: "Aumentar Limão" }).click();
    await page.getByRole("button", { name: /\+12/ }).click();
    await page.getByRole("button", { name: /\+6/ }).click();
    await page.locator("body").click({ position: { x: 2, y: 2 } });
    const bar = page.getByTestId("ob-bar");
    await expect(bar).toBeVisible();
    expect((await bar.boundingBox())!.height).toBeLessThanOrEqual(64);
    await expect(bar.locator(".ob-bar-info")).toContainText(/\d+ empadas/);
    await expect(bar.locator(".ob-bar-info span")).toContainText("R$");
  });

  test("tablet 768: Data e Horário alinhados, mesma altura; nav com alvo de 44 px; prévia sem corte", async ({ page }) => {
    await page.setViewportSize({ width: 768, height: 1024 });
    await page.clock.setFixedTime(NOW);
    await page.goto("/encomendar");
    await page.locator(".ob[data-ready=true]").waitFor();
    const [d, t] = await Promise.all([page.locator("#ob-date").boundingBox(), page.locator("#ob-time").boundingBox()]);
    expect(Math.round(d!.height)).toBe(48);
    expect(Math.round(t!.height)).toBe(48);
    expect(Math.round(d!.y)).toBe(Math.round(t!.y));
    for (const h of await page.locator('nav[aria-label="Principal"] a').evaluateAll((els) => els.map((e) => e.getBoundingClientRect().height))) {
      expect(h).toBeGreaterThanOrEqual(44);
    }
    const preview = page.locator(".ob-preview");
    expect(await preview.evaluate((e) => getComputedStyle(e).maxHeight)).toBe("none");
    expect(await preview.evaluate((e) => e.scrollHeight <= e.clientHeight + 1)).toBe(true);
  });

  test("tablet 768 /cardapio: etiquetas em 2 colunas iguais", async ({ page }) => {
    await page.setViewportSize({ width: 768, height: 1024 });
    await page.goto("/cardapio");
    const widths = await page.locator(".tags .tag").evaluateAll((els) => els.map((e) => Math.round(e.getBoundingClientRect().width)));
    expect(new Set(widths).size).toBe(1);
  });

  test("retirada/entrega: fichas de largura igual", async ({ page }) => {
    for (const w of [360, 768, 1280]) {
      await page.setViewportSize({ width: w, height: 800 });
      await page.goto("/encomendar");
      const widths = await page.locator(".ob-radio").evaluateAll((els) => els.map((e) => Math.round(e.getBoundingClientRect().width)));
      expect(new Set(widths).size, `largura ${w}`).toBe(1);
    }
  });

  test("toque: o atalho de caixa não fica amarelo depois do toque (hover só com ponteiro)", async ({ page, isMobile }) => {
    test.skip(!isMobile, "só no projeto de toque");
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto("/encomendar");
    await page.locator(".ob[data-ready=true]").waitFor();
    const chip = page.getByRole("button", { name: /\+12/ });
    await chip.tap();
    await page.locator("body").tap({ position: { x: 2, y: 400 } });
    const bg = await chip.evaluate((e) => getComputedStyle(e).backgroundColor);
    expect(bg).not.toBe("rgb(241, 181, 46)");
  });

  test("/encomendar?sabor=: aviso no topo com role=status e destaque do item", async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto("/encomendar?sabor=frango");
    await page.locator(".ob[data-ready=true]").waitFor();
    const note = page.locator(".ob-pre");
    await expect(page.locator(".ob-top")).toHaveAttribute("role", "status"); // região viva sempre presente; o aviso entra nela
    await expect(note).toContainText("Adicionamos 1 Frango. Pedido: 1 empada.");
    expect((await note.boundingBox())!.y).toBeLessThan(700); // no topo, na primeira dobra
    await expect(page.locator("#item-frango")).toHaveAttribute("data-picked", "true");
    await note.getByRole("link", { name: "Ver o sabor" }).click();
    await expect(page.locator("#item-frango")).toBeInViewport();
  });
});
