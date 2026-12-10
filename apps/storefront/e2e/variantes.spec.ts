import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { pickDate } from "./pick-date";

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
    // bandeja: a ilustração do item já está no cartão; a foto que falha não empilha uma segunda igual
    const broken = page.locator("li.product", { hasText: "Quiche A Teste" });
    await expect(broken.locator("img")).toHaveCount(0);
    await expect(broken.locator("figure")).toHaveCount(0);
    await expect(broken.locator("svg[data-art=quiche]")).toHaveCount(1);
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
    await expect(page.locator(".ob-totals")).toContainText("preço a confirmar");
    await expect(page.locator("#item-torta-b\\~grande")).toContainText("Preço a confirmar");
  });

  test("caixa fechada: primeiro + vai ao mínimo; abaixo dele a mensagem aparece; sem regra nada é inventado", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page);
    await page.getByRole("button", { name: "Aumentar Empadinha B Teste (Coquetel, caixa fechada, mínimo de 50 unidades)" }).click();
    await expect(qty(page, "Empadinha B Teste (Coquetel, caixa fechada, mínimo de 50 unidades)")).toHaveValue("50");
    await qty(page, "Empadinha B Teste (Coquetel, caixa fechada, mínimo de 50 unidades)").fill("20");
    await expect(page.locator("#item-emp-b\\~coquetel .ob-row-warn")).toHaveText("Empadinha B Teste, Coquetel: venda em caixa fechada, mínimo de 50.");
    // sem regra definida: aceita qualquer quantidade e avisa que o mínimo está a confirmar
    await qty(page, "Empadinha A Teste (Coquetel, caixa fechada)").fill("7");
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

