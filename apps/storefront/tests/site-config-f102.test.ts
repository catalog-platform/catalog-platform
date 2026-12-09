import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import { publishErrors, validateSiteConfig } from "@/site-config/validate";
import { dotsGrid, formatPhone, heroTitleLines, orderMessageText, splitLines } from "@/site-config/format";
import { PAGE_KEYS, pageMetadata, seoIssues } from "@/site-config/seo";
import { caixaInput, legacyTenantA, tenantA, tenantC } from "./fixtures";

const example = () =>
  JSON.parse(readFileSync(path.resolve(__dirname, "../../../clients/empadas/site-config.example.json"), "utf8"));

describe("SiteConfig estendido (F1-02, retrocompatível)", () => {
  it("config antiga (sem campos novos) segue válida e recebe defaults", () => {
    const r = validateSiteConfig(legacyTenantA());
    expect(r.ok).toBe(true);
    if (!r.ok) return;
    expect(r.config.schemaVersion).toBe(1);
    expect(r.config.theme.family).toBe("generic");
    expect(r.config.theme.colors.fillings).toEqual([]);
    expect(r.config.hero.titleLines).toEqual([]);
    expect(r.config.hero.tray).toBeNull();
    expect(r.config.sections.menu.heading).toBe("Cardápio");
    expect(r.config.sections.contact.heading).toBe("Contato e encomendas");
    expect(r.config.boxSizes).toEqual([]);
    expect(r.config.categories[0]!.layout).toBe("lista");
    expect(r.config.products[0]!.fillingColor).toBeNull();
  });

  it("o exemplo das empadas usa a família caixa-carimbo e continua demonstração", () => {
    const r = validateSiteConfig(example());
    if (!r.ok) throw new Error(r.errors.join("; "));
    expect(r.config.theme.family).toBe("caixa-carimbo");
    expect(r.config.isDemo).toBe(true);
    expect(r.config.hero.tray?.cells.length).toBe(12);
    expect(r.config.boxSizes).toEqual([]); // caixas de exemplo (meia dúzia, dúzia, cento) removidas do demo
  });

  it("o exemplo continua bloqueado para publicação", () => {
    const r = validateSiteConfig(example());
    if (!r.ok) throw new Error("exemplo deveria ser válido");
    const errors = publishErrors(r.config).join("\n");
    expect(errors).toContain("isDemo=true");
    expect(errors).toContain("placeholders");
  });

  it("aceita a fixture caixa-carimbo completa e ela é publicável", () => {
    expect(validateSiteConfig(caixaInput()).ok).toBe(true);
    expect(publishErrors(tenantC())).toEqual([]);
  });

  it("a fixture de E2E (loja-gama) é válida, publicável e não vaza marca das empadas", () => {
    const raw = readFileSync(path.resolve(__dirname, "../e2e/fixtures/loja-gama.json"), "utf8");
    const r = validateSiteConfig(JSON.parse(raw));
    if (!r.ok) throw new Error(r.errors.join("; "));
    expect(publishErrors(r.config)).toEqual([]);
    expect(raw).not.toContain("empadas-exemplo");
    expect(raw).not.toContain("PENDENTE");
  });

  it("logoUrl interno é aceito na publicação; logo remota é bloqueada", () => {
    const c = tenantC();
    c.theme.logoUrl = "/brand/lena-logo.webp";
    expect(publishErrors(c)).toEqual([]);
    c.theme.logoUrl = "https://cdn.example.com/logo.webp";
    expect(publishErrors(c).join(" ")).toContain("theme.logoUrl");
  });

  it("rejeita família, layout e cores inválidos", () => {
    const bad = (mut: (c: ReturnType<typeof caixaInput>) => void) => {
      const c = caixaInput();
      mut(c);
      return validateSiteConfig(c).ok;
    };
    expect(bad((c) => ((c.theme as { family: string }).family = "outra"))).toBe(false);
    expect(bad((c) => ((c.categories[0] as { layout: string }).layout = "grade"))).toBe(false);
    expect(bad((c) => (c.products[0]!.fillingColor = "verde"))).toBe(false);
    expect(bad((c) => (c.theme.colors.accent = "#12"))).toBe(false);
  });

  it("rejeita cor de recheio sem contraste mínimo com tinta nem papel", () => {
    // #B03A2E: ~3,2:1 contra tinta e ~3,6:1 contra papel
    const c = caixaInput();
    c.products[0]!.fillingColor = "#B03A2E";
    const r = validateSiteConfig(c);
    expect(r.ok).toBe(false);
    if (!r.ok) expect(r.errors.join(String.fromCharCode(10))).toContain("products.trad-1.fillingColor");
    const d = caixaInput();
    d.theme.colors.fillings = ["#B03A2E"];
    const r2 = validateSiteConfig(d);
    expect(r2.ok).toBe(false);
    if (!r2.ok) expect(r2.errors.join(String.fromCharCode(10))).toContain("theme.colors.fillings[0]");
  });

  it("aceita recheios escuro e claro, e doces do exemplo com cores coerentes", () => {
    const c = caixaInput();
    c.products[0]!.fillingColor = "#4A4424";
    c.products[1]!.fillingColor = "#F1B52E";
    expect(validateSiteConfig(c).ok).toBe(true);
    const r = validateSiteConfig(example());
    if (!r.ok) throw new Error(r.errors.join("; "));
    expect(r.config.identity.displayName).toBe("Lena Salgados");
    expect(r.config.seo.title).toBe("Lena Salgados · Cardápio de fim de ano");
    const tortas = r.config.products.filter((p) => p.categoryKeys.includes("tortas-doces") && p.status === "PUBLISHED");
    // Cardápio de fim de ano (dez/2026): a Torta de Morango saiu do site (ARCHIVED) e entrou o Banoffe.
    expect(tortas.map((p) => p.name)).toEqual(["Torta de Maracujá", "Torta de Limão", "Torta de Bolacha", "Banoffe"]);
    // sem nota de "valores de exemplo" (os preços são da cliente); a nota do cardápio é o aviso geral de disponibilidade
    expect(r.config.sections.menu.note).toBe("Sabores sujeitos à disponibilidade.");
    expect(r.config.sections.menu.note).not.toMatch(/exemplo/i);
    expect(publishErrors(r.config).join(" ")).toContain("isDemo=true");
    // preços do cardápio de fim de ano: só a apresentação Grande (115 Maracujá/Limão, 145 Bolacha/Banoffe); nada de exemplo nem de vaga pendente
    expect(r.config.sections.menu.showExamplePrices).toBe(false);
    expect(tortas.map((p) => p.variants.map((v) => `${v.key}:${v.priceCents}`).join())).toEqual(["grande:11500", "grande:11500", "grande:14500", "grande:14500"]);
    expect(tortas.every((p) => !p.pendingFlavor)).toBe(true);
    expect(tortas.every((p) => p.variants.every((v) => v.examplePriceCents === null))).toBe(true);
  });

  it("rejeita índice de recheio fora da paleta e tamanhos de caixa duplicados", () => {
    const c = caixaInput();
    c.hero!.tray!.cells = [0, 7];
    c.boxSizes = [...c.boxSizes!, { ...c.boxSizes![0]! }];
    const r = validateSiteConfig(c);
    expect(r.ok).toBe(false);
    if (!r.ok) {
      expect(r.errors.join("\n")).toContain("hero.tray.cells[1]");
      expect(r.errors.join("\n")).toContain('boxSizes: chave duplicada "meia"');
    }
  });

  it("publishErrors bloqueia demo e placeholders nos campos novos", () => {
    const c = tenantC();
    c.order.steps[0]!.text = "Retirada: [A DEFINIR]";
    expect(publishErrors(c).join("\n")).toContain("placeholders");
    c.isDemo = true;
    expect(publishErrors(c).join("\n")).toContain("isDemo=true");
  });
});

