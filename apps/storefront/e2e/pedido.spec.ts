import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { DEMO_WA_PREFIX } from "./demo-config";
import { closeCalendar, firstEnabledDay, pickDate } from "./pick-date";

/** Espera o fim das animações (ex.: a revelação do endereço usa opacidade e o axe leria um contraste intermediário). */
const settle = (page: Page) =>
  page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => undefined)))).then(() => undefined);

const violations = async (page: Page) =>
  (await settle(page).then(() => new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice"]).analyze())).violations.map(
    (v) => `${v.id}: ${v.help} ${v.nodes.map((n) => n.html.slice(0, 100) + " " + n.any.map((a) => a.message).join("|")).join(" || ")}`,
  );
const noOverflow = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);

// Data fixa: sexta-feira 13/11/2026, 10:00, em horário de Brasília.
const NOW = new Date("2026-11-13T10:00:00-03:00");
test.use({ timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

/** Abre /encomendar e espera a hidratação (data-ready): preencher antes dela perderia o estado do React. */
async function openOrder(page: Page) {
  await page.goto("/encomendar");
  await page.locator(".ob[data-ready=true]").waitFor();
}

const qty = (page: Page, name: string | RegExp) => page.getByRole("textbox", { name: typeof name === "string" ? `Quantidade de ${name}` : name });
const preview = (page: Page) => page.locator(".ob-preview");

test.describe("montador de pedido: loja com WhatsApp (fixture gama)", () => {
  test.use({ baseURL: "http://localhost:3102" });
  test.beforeEach(async ({ page }) => {
    await page.clock.setFixedTime(NOW);
  });

  async function fillValid(page: Page) {
    await pickDate(page, "2026-11-20");
    await page.locator("#ob-time").selectOption("15:00");
    await page.getByRole("radio", { name: "Entrega" }).check();
    await page.locator("#ob-address").fill("Rua das Flores, 123, Centro");
    await qty(page, "Produto Talão 1 Gama").fill("6");
    await page.getByRole("button", { name: "Aumentar Produto Etiqueta 1 Gama" }).click();
    await page.locator("#ob-name").fill("Ana Souza");
    await page.locator("#ob-notes").fill("Sem cebola & com carinho");
  }

  test("pedido completo: mensagem ao vivo, total estimado e link do WhatsApp com texto codificado", async ({ page }) => {
    await openOrder(page);
    await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1);
    expect(await firstEnabledDay(page)).toBe("2026-11-14"); // agora + 24 h
    await closeCalendar(page);
    await expect(preview(page)).not.toContainText("Para o dia");
    await fillValid(page);
    const text = (await preview(page).textContent())!;
    expect(text).toContain("Olá! Quero encomendar na Forneria Gama Teste:");
    expect(text).toContain("6 × Produto Talão 1 Gama");
    expect(text).toContain("1 × Produto Etiqueta 1 Gama");
    expect(text).toContain("Para o dia sex, 20/11 às 15:00");
    expect(text).toContain("Como receber: Entrega\nEndereço: Rua das Flores, 123, Centro\nNome:");
    expect(text).toContain("Nome: Ana Souza");
    expect(text).toContain("Obs.: Sem cebola & com carinho");
    expect(text).toContain("Total estimado: R$ 37,00"); // 6 x 5,00 + 1 x 7,00
    expect(text).toContain("Pode confirmar a disponibilidade?");
    await expect(page.locator(".ob-totals")).toContainText("7 empadas");
    // A mensagem inteira não é região viva (reanunciaria tudo a cada tecla).
    await expect(page.locator(".ob [aria-live]")).toHaveCount(0);
    await expect(preview(page)).toHaveAttribute("role", "region");
    await expect(page.getByText("O pedido não reserva produtos: a disponibilidade é confirmada na conversa.")).toBeVisible();

    const wa = page.getByRole("link", { name: "Enviar pelo WhatsApp" });
    const href = (await wa.getAttribute("href"))!;
    expect(href.startsWith("https://wa.me/5511922223333?text=")).toBe(true);
    expect(href).toContain("%26"); // & codificado
    expect(href).not.toMatch(/\s/);
    expect(decodeURIComponent(href.split("?text=")[1]!)).toBe(text);
    await expect(page.locator('.ob-primary[aria-disabled="true"]')).toHaveCount(0);
    // Com número, o WhatsApp é o botão primário e vem primeiro.
    await expect(page.locator(".ob-actions .ob-btn").first()).toHaveText("Enviar pelo WhatsApp");
    await expect(page.locator(".ob-actions .ob-primary")).toHaveCount(1);
  });

  test("copiar mensagem: valida, copia e confirma", async ({ page, context }) => {
    await context.grantPermissions(["clipboard-read", "clipboard-write"], { origin: "http://localhost:3102" });
    await openOrder(page);
    await fillValid(page);
    await page.bringToFront();
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator(".ob-status")).toHaveText("Mensagem copiada. Cole no WhatsApp.");
    const clip = await page.evaluate(() => navigator.clipboard.readText());
    expect(clip.replace(/\r\n/g, "\n")).toBe(await preview(page).textContent());
  });

  test("copiar mensagem: se a cópia falhar, orienta a selecionar o texto", async ({ page }) => {
    await page.addInitScript(() => {
      Object.defineProperty(navigator, "clipboard", { value: { writeText: () => Promise.reject(new Error("negado")) } });
      document.execCommand = () => false;
    });
    await openOrder(page);
    await fillValid(page);
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator(".ob-status")).toHaveText("Não foi possível copiar. Selecione o texto e copie.");
    expect(await page.evaluate(() => window.getSelection()?.toString().length ?? 0)).toBeGreaterThan(20);
  });

  test("validação em pt-BR: mensagens ligadas por aria-describedby, foco no primeiro erro, prévia continua", async ({ page }) => {
    await openOrder(page);
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-date")).toHaveText("Escolha a data.");
    await expect(page.locator("#err-time")).toHaveText("Escolha o horário.");
    await expect(page.locator("#err-fulfillment")).toHaveText("Escolha retirada ou entrega.");
    await expect(page.locator("#err-items")).toHaveText("Escolha ao menos uma empada.");
    // o foco vai ao resumo "Faltam: ..." (junto dos botões, à vista); os links levam a cada campo
    await expect(page.locator(".ob-errsum")).toBeFocused();
    await expect(page.locator(".ob-errsum")).toBeInViewport();
    await page.locator(".ob-errsum").getByRole("link", { name: "data" }).click();
    await expect(page.locator("#ob-date")).toBeFocused();
    await expect(page.locator("#ob-date")).toHaveAttribute("aria-describedby", /err-date/);
    await expect(page.locator("#ob-date")).toHaveAttribute("aria-invalid", "true");
    await expect(page.locator(".ob-status")).toHaveText("");
    await expect(preview(page)).toBeVisible();
    expect(await violations(page)).toEqual([]);
    // WhatsApp com pedido inválido também valida e não abre nada.
    // pedido inválido: botão (não link sem destino); ao ativar, mostra o que falta
    await page.getByRole("button", { name: "Enviar pelo WhatsApp" }).click({ force: true });
    await expect(page.locator(".ob-errsum")).toBeFocused();
    // Corrigir tira o erro.
    await pickDate(page, "2026-11-20");
    await expect(page.locator("#err-date")).toHaveCount(0);
  });

  test("foco vai ao primeiro erro mesmo quando a data está certa", async ({ page }) => {
    await openOrder(page);
    await pickDate(page, "2026-11-20");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator(".ob-errsum")).toBeFocused();
    await expect(page.locator(".ob-errsum")).not.toContainText("data");
    await page.locator(".ob-errsum").getByRole("link", { name: "horário" }).click();
    await expect(page.locator("#ob-time")).toBeFocused();
  });

  test("data passada, antes do prazo e dia bloqueado (domingo) aparecem riscados e não podem ser escolhidos", async ({ page }) => {
    await openOrder(page);
    await page.locator("#ob-date").click();
    const day = (iso: string) => page.locator(`.ob-cal [data-day="${iso}"]`);
    await expect(day("2026-11-12")).toBeDisabled(); // passada / antes de agora + 24 h
    await expect(day("2026-11-13")).toBeDisabled(); // hoje: antes do prazo
    await expect(day("2026-11-14")).toBeEnabled();
    await expect(day("2026-11-22")).toBeDisabled(); // domingo bloqueado
    await expect(day("2026-11-22")).toHaveAccessibleName(/indisponível/);
    await expect(page.locator("#ob-date")).toHaveText(/Escolha a data/);
  });

  test("atalhos de caixa somam ao sabor escolhido; − e + respeitam o mínimo 0", async ({ page }) => {
    await openOrder(page);
    await expect(page.getByLabel("Somar caixa a:")).toBeVisible();
    await page.locator("#ob-target").selectOption({ label: "Produto Etiqueta 1 Gama" });
    await page.getByRole("button", { name: /\+6\s+meia dúzia/ }).click();
    await page.getByRole("button", { name: /\+6\s+meia dúzia/ }).click();
    await expect(qty(page, "Produto Etiqueta 1 Gama")).toHaveValue("12");
    await page.getByRole("button", { name: "Aumentar Produto Talão 1 Gama" }).click();
    const minus = page.getByRole("button", { name: "Diminuir Produto Talão 1 Gama" });
    await minus.click();
    await expect(qty(page, "Produto Talão 1 Gama")).toHaveValue("0");
    await qty(page, "Produto Talão 1 Gama").fill("99999");
    await expect(qty(page, "Produto Talão 1 Gama")).toHaveValue("999");
    await qty(page, "Produto Talão 1 Gama").fill("abc");
    await expect(qty(page, "Produto Talão 1 Gama")).toHaveValue("0");
    await expect(preview(page)).toContainText("12 × Produto Etiqueta 1 Gama");
  });

  test("observações limitadas a 280 caracteres", async ({ page }) => {
    await openOrder(page);
    await page.locator("#ob-notes").fill("x".repeat(400));
    await expect(page.locator("#ob-notes-count")).toHaveText("280/280 caracteres");
  });

  test("sem overflow, alvos de toque >= 44px e axe limpo", async ({ page }) => {
    await openOrder(page);
    expect(await noOverflow(page)).toBe(true);
    const sizes = await page.locator(".ob-step button, .ob-chips button, .ob-sum .ob-btn, .ob-radio").evaluateAll((els) =>
      els.map((e) => {
        const r = e.getBoundingClientRect();
        return Math.min(r.width, r.height);
      }),
    );
    expect(Math.min(...sizes)).toBeGreaterThanOrEqual(44);
    expect(await violations(page)).toEqual([]);
  });

  test("nenhuma requisição externa e nada é enviado ao servidor ao preencher", async ({ page }) => {
    const external: string[] = [];
    const posts: string[] = [];
    page.on("request", (r) => {
      if (new URL(r.url()).hostname !== "localhost") external.push(r.url());
      if (r.method() !== "GET") posts.push(r.method() + " " + r.url());
    });
    await page.goto("/encomendar", { waitUntil: "networkidle" });
    await fillValid(page);
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    expect(external).toEqual([]);
    expect(posts).toEqual([]);
    // nada em localStorage; o sessionStorage (só esta aba) guarda o pedido sob uma única chave
    expect(await page.evaluate(() => localStorage.length)).toBe(0);
    expect(await page.evaluate(() => Object.keys(sessionStorage).filter((k) => !k.startsWith("catalog-order:")))).toEqual([]);
  });
});