test.describe("demo da Lena (:3101): dados reais", () => {
  test.use({ baseURL: "http://localhost:3101" });
  const norm = (t: string | null) => (t ?? "").replace(/ /g, " ");

  test("cardápio de fim de ano: 21 itens (16 da imagem + 5 bolos no pote) com os preços da cliente, 5 categorias, sem foto", async ({ page }) => {
    await page.goto("/cardapio");
    await expect(page.locator("#cardapio h2")).toHaveText(["Quiches", "Tortas doces", "Bolos no pote", "Empadas", "Salgados"]);
    await expect(page.locator("#cardapio li.product")).toHaveCount(21);
    for (const old of ["Doces", "Morango", "Carne seca", "Bacalhau", "Empadinhas", "Consulte", "Preço a confirmar", "Sabores em breve", "valor de exemplo", "≈ 50 g", "R$ 10,00"]) {
      await expect(page.locator("main")).not.toContainText(old);
    }
    const table: Record<string, [string, string][]> = {
      quiches: [["Lorraine", "R$ 155,00"], ["Brócolis com Bacon", "R$ 155,00"], ["Caprese", "R$ 155,00"], ["Quatro Queijos", "R$ 155,00"]],
      "tortas-doces": [["Torta de Maracujá", "R$ 115,00"], ["Torta de Limão", "R$ 115,00"], ["Torta de Bolacha", "R$ 145,00"], ["Banoffe", "R$ 145,00"]],
      "bolos-no-pote": [["Abacaxi com Coco", "R$ 15,00 por pote"], ["Dois Amores", "R$ 15,00 por pote"], ["Chocolate", "R$ 15,00 por pote"], ["Prestígio", "R$ 15,00 por pote"], ["Baunilha com Doce de Leite", "R$ 15,00 por pote"]],
      empadas: [["Frango Cremoso", "R$ 8,00 por unidade"], ["Brócolis com Bacon", "R$ 8,00 por unidade"], ["Linguiça Blumenau", "R$ 8,00 por unidade"], ["Presunto com Queijo", "R$ 8,00 por unidade"]],
      salgados: [["Torta fria de frango", "R$ 110,00"], ["Pão picante", "R$ 150,00"], ["Empadão Frango com palmito", "R$ 180,00"], ["Empadão Alho poró e Cebola", "R$ 150,00"]],
    };
    for (const [cat, items] of Object.entries(table)) {
      await expect(page.locator(`#cat-${cat} li.product`)).toHaveCount(items.length);
      await expect(page.locator(`#cat-${cat} li.product h3`)).toHaveText(items.map(([n]) => new RegExp(n.replace(/[()]/g, "\\$&"))));
      for (const [name, price] of items) {
        const li = page.locator(`#cat-${cat} li.product`, { hasText: name });
        expect(norm(await li.first().textContent()), `${cat}/${name}`).toContain(price);
      }
    }
    // empadas: individual (forminha de 45 ml) e coquetel R$ 3,50
    const frango = page.locator("li.product", { hasText: "Frango Cremoso" });
    await expect(frango.locator(".var")).toHaveCount(2);
    expect(norm(await frango.locator(".var").nth(0).textContent())).toContain("forminha de 45 ml");
    expect(norm(await frango.locator(".var").nth(1).textContent())).toContain("R$ 3,50 por unidade");
    // a restrição do Coquetel é dita uma vez, no cabeçalho da seção, e não em cada cartão
    expect(norm(await frango.locator(".var").nth(1).textContent())).not.toContain("acima de 50");
    expect(norm(await page.locator("#cat-empadas .cat-h").textContent())).toContain("Coquetel: só em caixa fechada, pedidos acima de 50 unidades");
    expect(norm(await page.locator("#cat-tortas-doces .cat-h").textContent())).not.toContain("Coquetel");
    // tortas: só Grande; peso e fatias só onde a cliente informou (Maracujá e Limão)
    for (const nome of ["Torta de Maracujá", "Torta de Limão", "Torta de Bolacha", "Banoffe"]) {
      await expect(page.locator("li.product", { hasText: nome }).locator(".var")).toHaveCount(1);
    }
    const maracuja = norm(await page.locator("li.product", { hasText: "Torta de Maracujá" }).textContent());
    expect(maracuja).toContain("≈ 1,5 kg");
    expect(maracuja).toContain("Rende ≈ 10 a 12 fatias");
    expect((maracuja.match(/Massa delicada/g) ?? []).length).toBe(1); // a descrição é do produto, aparece uma vez
    for (const nome of ["Torta de Bolacha", "Banoffe"]) {
      const t = norm(await page.locator("li.product", { hasText: nome }).textContent());
      expect(t, nome).not.toMatch(/≈|\bkg\b|fatias|\d\s*g\b/); // sem peso nem fatias inventados
    }
    // Salgados: sem descrição, sem variantes e sem peso/tamanho
    for (const li of await page.locator("#cat-salgados li.product").all()) {
      await expect(li.locator(".var")).toHaveCount(0);
      expect(norm(await li.textContent())).not.toMatch(/≈|\bkg\b|fatias|\d\s*g\b|\d\s*cm/);
    }
    await expect(page.locator("li.product img")).toHaveCount(0);
    expect(await page.locator("main").textContent()).not.toMatch(/\[[^\]]+\]/);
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

  test("chips com contagem, Doces fora, e deep link ?cat=salgados filtra só os Salgados", async ({ page }) => {
    await page.goto("/cardapio");
    await expect(page.getByRole("button", { name: /^Todos \(21\)$/ })).toHaveAttribute("aria-pressed", "true");
    for (const [nome, n] of [["Quiches", 4], ["Tortas doces", 4], ["Bolos no pote", 5], ["Empadas", 4], ["Salgados", 4]] as const) {
      await expect(page.getByRole("button", { name: new RegExp(`^${nome} \\(${n}\\)$`) })).toBeVisible();
    }
    await expect(page.getByRole("button", { name: /^Doces/ })).toHaveCount(0);
    await page.goto("/cardapio?cat=salgados");
    await expect(page.locator("#cat-salgados")).toBeVisible();
    await expect(page.locator("#cat-salgados li.product")).toHaveCount(4);
    await expect(page.locator("#cat-quiches")).toBeHidden();
    await expect(page.locator("#cat-empadas")).toBeHidden();
    await page.goto("/cardapio?cat=doces"); // categoria inativa: filtro desconhecido, nada de Doces nem de Morango
    await page.locator(".mt[data-ready=true]").waitFor();
    await expect(page.locator("main")).not.toContainText("Morango");
    await page.goto("/cardapio?q=morango");
    await page.locator(".mt[data-ready=true]").waitFor();
    await expect(page.locator("#cardapio li.product:visible")).toHaveCount(0);
  });

  test("Salgados a 320 px com fonte 160%: o preço ('R$ 110,00 / unidade') não sai do talão", async ({ page }) => {
    await page.setViewportSize({ width: 320, height: 740 });
    await page.goto("/cardapio?cat=salgados");
    await page.addStyleTag({ content: "html{font-size:160% !important}" });
    const out = await page.evaluate(() =>
      Array.from(document.querySelectorAll("#cat-salgados li.product")).map((li) => {
        const pr = li.querySelector(".pr")!.getBoundingClientRect();
        const box = li.getBoundingClientRect();
        return { right: Math.round(pr.right), limit: Math.round(box.right), text: li.querySelector(".pr")!.textContent };
      }),
    );
    expect(out).toHaveLength(4);
    for (const o of out) expect(o.right, o.text ?? "").toBeLessThanOrEqual(o.limit);
    expect(await noOverflow(page)).toBe(true);
  });

  test("busca encontra Salgados e Banoffe pelo nome", async ({ page }) => {
    await page.goto("/cardapio?q=palmito");
    await page.locator(".mt[data-ready=true]").waitFor();
    await expect(page.locator("#cardapio li.product:visible h3")).toHaveText(["Empadão Frango com palmito"]);
    await page.goto("/cardapio?q=banoffe");
    await page.locator(".mt[data-ready=true]").waitFor();
    await expect(page.locator("#cardapio li.product:visible h3")).toHaveText(["Banoffe"]);
  });

  test("/cardapio?sabor=&variante= rola até o item e o destaca", async ({ page }) => {
    await page.goto("/cardapio?sabor=torta-limao&variante=grande");
    const row = page.locator('[data-variant="torta-limao~grande"]');
    await expect(row).toHaveAttribute("data-picked", "true");
    await expect(row).toBeInViewport();
  });

  test("pedido: total estimado com os preços reais, sem desconto, e restrição do coquetel na mensagem", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page, "?sabor=empada-frango-cremoso&variante=individual");
    await expect(qty(page, "Empada de Frango Cremoso (Individual)")).toHaveValue("1");
    await qty(page, "Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)").fill("60");
    await page.getByRole("button", { name: "Aumentar Quiche Caprese" }).click();
    await page.getByRole("button", { name: "Aumentar Pão picante" }).click();
    const text = norm(await preview(page).textContent());
    expect(text).toContain("60 × Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)");
    expect(text).toContain("1 × Empada de Frango Cremoso (Individual)");
    expect(text).toContain("1 × Quiche Caprese");
    expect(text).toContain("1 × Pão picante");
    expect(text).toContain("Total estimado: R$ 523,00"); // 60x3,50 + 8 + 155 + 150
    await expect(page.locator(".ob-totals")).toContainText("Total estimado");
    // abaixo do "acima de 50": só aviso, não bloqueia
    const cq = qty(page, "Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)");
    await cq.fill("20");
    await expect(page.locator("[id='warn-empada-frango-cremoso~coquetel']")).toContainText("Caixas fechadas acima de 50 unidades; a Lena confirma na conversa");
    await expect(cq).not.toHaveAttribute("aria-invalid", "true");
    await expect(cq).toHaveAttribute("aria-describedby", "warn-empada-frango-cremoso~coquetel");
    expect(await axe(page)).toEqual([]);
  });

  test("?sabor= de produto com várias apresentações não soma nada: pede a escolha; ?variante= sem sabor e variante inválida avisam", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page, "?sabor=empada-frango-cremoso");
    await expect(page.locator(".ob-pre")).toContainText("Escolha a apresentação: Individual ou Coquetel.");
    await expect(qty(page, "Empada de Frango Cremoso (Individual)")).toHaveValue("0");
    await expect(page).not.toHaveURL(/sabor=/);
    await page.goto("/encomendar?sabor=empada-frango-cremoso&variante=gigante");
    await page.locator(".ob[data-ready=true]").waitFor();
    await expect(page.locator(".ob-pre")).toContainText("Não encontramos essa apresentação");
    await page.goto("/encomendar?variante=grande");
    await page.locator(".ob[data-ready=true]").waitFor();
    await expect(page.locator(".ob-pre")).toContainText("Link incompleto");
    // produto de apresentação única soma sozinho
    await page.goto("/encomendar?sabor=quiche-caprese");
    await page.locator(".ob[data-ready=true]").waitFor();
    await expect(qty(page, "Quiche Caprese")).toHaveValue("1");
  });

  test("sem atalhos de caixa de exemplo; aviso do ?sabor some ao editar; quantidade negativa; WhatsApp sem destino é botão", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page, "?sabor=empada-frango-cremoso&variante=individual");
    await expect(page.locator("#ob-target")).toHaveCount(0);
    await expect(page.getByText(/meia dúzia|dúzia|cento/i)).toHaveCount(0);
    await expect(page.locator(".ob-pre")).toBeVisible();
    await page.getByRole("button", { name: "Aumentar Quiche Caprese" }).click();
    await expect(page.locator(".ob-pre")).toHaveCount(0);
    await qty(page, "Quiche Caprese").fill("-3");
    await expect(qty(page, "Quiche Caprese")).toHaveValue("0");
    await expect(page.locator("[id='warn-quiche-caprese~grande']")).toContainText("sem sinal de menos");
    // sem destino válido: botão com aria-disabled (nunca <a> sem href); o clique mostra o que falta
    const wa = page.getByRole("button", { name: "Enviar pelo WhatsApp" });
    await expect(wa).toHaveAttribute("aria-disabled", "true");
    await expect(page.locator("a", { hasText: "Enviar pelo WhatsApp" })).toHaveCount(0);
    await wa.click({ force: true }); // aria-disabled: o Playwright não clica sem force, mas a pessoa sim
    await expect(page.locator(".ob-errsum")).toBeVisible();
    // uma região viva para os avisos de linha, não uma por item
    expect(await page.locator(".ob-row-warn[role=status]").count()).toBe(0);
  });

  test("/cardapio?sabor=<inexistente>: aviso curto e foco no topo; item destacado recebe o foco", async ({ page }) => {
    await page.goto("/cardapio?sabor=nao-existe");
    await expect(page.locator(".mt-aviso")).toHaveText("Não encontramos esse sabor.");
    await expect(page.locator("#menu-title")).toBeFocused();
    await page.goto("/cardapio?sabor=torta-limao&variante=gigante");
    await expect(page.locator(".mt-aviso")).toHaveText("Não encontramos essa apresentação.");
    await page.goto("/cardapio?sabor=torta-limao&variante=grande");
    await expect(page.locator('[data-variant="torta-limao~grande"]')).toBeFocused();
  });

  test("mensagem do coquetel: empada com caixa fechada e acima de 50 (a torta não tem mais coquetel)", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page);
    await qty(page, "Empada de Presunto com Queijo (Coquetel, caixa fechada, acima de 50 unidades)").fill("60");
    const text = norm(await preview(page).textContent());
    expect(text).toContain("60 × Empada de Presunto com Queijo (Coquetel, caixa fechada, acima de 50 unidades)");
    await expect(page.getByRole("textbox", { name: /Torta de Limão \(Coquetel/ })).toHaveCount(0);
    expect(text).toContain("Total estimado: R$ 210,00"); // 60x3,50
  });

  test("retirada (sem endereço) gera a mensagem correta e CEP incompleto ('123') é orientado, não aceito", async ({ page, context }) => {
    await page.clock.setFixedTime(NOW);
    await context.grantPermissions(["clipboard-read", "clipboard-write"], { origin: "http://localhost:3101" });
    await openOrder(page);
    await pickDate(page, "2026-11-20");
    await page.locator("#ob-time").selectOption("15:30");
    await page.getByRole("button", { name: "Aumentar Quiche Caprese" }).click();
    // Retirada: não pede endereço e a mensagem não tem a linha "Endereço"
    await page.getByRole("radio", { name: /^Retirada/ }).check();
    await expect(page.locator("#ob-address")).toHaveCount(0);
    await expect(preview(page)).toContainText("Como receber: Retirada");
    await expect(preview(page)).not.toContainText("Endereço");
    await page.bringToFront();
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator(".ob-status")).toHaveText("Mensagem copiada. Cole no WhatsApp.");
    const clip = (await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, "\n");
    expect(clip).toContain("Como receber: Retirada\n");
    expect(clip).not.toMatch(/Endereço|CEP/);
    // Entrega com CEP "123": texto sem letra e com poucos dígitos é recusado com orientação; nada é copiado
    await page.getByRole("radio", { name: /^Entrega/ }).check();
    await page.locator("#ob-address").fill("123");
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    await expect(page.locator("#err-address")).toHaveText("Esse endereço está muito curto: informe rua e número ou o CEP.");
    await expect(page.locator("#ob-address")).toHaveAttribute("aria-invalid", "true");
    // CEP completo passa e vira "CEP 89010-000"
    await page.locator("#ob-address").fill("89010000");
    await expect(page.locator("#err-address")).toHaveCount(0);
    await expect(preview(page)).toContainText("Endereço: CEP 89010-000");
  });

  test("home e contato: botão-talão empilhado em 320 px com fonte grande, com altura de toque", async ({ page }) => {
    await page.setViewportSize({ width: 320, height: 740 });
    for (const route of ["/", "/contato"]) {
      await page.goto(route);
      await page.addStyleTag({ content: "html { font-size: 160% !important; }" });
      const btn = page.locator(".etiqueta-btn").first();
      const [b, i, sp] = await Promise.all([btn.boundingBox(), btn.locator("i").boundingBox(), btn.locator("span").boundingBox()]);
      expect(b!.height).toBeGreaterThanOrEqual(44);
      expect(b!.x + b!.width).toBeLessThanOrEqual(320);
      expect(i!.y + i!.height).toBeLessThanOrEqual(sp!.y + 1); // selo em cima do texto
      expect(Math.round(i!.width)).toBe(Math.round(b!.width)); // selo com a largura do botão
    }
    await page.goto("/contato");
    await page.addStyleTag({ content: "html { font-size: 160% !important; }" });
    const [h, card] = await Promise.all([page.locator("#contact-title").boundingBox(), page.locator(".rotulo").boundingBox()]);
    expect(card!.y - (h!.y + h!.height)).toBeGreaterThanOrEqual(8); // o título não encosta no cartão
  });

  for (const [w, pct] of [[320, 130], [320, 160], [360, 160], [390, 160]] as const) {
    test(`barra fixa do pedido a ${w} px, fonte ${pct}%: totais de 3 a 6 dígitos sem colisão e com hierarquia`, async ({ page }) => {
      await page.clock.setFixedTime(NOW);
      await page.setViewportSize({ width: w, height: 740 });
      await openOrder(page);
      await page.addStyleTag({ content: `html { font-size: ${pct}% !important; }` });
      // 70 empadas (R$ 350), depois totais maiores
      for (const [n, q] of [["Empada de Frango Cremoso (Individual)", "70"], ["Quiche Caprese", "7"], ["Torta de Bolacha", "87"], ["Quiche Quatro Queijos", "999"]] as const) {
        await qty(page, n).fill(q);
        await page.locator("body").click({ position: { x: 2, y: 2 } }); // tira o foco do campo (teclado aberto esconde a barra)
        await page.evaluate(() => window.scrollTo(0, 0));
        const bar = page.getByTestId("ob-bar");
        await expect(bar).toBeVisible();
        const r = await bar.evaluate((el) => {
          const box = (e: Element) => e.getBoundingClientRect();
          const info = el.querySelector(".ob-bar-info")!;
          const price = info.querySelector("span")!;
          const btn = el.querySelector("a")!;
          const ib = box(info), bb = box(btn);
          const overlap = ib.left < bb.right && ib.right > bb.left && ib.top < bb.bottom && ib.bottom > bb.top;
          const over = Array.from(info.querySelectorAll("*")).filter((e) => e.scrollWidth > e.clientWidth + 1).length;
          return {
            overlap, over, w: box(el).width, right: Math.max(ib.right, bb.right),
            price: parseFloat(getComputedStyle(price).fontSize), est: parseFloat(getComputedStyle(price.querySelector("small")!).fontSize),
            text: price.textContent,
          };
        });
        expect(r.overlap, r.text ?? "").toBe(false);
        expect(r.over, r.text ?? "").toBe(0);
        expect(r.right).toBeLessThanOrEqual(r.w + 1);
        expect(r.price).toBeGreaterThanOrEqual(14); // o valor nunca é minúsculo
        expect(r.est).toBeLessThan(r.price); // "est." menor que o valor
      }
      await page.getByTestId("ob-bar").screenshot({ path: `e2e/results/barra-${w}-f${pct}.png` });
    });
  }

  test("/encomendar: restrição do Coquetel das empadas dita uma vez por seção; Salgados no montador", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page);
    const emp = page.locator(".ob-cat", { has: page.getByRole("heading", { name: "Empadas" }) });
    await expect(emp.locator(".ob-cat-note")).toContainText("Coquetel: só em caixa fechada, pedidos acima de 50 unidades");
    expect(norm(await emp.textContent()).match(/acima de 50 unidades/g)?.length).toBe(1);
    const tortas = page.locator(".ob-cat", { has: page.getByRole("heading", { name: "Tortas doces" }) });
    expect(norm(await tortas.textContent())).not.toContain("acima de 50 unidades"); // tortas só no tamanho grande
    await expect(page.locator(".ob-cat", { has: page.getByRole("heading", { name: "Salgados" }) })).toBeVisible();
    // o aviso dinâmico continua quando a quantidade fica abaixo do limite
    await qty(page, "Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)").fill("10");
    await expect(page.locator("[id='warn-empada-frango-cremoso~coquetel']")).toContainText("a Lena confirma na conversa");
  });

  test("'Faltam:' não deixa o ponto final sozinho; filtros com contador sem quebra", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await page.setViewportSize({ width: 320, height: 740 });
    await openOrder(page);
    await page.addStyleTag({ content: "html { font-size: 160% !important; }" });
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    const dot = await page.locator(".ob-errsum a").last().evaluate((e) => e.textContent?.endsWith("."));
    expect(dot).toBe(true);
    await page.goto("/cardapio");
    expect(await page.locator(".mt-ficha .mt-n").evaluateAll((els) => els.every((e) => getComputedStyle(e).whiteSpace === "nowrap"))).toBe(true);
    // as escamas do forno não tocam o logo nem o menu
    const gap = await page.evaluate(() => {
      const header = document.querySelector("header.header")!.getBoundingClientRect();
      const forno = document.querySelector(".forno")!.getBoundingClientRect();
      return forno.top - 16 - header.bottom;
    });
    expect(gap).toBeGreaterThanOrEqual(0);
    // cabeçalho acima das escamas do forno
    expect(await page.locator("header.header").evaluate((e) => getComputedStyle(e).zIndex)).toBe("40");
  });

  test("aviso de topo e 'Faltam:' têm alvos de toque de 44 px; aviso válido sem parêntese duplo", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await page.setViewportSize({ width: 320, height: 740 });
    await openOrder(page, "?sabor=torta-limao&variante=grande");
    await expect(page.locator(".ob-pre")).toContainText("Adicionamos 1 Torta de Limão. Pedido: 1 item.");
    const link = await page.locator(".ob-pre a").boundingBox();
    expect(link!.height).toBeGreaterThanOrEqual(44);
    await page.getByRole("button", { name: "Copiar mensagem" }).click();
    for (const a of await page.locator(".ob-errsum a").all()) {
      const bb = (await a.boundingBox())!;
      expect(bb.height).toBeGreaterThanOrEqual(44);
      expect(bb.width).toBeGreaterThanOrEqual(44);
    }
  });

  test("cabeçalho não é fixo: nada cobre o topo ao rolar", async ({ page }) => {
    await page.goto("/cardapio");
    expect(await page.locator("header.header").evaluate((e) => getComputedStyle(e).position)).toMatch(/^(static|relative)$/); // nunca fixed nem sticky
    await page.evaluate(() => window.scrollTo(0, 1500));
    const covered = await page.evaluate(() => document.elementFromPoint(window.innerWidth / 2, 2)?.closest("header") !== null);
    expect(covered).toBe(false);
  });
});