describe("format (F1-02)", () => {
  it("formata telefone brasileiro e internacional", () => {
    expect(formatPhone("5511999998888")).toBe("(11) 99999-8888");
    expect(formatPhone("551133334444")).toBe("(11) 3333-4444");
    expect(formatPhone("14155550123")).toBe("+14155550123");
    expect(formatPhone("5511987654321")).toBe("(11) 98765-4321");
    expect(formatPhone("5511987654321")).not.toContain("+");
  });

  it("divide títulos em linhas e usa o nome quando não há linhas", () => {
    expect(splitLines("a\nb")).toEqual(["a", "b"]);
    expect(heroTitleLines(tenantA())).toEqual(["Loja Alfa Teste"]);
    expect(heroTitleLines(tenantC())).toHaveLength(2);
  });

  it("mensagem do CTA: pré-montada do tenant ou texto genérico", () => {
    expect(orderMessageText(tenantA())).toBe("Olá! Gostaria de fazer uma encomenda.");
    expect(orderMessageText(tenantC())).toBe("Olá gama!\nQuantidade: ____");
  });

  it("grade de pontos: meia dúzia 3x2, dúzia 4x3, cento 10x10", () => {
    expect(dotsGrid(6)).toMatchObject({ cols: 3, rows: 2, small: false });
    expect(dotsGrid(12)).toMatchObject({ cols: 4, rows: 3 });
    expect(dotsGrid(100)).toMatchObject({ cols: 10, rows: 10, small: true });
  });
});