test.describe("montador de pedido: acessibilidade do resumo, barra mobile e limites", () => {
  test.use({ baseURL: "http://localhost:3102" });
  test.beforeEach(async ({ page }) => {
    await page.clock.setFixedTime(NOW);
  });

  test("resumo para leitor de tela: curto, atrasado e sem spam", async ({ page }) => {
    await openOrder(page);
    const live = page.getByTestId("ob-summary-status");
    await expect(live).toHaveText("Escolha os sabores.");
    // Observa quantas vezes o texto do anúncio muda enquanto se clica rápido.
    await page.evaluate(() => {
      const el = document.querySelector('[data-testid="ob-summary-status"]')!;
      const w = window as unknown as { __changes: string[] };
      w.__changes = [];
      new MutationObserver(() => w.__changes.push(el.textContent ?? "")).observe(el, {
        childList: true,
        characterData: true,
        subtree: true,
      });
    });
    const plus = page.getByRole("button", { name: "Aumentar Produto Talão 1 Gama" });
    for (let i = 0; i < 5; i++) await plus.click();
    await page.getByRole("button", { name: "Aumentar Produto Etiqueta 1 Gama" }).click();
    await expect(live).toHaveText("6 empadas, total estimado R$ 32,00.");
    await page.waitForTimeout(1200);
    const changes = await page.evaluate(() => (window as unknown as { __changes: string[] }).__changes);
    expect(changes).toEqual(["6 empadas, total estimado R$ 32,00."]); // um único anúncio, com o valor final
    expect(((await live.textContent()) ?? "").length).toBeLessThan(60);
    await expect(live).toHaveAttribute("role", "status");
  });

  test("pedido muito grande: avisa e orienta a copiar a mensagem", async ({ page }) => {
    await openOrder(page);
    await pickDate(page, "2026-11-20");
    await page.locator("#ob-time").selectOption("15:00");
    await page.getByRole("radio", { name: "Entrega" }).check();
    const inputs = page.getByRole("textbox", { name: /^Quantidade de Produto/ });
    const n = await inputs.count();
    for (let i = 0; i < n; i++) await inputs.nth(i).fill("999");
    await page.locator("#ob-notes").fill("é ".repeat(140));
    const off = page.getByRole("button", { name: /Enviar pelo WhatsApp/ });
    await expect(off).toHaveAttribute("aria-disabled", "true");
    await expect(off).toContainText("Pedido muito grande, use Copiar mensagem.");
    await expect(page.locator(".ob-actions .ob-primary")).toHaveText("Copiar mensagem");
    await expect(page.locator('a[href*="wa.me"]')).toHaveCount(0);
  });

  test("virada de dia com antecedência: a primeira data aceita acompanha o relógio", async ({ page }) => {
    // 13/11 10:00 com 24 h de antecedência: 14/11 ainda tem horário (12:00 e 15:00); à meia-noite o dia 14 inteiro
    // fica antes de agora + 24 h e a primeira data seria 15/11. Nesta fixture o domingo é dia bloqueado
    // (order.blockedWeekdays = [0]), e a data sugerida pula dias bloqueados: a primeira data passa a ser segunda, 16/11.
    await page.clock.install({ time: new Date("2026-11-13T10:00:00-03:00") });
    await openOrder(page);
    expect(await firstEnabledDay(page)).toBe("2026-11-14");
    await closeCalendar(page);
    await page.clock.runFor("14:00:00");
    expect(await firstEnabledDay(page)).toBe("2026-11-16");
  });

  test("antecedência considera o horário: data já escolhida perde os horários quando o relógio avança", async ({ page }) => {
    // 14/11 às 15:00 cumpre 24 h às 10:00 de 13/11, mas não às 23:58: a data escolhida fica sem horários.
    await page.clock.install({ time: new Date("2026-11-13T10:00:00-03:00") });
    await openOrder(page);
    await pickDate(page, "2026-11-14");
    await page.clock.runFor("13:58:00");
    await expect(page.locator("#ob-time option")).toHaveCount(1); // só "Escolha o horário"
    await expect(page.locator("#hint-time-none")).toHaveText("Sem horários disponíveis nesta data, escolha outra data.");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    // sem horário nenhum na data, a orientação é a da data: não pede também o horário
    await expect(page.locator("#err-time")).toHaveCount(0);
    await expect(page.locator("#err-date")).toBeVisible();
    await pickDate(page, "2026-11-16");
    await expect(page.locator("#hint-time-none")).toHaveCount(0);
    await page.locator("#ob-time").selectOption("15:00");
    await expect(page.locator("#err-time")).toHaveCount(0);
  });

  test("mobile: barra fixa com resumo e 'Ver mensagem' leva ao resumo; no desktop não existe", async ({ page, isMobile }) => {
    await openOrder(page);
    const bar = page.getByTestId("ob-bar");
    if (!isMobile) {
      await expect(bar).toBeHidden();
      return;
    }
    await expect(bar).toBeHidden(); // sem itens a barra não aparece (não cobre as opções da primeira dobra)
    await expect(page.locator(".ob-totals")).toHaveText("Escolha os sabores");
    await page.getByRole("button", { name: "Aumentar Produto Talão 1 Gama" }).click();
    await expect(bar).toBeVisible();
    await expect(bar).toContainText("1 empada");
    await expect(bar).toContainText("R$ 5,00");
    const box = (await bar.boundingBox())!;
    expect(box.y + box.height).toBeGreaterThan(page.viewportSize()!.height - 2); // colada no rodapé
    await bar.getByRole("link", { name: "Ver mensagem" }).click();
    await expect(page.locator("#ob-sum-title")).toBeInViewport();
    await expect(page.locator("#ob-sum-title")).toBeFocused();
    await expect(bar).toBeHidden(); // resumo à vista: a barra sai da frente dos botões
    expect(await noOverflow(page)).toBe(true);
  });

  test("headings sem salto: h1, depois h2 de categorias e do resumo", async ({ page }) => {
    await openOrder(page);
    const levels = await page.locator("h1, h2, h3, h4").evaluateAll((els) => els.map((e) => Number(e.tagName[1])));
    expect(levels[0]).toBe(1);
    for (let i = 1; i < levels.length; i++) expect(levels[i]! - levels[i - 1]!).toBeLessThanOrEqual(1);
  });
});