// Fixture fictícia :3106 (e2e/fixtures/loja-doces.json): snapshot do demo anterior ao cardápio de fim de ano. Os Doces da Lena
// saíram do site (ARCHIVED); o fluxo "produto sem preço / Preço a confirmar / pedido misto" e as regras de coquetel das tortas
// (individual, coquetel, grande) continuam cobertos aqui, com os mesmos testes de antes.
test.describe("fixture com Doces sem preço e tortas em 3 apresentações (:3106)", () => {
  test.use({ baseURL: "http://localhost:3106" });
  const norm = (t: string | null) => (t ?? "").replace(/ /g, " ");

  test("categorias, 15 produtos (12 com preço + 3 Doces a confirmar), sem foto", async ({ page }) => {
    await page.goto("/cardapio");
    for (const name of ["Doces", "Tortas doces", "Empadas", "Quiches"]) await expect(page.getByRole("heading", { level: 2, name, exact: true })).toBeVisible();
    await expect(page.locator("#cardapio li.product")).toHaveCount(15);
    for (const old of ["Palmito", "Carne seca", "Bacalhau", "Empadinhas", "Consulte", "Sabores em breve", "valor de exemplo"]) {
      await expect(page.locator("main")).not.toContainText(old);
    }
    const frango = page.locator("li.product", { hasText: "Frango Cremoso" });
    await expect(frango.locator(".var")).toHaveCount(2);
    expect(norm(await frango.locator(".var").nth(0).textContent())).toContain("R$ 5,00 por unidade");
    expect(norm(await frango.locator(".var").nth(0).textContent())).toContain("forminha de 45 ml");
    expect(norm(await frango.locator(".var").nth(1).textContent())).toContain("R$ 2,30 por unidade");
    // a restrição do Coquetel é dita uma vez, no cabeçalho da seção, e não em cada cartão
    expect(norm(await frango.locator(".var").nth(1).textContent())).not.toContain("acima de 50");
    expect(norm(await page.locator("#cat-empadas .cat-h").textContent())).toContain("Coquetel: só em caixa fechada, pedidos acima de 50 unidades");
    expect(norm(await page.locator("#cat-tortas-doces .cat-h").textContent())).toContain("Coquetel: pedidos acima de 50 unidades");
    expect(norm(await page.locator("#cat-tortas-doces .cat-h").textContent())).not.toContain("caixa fechada");
    const torta = page.locator("li.product", { hasText: "Torta de Maracujá" });
    await expect(torta.locator(".var")).toHaveCount(3);
    const t = norm(await torta.textContent());
    expect(t).toContain("R$ 10,00 por unidade");
    expect(t).toContain("R$ 3,50 por unidade");
    expect(t).toContain("R$ 115,00");
    expect(t).toContain("≈ 1,5 kg");
    expect(t).toContain("Rende ≈ 10 a 12 fatias");
    expect(await torta.locator(".var", { hasText: "Coquetel" }).textContent()).not.toMatch(/\d\s*g\b/);
    // a descrição é do produto: aparece uma vez, não por versão
    expect((t.match(/Massa delicada/g) ?? []).length).toBe(1);
    const quiche = page.locator("li.product", { hasText: "Caprese" });
    await expect(quiche.locator(".var")).toHaveCount(1);
    expect(norm(await quiche.textContent())).toContain("R$ 145,00");
    expect(norm(await page.locator("li.product", { hasText: "Quatro Queijos" }).textContent())).toContain("R$ 155,00");
    await expect(page.locator("li.product img")).toHaveCount(0);
    expect(await page.locator("main").textContent()).not.toMatch(/\[[^\]]+\]/);
    expect(await axe(page)).toEqual([]);
    expect(await noOverflow(page)).toBe(true);
  });

  test("pedido: total estimado com os preços reais, sem desconto, e restrição do coquetel na mensagem", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page, "?sabor=empada-frango-cremoso&variante=individual");
    await expect(qty(page, "Empada de Frango Cremoso (Individual)")).toHaveValue("1");
    await qty(page, "Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)").fill("60");
    await page.getByRole("button", { name: "Aumentar Quiche Caprese" }).click();
    const text = norm(await preview(page).textContent());
    expect(text).toContain("60 × Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)");
    expect(text).toContain("1 × Empada de Frango Cremoso (Individual)");
    expect(text).toContain("1 × Quiche Caprese");
    expect(text).toContain("Total estimado: R$ 288,00"); // 60x2,30 + 5 + 145
    await expect(page.locator(".ob-totals")).toContainText("Total estimado");
    // abaixo do "acima de 50": só aviso, não bloqueia
    const cq = qty(page, "Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)");
    await cq.fill("20");
    await expect(page.locator("[id='warn-empada-frango-cremoso~coquetel']")).toContainText("Caixas fechadas acima de 50 unidades; a Lena confirma na conversa");
    await expect(cq).not.toHaveAttribute("aria-invalid", "true");
    await expect(cq).toHaveAttribute("aria-describedby", "warn-empada-frango-cremoso~coquetel");
    expect(await axe(page)).toEqual([]);
  });

  test("?sabor= de produto com várias apresentações não soma nada: pede a escolha; ?variante= sem sabor e variante inválida avisam", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page, "?sabor=torta-limao");
    await expect(page.locator(".ob-pre")).toContainText("Escolha a apresentação: Individual, Coquetel ou Grande.");
    await expect(qty(page, "Torta de Limão (Individual)")).toHaveValue("0");
    await expect(page).not.toHaveURL(/sabor=/);
    await page.goto("/encomendar?sabor=torta-limao&variante=gigante");
    await page.locator(".ob[data-ready=true]").waitFor();
    await expect(page.locator(".ob-pre")).toContainText("Não encontramos essa apresentação");
    await page.goto("/encomendar?variante=grande");
    await page.locator(".ob[data-ready=true]").waitFor();
    await expect(page.locator(".ob-pre")).toContainText("Link incompleto");
    // produto de apresentação única soma sozinho
    await page.goto("/encomendar?sabor=quiche-caprese");
    await page.locator(".ob[data-ready=true]").waitFor();
    await expect(qty(page, "Quiche Caprese")).toHaveValue("1");
  });

  test("mensagem do coquetel: empada com caixa fechada e acima de 50; torta só com acima de 50", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page);
    await qty(page, "Empada de Presunto com Queijo (Coquetel, caixa fechada, acima de 50 unidades)").fill("60");
    await qty(page, "Torta de Limão (Coquetel, acima de 50 unidades)").fill("55");
    const text = norm(await preview(page).textContent());
    expect(text).toContain("60 × Empada de Presunto com Queijo (Coquetel, caixa fechada, acima de 50 unidades)");
    expect(text).toContain("55 × Torta de Limão (Coquetel, acima de 50 unidades)");
    expect(text).not.toContain("Torta de Limão (Coquetel, caixa fechada");
  });

  test("Doces: primeira categoria, 3 sabores sem preço inventado, ficha ?cat=doces e chips com contagem", async ({ page }) => {
    await page.goto("/cardapio");
    await expect(page.locator("#cardapio h2")).toHaveText(["Doces", "Tortas doces", "Empadas", "Quiches"]);
    const doces = page.locator("#cat-doces li.product");
    await expect(doces).toHaveCount(3);
    await expect(doces.locator("h3")).toHaveText(["Morango", "Maracujá", "Limão"]);
    for (const li of await doces.all()) {
      await expect(li).toContainText("Preço a confirmar");
      expect(norm(await li.textContent())).not.toMatch(/R\$\s?\d/);
    }
    await expect(page.getByRole("button", { name: /^Todos \(15\)$/ })).toHaveAttribute("aria-pressed", "true");
    await expect(page.getByRole("button", { name: /^Doces \(3\)$/ })).toBeVisible();
    await page.goto("/cardapio?cat=doces");
    await expect(page.locator("#cat-doces")).toBeVisible();
    await expect(page.locator("#cat-empadas")).toBeHidden();
    expect(await axe(page)).toEqual([]);
    expect(await noOverflow(page)).toBe(true);
  });

  test("Doces: 'Preço a confirmar' recua em relação ao nome (menor, mais leve) e mantém contraste >= 4,5:1 em 320 px e fonte 160%", async ({ page }) => {
    const measure = () =>
      page.evaluate(() => {
        const li = document.querySelector("#cat-doces li.product")!;
        const name = li.querySelector("h3")!;
        const pr = li.querySelector(".pr.pend")!;
        const fs = (e: Element) => parseFloat(getComputedStyle(e).fontSize);
        const parse = (c: string) => (c.match(/[\d.]+/g) ?? []).slice(0, 4).map(Number);
        const lin = (v: number) => ((v /= 255) <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4);
        const lum = (r: number, g: number, b: number) => 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
        // cor do texto composta sobre o papel do talão
        let bgEl: Element | null = pr;
        let bg = [255, 255, 255];
        while (bgEl) {
          const c = parse(getComputedStyle(bgEl).backgroundColor);
          if (c.length >= 3 && (c[3] ?? 1) > 0.9) { bg = c; break; }
          bgEl = bgEl.parentElement;
        }
        const fgc = parse(getComputedStyle(pr).color);
        const a = fgc[3] ?? 1;
        const fg = [0, 1, 2].map((i) => fgc[i]! * a + bg[i]! * (1 - a));
        const l1 = lum(fg[0]!, fg[1]!, fg[2]!);
        const l2 = lum(bg[0]!, bg[1]!, bg[2]!);
        return {
          prSize: fs(pr),
          nameSize: fs(name),
          prWeight: Number(getComputedStyle(pr).fontWeight),
          nameWeight: Number(getComputedStyle(name).fontWeight),
          ratio: (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05),
          overflow: document.documentElement.scrollWidth > document.documentElement.clientWidth,
        };
      });
    await page.setViewportSize({ width: 320, height: 740 });
    for (const pct of [100, 160]) {
      await page.goto("/cardapio?cat=doces");
      await page.addStyleTag({ content: `html{font-size:${pct}% !important}` });
      const m = await measure();
      expect(m.prSize).toBeLessThanOrEqual(m.nameSize * 0.9);
      expect(m.prWeight).toBeLessThanOrEqual(500);
      expect(m.prWeight).toBeLessThan(m.nameWeight);
      expect(m.ratio).toBeGreaterThanOrEqual(4.5);
      expect(m.overflow).toBe(false);
    }
  });

  test("Doces no pedido: mensagem sem valor, sem total estimado, aviso de consulta", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page);
    await page.getByRole("button", { name: "Aumentar Empada de Morango" }).click();
    await page.getByRole("button", { name: "Aumentar Empada de Morango" }).click();
    await page.getByRole("button", { name: "Aumentar Empada de Frango Cremoso (Individual)" }).click();
    const text = norm(await preview(page).textContent());
    expect(text).toContain("2 × Empada de Morango");
    expect(text).not.toContain("Total estimado");
    expect(text).toContain("(preço a confirmar)");
    await expect(page.locator("#item-empada-doce-morango")).toContainText("Preço a confirmar");
    await expect(page.locator(".ob-totals")).toContainText("Itens com preço: R$ 5,00 · Doces: preço a confirmar.");
    await expect(page.locator(".ob-totals")).not.toContainText("Total estimado");
    await qty(page, "Empada de Frango Cremoso (Individual)").fill("0");
    await expect(page.locator(".ob-totals")).toContainText("Os Doces ainda estão sem preço; a Lena informa o valor na conversa.");
    await expect(page.locator(".ob-totals")).not.toContainText("R$");
    await expect(page.getByTestId("ob-summary-status")).toHaveText(/Os Doces ainda estão sem preço/, { timeout: 4000 });
    expect(await page.getByTestId("ob-summary-status").textContent()).not.toContain("..");
    expect(await page.locator(".ob-totals").textContent()).not.toContain("..");
    await qty(page, "Empada de Frango Cremoso (Individual)").fill("12");
    await expect(page.getByTestId("ob-summary-status")).toHaveText(/Itens com preço: R\$\s60,00 · Doces: preço a confirmar\.$/, { timeout: 4000 });
    expect(await page.getByTestId("ob-summary-status").textContent()).not.toContain("..");
    expect(await page.locator(".ob-totals").textContent()).not.toContain("..");
    expect(await axe(page)).toEqual([]);
  });

  test("/encomendar: restrição do Coquetel dita uma vez por seção; as linhas só têm preço e medida", async ({ page }) => {
    await page.clock.setFixedTime(NOW);
    await openOrder(page);
    const emp = page.locator(".ob-cat", { has: page.getByRole("heading", { name: "Empadas" }) });
    await expect(emp.locator(".ob-cat-note")).toContainText("Coquetel: só em caixa fechada, pedidos acima de 50 unidades");
    expect(norm(await emp.textContent()).match(/acima de 50 unidades/g)?.length).toBe(1);
    const tortas = page.locator(".ob-cat", { has: page.getByRole("heading", { name: "Tortas doces" }) });
    expect(norm(await tortas.textContent()).match(/acima de 50 unidades/g)?.length).toBe(1);
    // o aviso dinâmico continua quando a quantidade fica abaixo do limite
    await qty(page, "Torta de Limão (Coquetel, acima de 50 unidades)").fill("10");
    await expect(page.locator("[id='warn-torta-limao~coquetel']")).toContainText("a Lena confirma na conversa");
  });
});