describe("demo da Lena: sabores de exemplo e WhatsApp", () => {
  it("sem placeholders de produto, com sabores de exemplo e o WhatsApp real no formato do schema", () => {
    const r = validateSiteConfig(example());
    if (!r.ok) throw new Error(r.errors.join("; "));
    const names = r.config.products.map((p) => p.name);
    expect(names).toEqual(expect.arrayContaining(["Frango Cremoso", "Presunto com Queijo", "Linguiça Blumenau", "Torta de Bolacha", "Caprese", "Quatro Queijos"]));
    expect(r.config.products.some((p) => /\[.*\]/.test(`${p.name} ${p.description ?? ""}`))).toBe(false);
    expect(r.config.categories.map((c) => c.name)).toEqual(["Quiches", "Tortas doces", "Bolos no pote", "Empadas", "Salgados", "Doces"]); // ordem da imagem da cliente + Bolos no pote (dez/2026); Doces fica inativa, fora do site
    expect(r.config.products.some((p) => p.pendingFlavor || /confirmar/i.test(`${p.name} ${p.description ?? ""}`))).toBe(false);
    expect(r.config.products).toHaveLength(25); // 21 publicados (16 do cardápio de fim de ano + 5 Bolos no pote) + 4 arquivados (3 Doces e Torta de Morango)
    expect(r.config.products.filter((p) => p.status === "PUBLISHED")).toHaveLength(21);
    expect(r.config.contact.whatsappE164).toMatch(/^55\d{10,11}$/); // número do demo, lido do config (sem literal no teste)
    expect(formatPhone(r.config.contact.whatsappE164!)).toMatch(/^\(\d{2}\) \d{4,5}-\d{4}$/);
    expect(r.config.isDemo && !r.config.publishable).toBe(true);
    expect(publishErrors(r.config).length).toBeGreaterThan(0); // produção continua bloqueada
  });
});

describe("demo da Lena: metadados sem placeholder vazando", () => {
  it("título, descrição e textos de SEO do demo não têm [...] e dizem que é demonstração", () => {
    const r = validateSiteConfig(example());
    if (!r.ok) throw new Error(r.errors.join("; "));
    expect(r.config.seo.description).not.toMatch(/\[[^\]]+\]/);
    expect(r.config.seo.description).toMatch(/Demonstração/);
    expect(seoIssues(r.config)).toEqual([]);
    for (const page of PAGE_KEYS) {
      const meta = pageMetadata(r.config, page);
      expect(String(meta.title)).toMatch(/^\[Demonstração\] /); // o colchete do prefixo é intencional e só existe em demo
      expect(String(meta.description)).not.toMatch(/\[[^\]]+\]/);
    }
  });

  it("produção continua falhando: demo, não publicável, tagline placeholder e canonicalUrl ausente (fail-closed)", () => {
    const r = validateSiteConfig(example());
    if (!r.ok) throw new Error(r.errors.join("; "));
    const errors = publishErrors(r.config).join(" ");
    expect(errors).toContain("isDemo=true");
    expect(errors).toContain("publishable=false");
    expect(errors).toContain("placeholders");
    expect(errors).toContain("seo.canonicalUrl");
    // Produto PUBLISHED sem preço continua bloqueando produção (os Doces, agora ARCHIVED, não bloqueiam mais; o fixture abaixo cobre a regra)
    expect(errors).not.toContain("empada-doce-morango");
    const semPreco = structuredClone(r.config);
    semPreco.products.find((p) => p.key === "pao-picante")!.priceCents = null;
    expect(publishErrors(semPreco).join(" ")).toContain("products.pao-picante: priceCents obrigatório");
  });

  it("um placeholder voltando à descrição é pego pela validação de SEO e pela publicação", () => {
    const r = validateSiteConfig({ ...example(), seo: { ...example().seo, description: "[DESCRIÇÃO APROVADA]" } });
    if (!r.ok) throw new Error(r.errors.join("; "));
    expect(seoIssues(r.config).join(" ")).toContain("placeholder");
    expect(publishErrors(r.config).join(" ")).toContain("placeholder");
  });
});
