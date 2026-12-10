import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { pickDate } from "./pick-date";

/** Espera o fim das animações (ex.: a revelação do endereço usa opacidade e o axe leria um contraste intermediário). */
const settle = (page: Page) =>
  page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => undefined)))).then(() => undefined);

// Refinos do montador (demo das empadas, :3101): pedido guardado na aba, ?sabor= limpo da URL, avisos de limite,
// resumo de erros, linha "Como receber" e aviso sem JavaScript.
test.use({ baseURL: "http://localhost:3105", timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

const NOW = new Date("2026-11-13T10:00:00-03:00");
const axe = async (page: Page) =>
  (await settle(page).then(() => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze())).violations.map(
    (v) => `${v.id}: ${v.help} :: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`,
  );
const ready = (page: Page) => page.locator(".ob[data-ready=true]").waitFor();
const qty = (page: Page, name: string) => page.getByRole("textbox", { name: `Quantidade de ${name}`, exact: true });
const preview = (page: Page) => page.locator(".ob-preview");
const open = async (page: Page, url = "/encomendar") => {
  await page.goto(url);
  await ready(page);
};

test.beforeEach(async ({ page }) => {
  await page.clock.setFixedTime(NOW);
});

test.describe("pedido guardado nesta aba", () => {
  test("recarregar restaura sabores, data, horário e dados; aviso de restaurado", async ({ page }) => {
    await open(page);
    await qty(page, "Frango").fill("6");
    await pickDate(page, "2026-11-20");
    await page.locator("#ob-time").selectOption("15:30");
    await page.getByRole("radio", { name: /Entrega/ }).check();
    await page.locator("#ob-address").fill("Rua das Flores, 123, Centro");
    await page.locator("#ob-name").fill("Ana");
    await page.reload();
    await ready(page);
    await expect(qty(page, "Frango")).toHaveValue("6");
    await expect(page.locator("#ob-date")).toContainText("20/11/2026");
    await expect(page.locator("#ob-time")).toHaveValue("15:30");
    await expect(page.getByRole("radio", { name: /Entrega/ })).toBeChecked();
    await expect(page.locator("#ob-address")).toHaveValue("Rua das Flores, 123, Centro");
    await expect(page.locator("#ob-name")).toHaveValue("Ana");
    await expect(preview(page)).toContainText("6 × Frango");
    await expect(page.locator(".ob-restored")).toContainText("restaurado");
    // nada foi para servidor: só sessionStorage (e não localStorage)
    expect(await page.evaluate(() => Object.keys(localStorage).filter((k) => k.startsWith("catalog-order")))).toEqual([]);
    expect(await page.evaluate(() => Object.keys(sessionStorage).filter((k) => k.startsWith("catalog-order")).length)).toBe(1);
  });

  test("ir ao cardápio e voltar mantém o pedido; 'Pedir' soma mais 1 sobre o guardado", async ({ page }) => {
    await open(page);
    await qty(page, "Frango").fill("3");
    await page.goto("/cardapio");
    await page.getByRole("link", { name: "Pedir Frango", exact: true }).click();
    await ready(page);
    await expect(qty(page, "Frango")).toHaveValue("4");
    await expect(page.locator(".ob-pre")).toContainText("Adicionamos 1 Frango. Pedido: 4 empadas. Pedido anterior mantido.");
  });

  test("'Limpar pedido': confirmação com o tamanho, foco em 'Manter', Escape cancela, 'Desfazer' restaura", async ({ page }) => {
    await open(page);
    await expect(page.getByRole("button", { name: "Limpar pedido" })).toHaveCount(0);
    await qty(page, "Limão").fill("100");
    await page.locator("#ob-name").fill("Bia");
    await page.getByRole("button", { name: "Limpar pedido" }).click();
    await expect(page.getByText("Limpar o pedido de 100 empadas?")).toBeVisible();
    await expect(page.getByRole("button", { name: "Manter" })).toBeFocused(); // a opção segura
    await page.keyboard.press("Escape");
    await expect(page.getByRole("button", { name: "Limpar pedido" })).toBeFocused();
    await expect(qty(page, "Limão")).toHaveValue("100");
    await page.getByRole("button", { name: "Limpar pedido" }).click();
    await page.getByRole("button", { name: "Manter" }).click();
    await expect(page.getByRole("button", { name: "Limpar pedido" })).toBeFocused();
    await page.getByRole("button", { name: "Limpar pedido" }).click();
    await page.getByRole("button", { name: "Sim, limpar" }).click();
    await expect(qty(page, "Limão")).toHaveValue("0");
    await expect(page.locator("#ob-name")).toHaveValue("");
    // feedback visível junto de onde a pessoa está, com Desfazer em foco (a tela não rola para longe)
    await expect(page.locator(".ob-undo-msg")).toHaveText("Pedido limpo.");
    await expect(page.getByRole("button", { name: "Desfazer" })).toBeFocused();
    await expect(page.getByRole("button", { name: "Desfazer" })).toBeInViewport();
    await expect(page.getByTestId("ob-summary-status")).toHaveText("Escolha os sabores."); // sem segundo anúncio
    expect(await page.evaluate(() => Object.keys(sessionStorage).filter((k) => k.startsWith("catalog-order")))).toEqual([]);
    await page.getByRole("button", { name: "Desfazer" }).click();
    await expect(qty(page, "Limão")).toHaveValue("100");
    await expect(page.locator("#ob-name")).toHaveValue("Bia");
    await expect(page.locator(".ob-status")).toHaveText("Pedido de volta.");
    // limpar de novo e deixar o Desfazer expirar
    await page.getByRole("button", { name: "Limpar pedido" }).click();
    await page.getByRole("button", { name: "Sim, limpar" }).click();
    await expect(page.getByRole("button", { name: "Desfazer" })).toBeVisible();
    await page.clock.fastForward(11_000);
    await expect(page.getByRole("button", { name: "Desfazer" })).toHaveCount(0);
    await page.reload();
    await ready(page);
    await expect(qty(page, "Limão")).toHaveValue("0");
    await expect(page.locator(".ob-restored")).toHaveCount(0);
  });

  test("copiar a mensagem NÃO limpa o pedido", async ({ page, context }) => {
    await context.grantPermissions(["clipboard-read", "clipboard-write"]).catch(() => {});
    await open(page);
    await qty(page, "Frango").fill("2");
    await pickDate(page, "2026-11-20");
    await page.locator("#ob-time").selectOption("15:30");
    await page.getByRole("radio", { name: /Retirada/ }).check();
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(qty(page, "Frango")).toHaveValue("2");
    await page.reload();
    await ready(page);
    await expect(qty(page, "Frango")).toHaveValue("2");
  });

  test("armazenamento bloqueado: o montador continua funcionando", async ({ page }) => {
    await page.addInitScript(() => {
      Object.defineProperty(window, "sessionStorage", {
        get() {
          throw new DOMException("bloqueado", "SecurityError");
        },
      });
    });
    await open(page);
    await qty(page, "Frango").fill("5");
    await expect(preview(page)).toContainText("5 × Frango");
  });

  test("conteúdo guardado inválido é ignorado", async ({ page }) => {
    await page.addInitScript(() => {
      sessionStorage.setItem("catalog-order:" + "lena", "{lixo");
    });
    await open(page);
    await expect(qty(page, "Frango")).toHaveValue("0");
  });

  test("textos: nada é enviado a servidor; fica só neste aparelho e nesta aba", async ({ page }) => {
    await open(page);
    await expect(page.locator(".ob-fixed").nth(1)).toContainText("Nada é enviado a servidor. O pedido fica só neste aparelho, nesta aba, até você fechar a aba ou limpar o pedido.");
    await page.getByRole("radio", { name: /Entrega/ }).check();
    await expect(page.getByText("Fica só neste aparelho, nesta aba, até você fechar ou limpar o pedido.")).toBeVisible();
    await expect(page.locator("body")).not.toContainText("não guarda seus dados");
    await expect(page.locator("body")).not.toContainText("Nada do que você preenche aqui é guardado");
  });
});

test.describe("?sabor=", () => {
  test("soma 1, sai da URL e recarregar não soma de novo", async ({ page }) => {
    await open(page, "/encomendar?sabor=frango");
    await expect(qty(page, "Frango")).toHaveValue("1");
    await expect(page.locator(".ob-pre")).toContainText("Adicionamos 1 Frango. Pedido: 1 empada.");
    await expect.poll(() => new URL(page.url()).search).toBe("");
    await page.reload();
    await ready(page);
    await expect(qty(page, "Frango")).toHaveValue("1");
    await expect(page.locator(".ob-pre").filter({ hasText: "+1 Frango" })).toHaveCount(0);
  });

  test("outros parâmetros ficam na URL", async ({ page }) => {
    await open(page, "/encomendar?sabor=frango&utm_source=x");
    await expect.poll(() => new URL(page.url()).search).toBe("?utm_source=x");
  });

  test("sabor inexistente: aviso em role=status e nada é adicionado", async ({ page }) => {
    await open(page, "/encomendar?sabor=nao-existe");
    await expect(page.getByRole("status").filter({ hasText: "Não encontramos esse sabor. Escolha abaixo." })).toBeVisible();
    await expect(page.getByTestId("ob-summary-status")).toBeAttached();
    expect(await page.evaluate(() => Array.from(document.querySelectorAll<HTMLInputElement>(".ob-step input")).every((i) => i.value === "0"))).toBe(true);
    await expect.poll(() => new URL(page.url()).search).toBe("");
  });
});

test.describe("limites e avisos", () => {
  test("observações coladas com 400 caracteres: corta em 280 e avisa", async ({ page }) => {
    await open(page);
    await page.locator("#ob-notes").fill("a".repeat(400));
    await expect(page.locator("#ob-notes")).toHaveValue("a".repeat(280));
    await expect(page.getByRole("status").filter({ hasText: "Texto cortado em 280 caracteres" })).toBeVisible();
    await expect(page.locator("#ob-notes-count")).toContainText("280/280");
    await page.locator("#ob-notes").fill("curto");
    await expect(page.getByText("Texto cortado em 280 caracteres")).toHaveCount(0);
  });

  test("1200 na quantidade: corrige para 999 e avisa 'Máximo de 999 por sabor'", async ({ page }) => {
    await open(page);
    await qty(page, "Frango").fill("1200");
    await expect(qty(page, "Frango")).toHaveValue("999");
    await expect(page.locator("#item-frango .ob-row-warn")).toHaveText("Máximo de 999 por sabor");
    await qty(page, "Frango").fill("12");
    await expect(page.getByText("Máximo de 999 por sabor")).toHaveCount(0);
  });

  test("500 ou mais empadas: aviso neutro e os botões continuam", async ({ page }) => {
    await open(page);
    await qty(page, "Frango").fill("300");
    await expect(page.getByText("Pedido grande: combine prazo e entrega na conversa")).toHaveCount(0);
    await qty(page, "Palmito").fill("200");
    await expect(page.getByRole("status").filter({ hasText: "Pedido grande: combine prazo e entrega na conversa" })).toBeVisible();
    await expect(page.getByRole("button", { name: "Copiar mensagem" })).toBeEnabled();
    await qty(page, "Palmito").fill("10");
    await expect(page.getByText("Pedido grande: combine prazo e entrega na conversa")).toHaveCount(0);
  });
});

test.describe("avisos perto do foco e resumo à vista", () => {
  test("999: o aviso fica na linha do sabor (à vista) e o resumo atrasado não repete o anúncio", async ({ page }) => {
    await open(page);
    await qty(page, "Palmito").fill("5000");
    const row = page.locator("#item-palmito .ob-row-warn");
    await expect(row).toHaveText("Máximo de 999 por sabor");
    await expect(row).toBeInViewport();
    await page.waitForTimeout(1200);
    await expect(page.getByTestId("ob-summary-status")).toHaveText(""); // com aviso próprio na tela o resumo fica vazio: sem terceiro anúncio
    // o aviso de pedido grande não é uma segunda região viva enquanto o de 999 está ativo
    await expect(page.getByText("Pedido grande: combine prazo e entrega na conversa")).not.toHaveAttribute("role", "status");
  });

  for (const [w, h] of [[360, 740], [390, 844]] as const) {
    test(`${w}x${h}: ao tocar em Copiar com erros, o resumo 'Faltam:' fica à vista e com o foco`, async ({ page }) => {
      await page.setViewportSize({ width: w, height: h });
      await open(page);
      await qty(page, "Frango").fill("2");
      await page.getByRole("button", { name: "Copiar mensagem" }).click();
      const sum = page.locator(".ob-errsum");
      await expect(sum).toBeFocused();
      await expect(sum).toBeInViewport({ ratio: 1 });
      await expect(sum).toContainText("Faltam:");
      await sum.getByRole("link", { name: "data" }).click();
      await expect(page.locator("#ob-date")).toBeFocused();
    });
  }
});

test.describe("erros", () => {
  test("resumo 'Faltam:' com links para cada campo, role=alert uma vez só, e some ao corrigir", async ({ page }) => {
    await open(page);
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    const sum = page.locator(".ob-errsum");
    await expect(sum).toHaveAttribute("role", "alert");
    await expect(sum).toContainText("Faltam: data, horário, retirada ou entrega e sabores.");
    await expect(page.locator('.ob [role="alert"]')).toHaveCount(1); // erros inline não são alertas
    await expect(page.locator("#err-date")).toContainText("Escolha a data");
    await sum.getByRole("link", { name: "sabores" }).click();
    await expect(page.getByRole("textbox", { name: /^Quantidade de/ }).first()).toBeFocused();
    await sum.getByRole("link", { name: "data" }).click();
    await expect(page.locator("#ob-date")).toBeFocused();
    await pickDate(page, "2026-11-20");
    await page.locator("#ob-time").selectOption("15:30");
    await page.getByRole("radio", { name: /Retirada/ }).check();
    await qty(page, "Frango").fill("1");
    await expect(sum).toHaveCount(0);
    expect(await axe(page)).toEqual([]);
  });

  test("sem horários na data: só a orientação da data, sem 'Escolha o horário.' junto", async ({ page }) => {
    // às 19:00 ainda há horário hoje; às 21:00 (depois do último, 20:00) não sobra nenhum
    await page.clock.install({ time: new Date("2026-11-13T19:00:00-03:00") });
    await open(page);
    await pickDate(page, "2026-11-13");
    await page.clock.runFor("02:00:00");
    await expect(page.locator("#hint-time-none")).toContainText("Sem horários disponíveis");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-time")).toHaveCount(0);
    await expect(page.locator(".ob-errsum").getByRole("link", { name: "horário" })).toHaveCount(0);
  });
});

test.describe("mensagem", () => {
  test("linha de entrega: 'Como receber: Retirada' no modelo padrão", async ({ page }) => {
    await open(page);
    await page.getByRole("radio", { name: /Retirada/ }).check();
    await qty(page, "Frango").fill("1");
    await expect(preview(page)).toContainText("Como receber: Retirada");
    await expect(preview(page)).not.toContainText("Retirada/entrega");
  });
});

test.describe("sem JavaScript", () => {
  test("aviso visível no tema, com o WhatsApp do config, e o formulário oculto", async ({ browser }) => {
    const ctx = await browser.newContext({ javaScriptEnabled: false, baseURL: "http://localhost:3105" });
    const page = await ctx.newPage();
    await page.goto("/encomendar");
    const note = page.locator(".ob-noscript");
    await expect(note).toBeVisible();
    await expect(note).toContainText("O montador precisa de JavaScript. Chame no WhatsApp:");
    await expect(note.getByRole("link")).toHaveAttribute("href", /^https:\/\/wa\.me\/\d+\?text=/);
    await expect(page.locator(".ob-form")).toBeHidden();
    const bg = await note.evaluate((e) => getComputedStyle(e).backgroundColor);
    expect(bg).not.toBe("rgb(255, 255, 255)");
    await ctx.close();
  });

  test("sem número de WhatsApp: texto neutro (fixture sem WhatsApp)", async ({ browser }) => {
    const ctx = await browser.newContext({ javaScriptEnabled: false, baseURL: "http://localhost:3103" });
    const page = await ctx.newPage();
    await page.goto("/encomendar");
    await expect(page.locator(".ob-noscript")).toContainText("O montador precisa de JavaScript. Ative o JavaScript no navegador");
    await expect(page.locator(".ob-noscript a")).toHaveCount(0);
    await ctx.close();
  });
});

test.describe("home sem destaques", () => {
  test("a primeira página é só o hero e o rodapé fecha a janela", async ({ page }) => {
    await page.goto("/");
    await expect(page.getByText("Doces para começar")).toHaveCount(0);
    await expect(page.locator(".destaques")).toHaveCount(0);
    await expect(page.locator("main > section")).toHaveCount(1);
    const { bottom, vh, h } = await page.evaluate(() => ({
      bottom: Math.round(document.querySelector("footer")!.getBoundingClientRect().bottom + scrollY),
      vh: innerHeight,
      h: document.documentElement.scrollHeight,
    }));
    expect(bottom).toBeGreaterThanOrEqual(vh - 1);
    expect(h).toBe(bottom); // nada sobra depois do rodapé
  });
});

test("axe (best-practice) nos estados novos do montador", async ({ page }) => {
  await open(page, "/encomendar?sabor=nao-existe");
  expect(await axe(page)).toEqual([]);
  await qty(page, "Frango").fill("1200");
  await page.locator("#ob-notes").fill("b".repeat(400));
  await qty(page, "Palmito").fill("900");
  await page.getByRole("button", { name: "Limpar pedido" }).click();
  expect(await axe(page)).toEqual([]);
  await page.getByRole("button", { name: "Manter" }).click();
  await page.getByRole("button", { name: "Copiar mensagem" }).click();
  expect(await axe(page)).toEqual([]);
  await page.reload();
  await ready(page);
  expect(await axe(page)).toEqual([]);
});
