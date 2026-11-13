import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

const violations = async (page: Page) =>
  (await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"]).analyze()).violations.map(
    (v) => `${v.id}: ${v.help} ${v.nodes.map((n) => n.html.slice(0, 100) + " " + n.any.map((a) => a.message).join("|")).join(" || ")}`,
  );
const noOverflow = (page: Page) =>
  page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);

// Data fixa: sexta-feira 13/11/2026, 10:00, em horário de Brasília.
const NOW = new Date("2026-11-13T10:00:00-03:00");
test.use({ timezoneId: "America/Sao_Paulo", locale: "pt-BR" });

const qty = (page: Page, name: string | RegExp) => page.getByRole("textbox", { name: typeof name === "string" ? `Quantidade de ${name}` : name });
const preview = (page: Page) => page.locator(".ob-preview");

test.describe("montador de pedido: loja com WhatsApp (fixture gama)", () => {
  test.use({ baseURL: "http://localhost:3102" });
  test.beforeEach(async ({ page }) => {
    await page.clock.setFixedTime(NOW);
  });

  async function fillValid(page: Page) {
    await page.locator("#ob-date").fill("2026-11-20");
    await page.locator("#ob-time").selectOption("15:00");
    await page.getByRole("radio", { name: "Entrega" }).check();
    await qty(page, "Produto Talão 1 Gama").fill("6");
    await page.getByRole("button", { name: "Aumentar Produto Etiqueta 1 Gama" }).click();
    await page.locator("#ob-name").fill("Ana Souza");
    await page.locator("#ob-notes").fill("Sem cebola & com carinho");
  }

  test("pedido completo: mensagem ao vivo, total estimado e link do WhatsApp com texto codificado", async ({ page }) => {
    await page.goto("/encomendar");
    await expect(page.getByRole("heading", { level: 1 })).toHaveCount(1);
    await expect(page.locator("#ob-date")).toHaveAttribute("min", "2026-11-13");
    await expect(preview(page)).not.toContainText("Para o dia");
    await fillValid(page);
    const text = (await preview(page).textContent())!;
    expect(text).toContain("Olá! Quero encomendar na Forneria Gama Teste:");
    expect(text).toContain("6 × Produto Talão 1 Gama");
    expect(text).toContain("1 × Produto Etiqueta 1 Gama");
    expect(text).toContain("Para o dia sex, 20/11 às 15:00");
    expect(text).toContain("Entrega");
    expect(text).toContain("Nome: Ana Souza");
    expect(text).toContain("Obs.: Sem cebola & com carinho");
    expect(text).toContain("Total estimado: R$ 37,00"); // 6 x 5,00 + 1 x 7,00
    expect(text).toContain("Pode confirmar a disponibilidade?");
    await expect(page.locator(".ob-totals")).toContainText("7 empadas");
    await expect(page.locator(".ob-live")).toHaveAttribute("aria-live", "polite");
    await expect(page.getByText("O pedido não reserva produtos: a disponibilidade é confirmada na conversa.")).toBeVisible();

    const wa = page.getByRole("link", { name: "Enviar pelo WhatsApp" });
    const href = (await wa.getAttribute("href"))!;
    expect(href.startsWith("https://wa.me/5511922223333?text=")).toBe(true);
    expect(href).toContain("%26"); // & codificado
    expect(href).not.toMatch(/\s/);
    expect(decodeURIComponent(href.split("?text=")[1]!)).toBe(text);
    await expect(page.locator('.ob-primary[aria-disabled="true"]')).toHaveCount(0);
  });

  test("copiar mensagem: valida, copia e confirma", async ({ page, context }) => {
    await context.grantPermissions(["clipboard-read", "clipboard-write"], { origin: "http://localhost:3102" });
    await page.goto("/encomendar");
    await fillValid(page);
    await page.bringToFront();
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.getByRole("status")).toHaveText("Mensagem copiada. Cole no WhatsApp.");
    const clip = await page.evaluate(() => navigator.clipboard.readText());
    expect(clip.replace(/\r\n/g, "\n")).toBe(await preview(page).textContent());
  });

  test("copiar mensagem: se a cópia falhar, orienta a selecionar o texto", async ({ page }) => {
    await page.addInitScript(() => {
      Object.defineProperty(navigator, "clipboard", { value: { writeText: () => Promise.reject(new Error("negado")) } });
      document.execCommand = () => false;
    });
    await page.goto("/encomendar");
    await fillValid(page);
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.getByRole("status")).toHaveText("Não foi possível copiar. Selecione o texto e copie.");
    expect(await page.evaluate(() => window.getSelection()?.toString().length ?? 0)).toBeGreaterThan(20);
  });

  test("validação em pt-BR: mensagens ligadas por aria-describedby, foco no primeiro erro, prévia continua", async ({ page }) => {
    await page.goto("/encomendar");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-date")).toHaveText("Escolha a data.");
    await expect(page.locator("#err-time")).toHaveText("Escolha o horário.");
    await expect(page.locator("#err-fulfillment")).toHaveText("Escolha retirada ou entrega.");
    await expect(page.locator("#err-items")).toHaveText("Escolha ao menos uma empada.");
    await expect(page.locator("#ob-date")).toBeFocused();
    await expect(page.locator("#ob-date")).toHaveAttribute("aria-describedby", /err-date/);
    await expect(page.locator("#ob-date")).toHaveAttribute("aria-invalid", "true");
    await expect(page.getByRole("status")).toHaveText("");
    await expect(preview(page)).toBeVisible();
    expect(await violations(page)).toEqual([]);
    // WhatsApp com pedido inválido também valida e não abre nada.
    await page.getByRole("link", { name: "Enviar pelo WhatsApp" }).click();
    await expect(page.locator("#ob-date")).toBeFocused();
    // Corrigir tira o erro.
    await page.locator("#ob-date").fill("2026-11-20");
    await expect(page.locator("#err-date")).toHaveCount(0);
  });

  test("foco vai ao primeiro erro mesmo quando a data está certa", async ({ page }) => {
    await page.goto("/encomendar");
    await page.locator("#ob-date").fill("2026-11-20");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#ob-time")).toBeFocused();
  });

  test("data passada e dia bloqueado (domingo) são recusados", async ({ page }) => {
    await page.goto("/encomendar");
    await page.locator("#ob-date").fill("2026-11-12");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-date")).toContainText("Essa data já passou. Escolha a partir de sex, 13/11.");
    await page.locator("#ob-date").fill("2026-11-22");
    await expect(page.locator("#err-date")).toContainText("domingo");
  });

  test("atalhos de caixa somam ao sabor escolhido; − e + respeitam o mínimo 0", async ({ page }) => {
    await page.goto("/encomendar");
    await page.locator("#ob-target").selectOption({ label: "Produto Etiqueta 1 Gama" });
    await page.getByRole("button", { name: /\+ meia dúzia \(6\)/ }).click();
    await page.getByRole("button", { name: /\+ meia dúzia \(6\)/ }).click();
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
    await page.goto("/encomendar");
    await page.locator("#ob-notes").fill("x".repeat(400));
    await expect(page.locator("#ob-notes-count")).toHaveText("280/280 caracteres");
  });

  test("sem overflow, alvos de toque >= 44px e axe limpo", async ({ page }) => {
    await page.goto("/encomendar");
    expect(await noOverflow(page)).toBe(true);
    const sizes = await page.locator(".ob-step button, .ob-btn, .ob-radio").evaluateAll((els) =>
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
    expect(await page.evaluate(() => localStorage.length + sessionStorage.length)).toBe(0);
  });
});