test.describe("montador de pedido: horários de hoje (demo, de 30 em 30 min)", () => {
  test.use({ baseURL: "http://localhost:3105" });

  test("o relógio avança e o horário escolhido some: select, prévia e validação o tratam como vazio", async ({ page }) => {
    await page.clock.install({ time: new Date("2026-11-13T10:10:00-03:00") });
    await openOrder(page);
    await pickDate(page, "2026-11-13");
    await page.locator("#ob-time").selectOption("10:30");
    await qty(page, "Frango").first().fill("1");
    await expect(preview(page)).toContainText("Para o dia sex, 13/11 às 10:30");
    await page.clock.runFor("00:30:00"); // 10:40: o slot de 10:30 já passou
    await expect(page.locator("#ob-time")).toHaveValue("");
    await expect(page.locator("#ob-time option").nth(1)).toHaveText("11:00");
    await expect(preview(page)).not.toContainText("10:30");
    await expect(preview(page)).toContainText("Para o dia sex, 13/11\n");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-time")).toHaveText("Escolha o horário.");
  });

  test("hoje, horários que já passaram saem da lista; outra data traz todos", async ({ page }) => {
    await page.clock.setFixedTime(new Date("2026-11-13T10:10:00-03:00"));
    await openOrder(page);
    await pickDate(page, "2026-11-13");
    const options = page.locator("#ob-time option");
    await expect(options.nth(1)).toHaveText("10:30");
    await expect(options.filter({ hasText: "10:00" })).toHaveCount(0);
    await expect(options.filter({ hasText: "08:00" })).toHaveCount(0);
    await pickDate(page, "2026-11-14");
    await expect(options).toHaveCount(26);
    await expect(options.nth(1)).toHaveText("08:00");
  });

  test("trocar para hoje descarta um horário que já passou", async ({ page }) => {
    await page.clock.setFixedTime(new Date("2026-11-13T10:10:00-03:00"));
    await openOrder(page);
    await pickDate(page, "2026-11-14");
    await page.locator("#ob-time").selectOption("09:00");
    await pickDate(page, "2026-11-13");
    await expect(page.locator("#ob-time")).toHaveValue("");
  });

  test("sem horários hoje: aviso e erro ao enviar; outra data resolve", async ({ page }) => {
    // às 19:50 ainda sobra o horário de 20:00 (e o dia de hoje é selecionável); às 20:20 não sobra nenhum
    await page.clock.install({ time: new Date("2026-11-13T19:50:00-03:00") });
    await openOrder(page);
    await pickDate(page, "2026-11-13");
    await page.clock.runFor("00:30:00");
    await expect(page.locator("#hint-time-none")).toHaveText("Sem horários disponíveis hoje, escolha outra data.");
    await expect(page.locator("#ob-time option")).toHaveCount(1);
    await expect(page.locator("#ob-time")).toHaveAttribute("aria-describedby", /hint-time-none/);
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-time")).toHaveCount(0);
    await expect(page.locator("#err-date")).toBeVisible();
    await pickDate(page, "2026-11-14");
    await expect(page.locator("#hint-time-none")).toHaveCount(0);
    await expect(page.locator("#ob-time option")).toHaveCount(26);
  });

  test("select nativo acessível: label 'Horário' e foco no erro", async ({ page }) => {
    await page.clock.setFixedTime(new Date("2026-11-13T10:10:00-03:00"));
    await openOrder(page);
    await expect(page.getByLabel("Horário")).toHaveJSProperty("tagName", "SELECT");
    await pickDate(page, "2026-11-20");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await page.locator(".ob-errsum").getByRole("link", { name: "horário" }).click();
    await expect(page.locator("#ob-time")).toBeFocused();
    await expect(page.locator("#ob-time")).toHaveAttribute("aria-invalid", "true");
    await expect(page.locator("#ob-time")).toHaveAttribute("aria-describedby", /err-time/);
  });
});

test.describe("montador de pedido: endereço de entrega (texto ou CEP)", () => {
  test.use({ baseURL: "http://localhost:3102" });
  test.beforeEach(async ({ page }) => {
    await page.clock.setFixedTime(NOW);
  });

  async function base(page: Page) {
    await openOrder(page);
    await pickDate(page, "2026-11-20");
    await page.locator("#ob-time").selectOption("15:00");
    await qty(page, "Produto Talão 1 Gama").fill("2");
  }

  test("escolher Entrega mostra o campo; Retirada esconde e remove da mensagem", async ({ page }) => {
    await base(page);
    await expect(page.locator("#ob-address")).toHaveCount(0);
    await page.getByRole("radio", { name: "Entrega" }).check();
    await expect(page.locator("#ob-address")).toBeVisible();
    // Acessibilidade do campo condicional: aviso curto, aria-controls e o foco não se move.
    await expect(page.locator("fieldset .visually-hidden[role=status]").first()).toHaveText("Campo de endereço exibido.");
    await expect(page.getByRole("radio", { name: "Entrega" })).toHaveAttribute("aria-controls", "ob-address-block");
    await expect(page.getByRole("radio", { name: "Entrega" })).toBeFocused();
    await expect(page.locator("#ob-address")).not.toHaveAttribute("inputmode", /.+/);
    await expect(page.getByLabel("Endereço ou CEP")).toHaveAttribute("autocomplete", "street-address");
    await expect(page.locator("#ob-address")).toHaveAttribute("rows", "2");
    await expect(page.locator("#hint-address")).toHaveText("Ex.: Rua das Flores, 123, Centro ou 89010-000");
    await expect(page.getByLabel(/Complemento \/ ponto de referência/)).toHaveAttribute("maxlength", "120");
    await expect(page.getByText("O endereço só vai na mensagem do WhatsApp. Fica só neste aparelho, nesta aba, até você fechar ou limpar o pedido.")).toBeVisible();
    await page.locator("#ob-address").fill("Rua das Flores, 123, Centro");
    await page.locator("#ob-address-note").fill("Portão azul");
    await expect(preview(page)).toContainText("Como receber: Entrega\nEndereço: Rua das Flores, 123, Centro\nComplemento: Portão azul");
    await page.getByRole("radio", { name: "Retirada na loja" }).check();
    await expect(page.locator("#ob-address")).toHaveCount(0);
    await expect(preview(page)).not.toContainText("Endereço");
    await expect(preview(page)).not.toContainText("Flores");
    await expect(preview(page)).not.toContainText("Portão");
    // Voltar para entrega preserva o que foi digitado.
    await page.getByRole("radio", { name: "Entrega" }).check();
    await expect(page.locator("#ob-address")).toHaveValue("Rua das Flores, 123, Centro");
    await expect(preview(page)).toContainText("Endereço: Rua das Flores, 123, Centro");
  });

  test("sem endereço: erro pt-BR ligado por aria-describedby, foco no campo e prévia continua", async ({ page }) => {
    await base(page);
    await page.getByRole("radio", { name: "Entrega" }).check();
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-address")).toHaveText("Informe o endereço de entrega ou o CEP.");
    await page.locator(".ob-errsum").getByRole("link", { name: "endereço" }).click();
    await expect(page.locator("#ob-address")).toBeFocused();
    await expect(page.locator("#ob-address")).toHaveAttribute("aria-invalid", "true");
    await expect(page.locator("#ob-address")).toHaveAttribute("aria-describedby", /err-address.*hint-address/);
    await expect(preview(page)).toBeVisible();
    expect(await violations(page)).toEqual([]);
    await page.locator("#ob-address").fill("Rua 1");
    await expect(page.locator("#err-address")).toHaveText("Esse endereço está muito curto: informe rua e número ou o CEP.");
    await page.locator("#ob-address").fill("Rua das Flores, 123");
    await expect(page.locator("#err-address")).toHaveCount(0);
  });

  test("CEP é formatado na mensagem (com ou sem hífen) e o pedido pode ser copiado", async ({ page, context }) => {
    await context.grantPermissions(["clipboard-read", "clipboard-write"], { origin: "http://localhost:3102" });
    await base(page);
    await page.getByRole("radio", { name: "Entrega" }).check();
    await page.locator("#ob-address").fill("89010000");
    await expect(preview(page)).toContainText("Endereço: CEP 89010-000");
    await page.locator("#ob-address").fill("89010-000");
    await expect(preview(page)).toContainText("Endereço: CEP 89010-000");
    await page.bringToFront();
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator(".ob-status")).toHaveText("Mensagem copiada. Cole no WhatsApp.");
    const clip = (await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, "\n");
    expect(clip).toContain("Endereço: CEP 89010-000");
    // O link do WhatsApp leva o endereço codificado (acentos, vírgulas, quebras).
    await page.locator("#ob-address").fill("Av. São João & Cia, 45\nÁguas Claras");
    const href = (await page.getByRole("link", { name: "Enviar pelo WhatsApp" }).getAttribute("href"))!;
    expect(decodeURIComponent(href.split("?text=")[1]!)).toContain("Endereço: Av. São João & Cia, 45, Águas Claras");
  });

  test("campo novo: layout sem overflow, alvos de 44px e axe limpo com o endereço aberto", async ({ page }) => {
    await base(page);
    await page.getByRole("radio", { name: "Entrega" }).check();
    await page.locator("#ob-address").fill("Rua das Flores, 123");
    expect(await noOverflow(page)).toBe(true);
    const h = await page.locator("#ob-address-note").evaluate((e) => e.getBoundingClientRect().height);
    expect(h).toBeGreaterThanOrEqual(44);
    expect(await violations(page)).toEqual([]);
  });

  test("sem animação quando o usuário prefere menos movimento", async ({ page }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });
    await base(page);
    await page.getByRole("radio", { name: "Entrega" }).check();
    expect(await page.locator("#ob-address").evaluate((e) => getComputedStyle(e.closest(".ob-address")!).animationName)).toBe("none");
  });
});