test.describe("montador de pedido: demo das empadas (sem WhatsApp)", () => {
  test.use({ baseURL: "http://localhost:3101" });
  test.beforeEach(async ({ page }) => {
    await page.clock.setFixedTime(NOW);
  });

  test("botão do WhatsApp desabilitado com nota; copiar continua funcionando", async ({ page, context }) => {
    await context.grantPermissions(["clipboard-read", "clipboard-write"], { origin: "http://localhost:3101" });
    await page.goto("/encomendar");
    const btn = page.getByRole("button", { name: /Enviar pelo WhatsApp/ });
    await expect(btn).toHaveAttribute("aria-disabled", "true");
    await expect(btn).toContainText("ativa quando o número for aprovado");
    expect(await btn.evaluate((el) => !el.hasAttribute("href"))).toBe(true);
    await expect(page.locator('a[href*="wa.me"]')).toHaveCount(0);
    // Horário livre e opções de entrega de exemplo (sem timeSlots no demo).
    await expect(page.locator("#ob-time")).toHaveAttribute("type", "time");
    await expect(page.getByRole("radio")).toHaveCount(2);
    await expect(page.locator(".ob-box").nth(1)).toContainText("exemplo");
    await page.locator("#ob-date").fill("2026-11-20");
    await page.locator("#ob-time").fill("15:00");
    await page.getByRole("radio").first().check();
    await page.getByRole("button", { name: "Aumentar Limão" }).click();
    await page.getByRole("button", { name: "Aumentar Limão" }).click();
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.getByRole("status")).toHaveText("Mensagem copiada. Cole no WhatsApp.");
    const clip = await page.evaluate(() => navigator.clipboard.readText());
    expect(clip).toContain("Olá! Quero encomendar na Lena:");
    expect(clip).toContain("2 × Limão");
    expect(clip).toContain("Para o dia sex, 20/11 às 15:00");
    expect(clip).toContain("Total estimado: R$ 14,00");
    await expect(page.locator(".ob-sum")).toContainText("preços de exemplo");
  });

  test("demo: sem overflow e axe limpo na página do montador", async ({ page }) => {
    await page.goto("/encomendar");
    expect(await noOverflow(page)).toBe(true);
    expect(await violations(page)).toEqual([]);
  });
});