test.describe("montador de pedido: demo das empadas (sem WhatsApp)", () => {
  test.use({ baseURL: "http://localhost:3105" });
  test.beforeEach(async ({ page }) => {
    await page.clock.setFixedTime(NOW);
  });

  test("com o WhatsApp real: botão ativo e primário, link com texto codificado; copiar funciona", async ({ page, context }) => {
    const toWa: string[] = [];
    page.on("request", (r) => new URL(r.url()).hostname.endsWith("wa.me") && toWa.push(r.url()));
    await context.grantPermissions(["clipboard-read", "clipboard-write"], { origin: "http://localhost:3105" });
    await openOrder(page);
    // com o pedido vazio o WhatsApp é um botão sem destino; vira link com href quando o pedido fica válido
    const waBtn = page.getByRole("button", { name: "Enviar pelo WhatsApp" });
    await expect(waBtn).toBeVisible();
    await expect(page.locator("a", { hasText: "Enviar pelo WhatsApp" })).toHaveCount(0);
    await expect(page.locator(".ob-actions .ob-btn").first()).toHaveText("Enviar pelo WhatsApp");
    await expect(page.locator(".ob-actions .ob-primary")).toHaveText("Enviar pelo WhatsApp");
    await expect(page.locator("#ob-wa-note")).toHaveCount(0);
    // Horário em select, de 30 em 30 minutos (08:00 a 20:00, valores de exemplo), e opções de entrega de exemplo.
    await expect(page.locator("#ob-time")).toHaveJSProperty("tagName", "SELECT");
    await expect(page.locator("#ob-time option")).toHaveCount(26); // "Escolha o horário" + 25 horários
    await expect(page.locator("#ob-time option").nth(1)).toHaveText("08:00");
    await expect(page.locator("#ob-time option").nth(2)).toHaveText("08:30");
    await expect(page.locator("#ob-time option").last()).toHaveText("20:00");
    await expect(page.locator("#hint-time-demo")).toContainText("Horários de exemplo");
    await expect(page.getByRole("radio")).toHaveCount(2);
    await expect(page.locator(".ob-box").nth(1)).toContainText("exemplo");
    await pickDate(page, "2026-11-20");
    await page.locator("#ob-time").selectOption("15:30");
    await page.getByRole("radio").first().check();
    await page.getByRole("button", { name: "Aumentar Limão" }).click();
    await page.getByRole("button", { name: "Aumentar Limão" }).click();
    await page.getByRole("button", { name: "Aumentar Frango", exact: true }).click();
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator(".ob-status")).toHaveText("Mensagem copiada. Cole no WhatsApp.");
    const clip = (await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, "\n");
    expect(clip).toContain("Olá! Quero encomendar na Lena:");
    expect(clip).toContain("Como receber: Retirada\n");
    expect(clip).not.toContain("exemplo)");
    expect(clip).toContain("2 × Limão");
    expect(clip).toContain("1 × Frango\n");
    expect(clip).toContain("Para o dia sex, 20/11 às 15:30");
    expect(clip).toContain("Total estimado: R$ 21,50"); // 2 x 7,00 + 1 x 7,50
    await expect(page.locator(".ob-sum")).toContainText("Sem desconto por quantidade");
    const wa = page.getByRole("link", { name: "Enviar pelo WhatsApp" });
    await expect(wa).not.toHaveAttribute("aria-disabled", "true");
    const href = (await wa.getAttribute("href"))!;
    expect(href.startsWith(DEMO_WA_PREFIX)).toBe(true);
    expect(decodeURIComponent(href.split("?text=")[1]!).replace(/\r\n/g, "\n")).toBe(clip);
    expect(toWa).toEqual([]); // nunca abrimos nem enviamos nada ao wa.me
  });

  test("demo: sem overflow e axe limpo na página do montador", async ({ page }) => {
    await openOrder(page);
    expect(await noOverflow(page)).toBe(true);
    expect(await violations(page)).toEqual([]);
  });
});
