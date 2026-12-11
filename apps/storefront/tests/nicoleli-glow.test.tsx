import { existsSync, readFileSync, statSync } from "node:fs";
import path from "node:path";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { Storefront } from "@/components/Storefront";
import { whatsappLink } from "@/site-config/format";
import { buildOrderMessage, emptyOrderState, validateOrder } from "@/site-config/order";
import { contrastRatio, DEFAULT_PAPER, MIN_TEXT_CONTRAST, themeVars } from "@/site-config/theme";
import { publishErrors, validateSiteConfig } from "@/site-config/validate";

/** Segundo tenant (Nicoleli Glow): config + tokens, sem fork de código. Os dados vêm de clients/nicoleli-glow. */
const file = path.resolve(import.meta.dirname, "../../../clients/nicoleli-glow/site-config.example.json");
const raw = readFileSync(file, "utf8");
const parsed = validateSiteConfig(JSON.parse(raw));
if (!parsed.ok) throw new Error(parsed.errors.join("\n"));
const config = parsed.config;
const { colors } = config.theme;
const PAGES = ["home", "menu", "order", "contact"] as const;
const html = PAGES.map((page) => renderToStaticMarkup(<Storefront config={config} page={page} />)).join("\n");

describe("schema do tenant Nicoleli Glow", () => {
  it("é demonstração, não publicável e tem tenantKey próprio", () => {
    expect(config.isDemo).toBe(true);
    expect(config.publishable).toBe(false);
    expect(config.tenantKey).toBe("nicoleli-glow-exemplo");
    expect(config.theme.family).toBe("glow");
    expect(config.identity.displayName).toBe("Nicoleli Glow");
  });

  it("publishErrors bloqueia produção (demo, placeholder, canonical)", () => {
    const errors = publishErrors(config);
    expect(errors.some((e) => e.includes("isDemo=true"))).toBe(true);
    expect(errors.some((e) => e.includes("publishable=false"))).toBe(true);
    expect(errors.some((e) => e.includes("placeholders"))).toBe(true);
    expect(errors.some((e) => e.includes("canonicalUrl"))).toBe(true);
  });

  it("só tem os produtos e dados do briefing, sem nome rejeitado nem dado pessoal", () => {
    expect(config.products.map((p) => p.name)).toEqual(["Pincéis de maquiagem", "Kit completo de maquiagem"]);
    const pinceis = config.products[0]!;
    expect(pinceis.variants.map((v) => v.descriptor)).toEqual(["cinza e verde-claro", "azul", "coral", "bege-rosado"]);
    expect(pinceis.variants.every((v) => v.priceCents === 900)).toBe(true);
    expect(pinceis.variants.every((v) => !!v.swatch)).toBe(true);
    expect(config.products[1]!.priceCents).toBe(3800);
    expect(config.contact.whatsappE164).toBe("5547989165299");
    expect(raw).not.toMatch(/cassia/i);
    expect(raw).not.toMatch(/\b\d{2} anos\b/i);
    expect(raw).not.toMatch(/avalia|depoimento|selo de qualidade|garantia|frete gr[aá]tis/i);
    // sem contagem inventada de peças (o briefing diz que não foi informada)
    expect(config.products[1]!.description).not.toMatch(/\d/);
  });

  it("usa as fontes auto-hospedadas e não depende de logo", () => {
    expect(config.theme.fontHeading).toBe("Playfair Display");
    expect(config.theme.fontBody).toBe("Nunito Sans");
    expect(config.theme.logoUrl).toBeNull();
    expect(themeVars(config)).toMatchObject({ "--f-heading": expect.stringContaining("var(--font-playfair)"), "--f-body": expect.stringContaining("var(--font-nunito-sans)") });
  });

  it("os campos novos têm padrão que reproduz as empadas", () => {
    const base = JSON.parse(raw);
    delete base.labels;
    delete base.order.scheduling;
    const r = validateSiteConfig(base);
    expect(r.ok).toBe(true);
    if (r.ok) {
      expect(r.config.labels).toMatchObject({
        itemSingular: "sabor", itemPlural: "sabores", orderTag: "PEDIDO", whatsappTag: "ZAP", homeTag: "INÍCIO",
        menuNoun: "cardápio", searchAria: "Buscar no cardápio", builderLink: "Montar uma encomenda", builderAria: "Montar encomenda",
        contactFromLabel: "De", contactDeliveryLabel: "Retirada / entrega / área", contactOrderLabel: "Pedido",
        fulfillmentLabel: "retirada ou entrega", categoryAside: null,
      });
      expect(r.config.order.scheduling).toBe("required");
    }
  });

  it("rejeita swatch inválido e layout desconhecido", () => {
    const bad = JSON.parse(raw);
    bad.products[0].variants[0].swatch = "verde";
    bad.categories[0].layout = "gaveta";
    const r = validateSiteConfig(bad);
    expect(r.ok).toBe(false);
  });
});

describe("paleta blush/vinho/dourado/creme", () => {
  it("todo par texto/fundo do tema tem contraste AA (>= 4,5)", () => {
    const pairs: [string, string, string][] = [
      ["texto sobre página", colors.text, colors.background],
      ["texto sobre cartão", colors.primary, colors.paper!],
      ["texto sobre blush (sand)", colors.primary, colors.sand!],
      ["ênfase sobre página", colors.accent!, colors.background],
      ["ênfase sobre cartão", colors.accent!, colors.paper!],
      ["ênfase sobre blush", colors.accent!, colors.sand!],
      ["botão vinho (papel sobre secundário)", colors.paper!, colors.secondary],
      ["vinho sobre página (bordas, links)", colors.secondary, colors.background],
      ["blocos escuros (contato/rodapé)", colors.paper!, colors.surfaceDark!],
      ["dourado sobre vinho escuro", colors.highlight!, colors.surfaceDark!],
      ["texto sobre dourado", colors.primary, colors.highlight!],
    ];
    for (const [label, fg, bg] of pairs) expect(contrastRatio(fg, bg), label).toBeGreaterThanOrEqual(MIN_TEXT_CONTRAST);
  });

  it("cada cor de pincel passa com a tinta ou com o papel", () => {
    for (const f of colors.fillings) {
      const best = Math.max(contrastRatio(f, colors.primary), contrastRatio(f, colors.paper ?? DEFAULT_PAPER));
      expect(best, f).toBeGreaterThanOrEqual(MIN_TEXT_CONTRAST);
    }
  });

  it("o texto sobre o botão (secundário) é o papel, claro", () => {
    expect(themeVars(config)).toMatchObject({ "--c-on-secondary": colors.paper });
  });
});

describe("mensagem de WhatsApp do pedido", () => {
  const withQty = (q: Record<string, number>) => ({ ...emptyOrderState(), quantities: q, fulfillment: "terminal-onibus" });

  it("monta itens por cor, entrega, nome e total estimado, sem data nem horário", () => {
    const msg = buildOrderMessage(config, { ...withQty({ "pinceis-maquiagem~coral": 2, "kit-completo-maquiagem": 1 }), name: "Ana" });
    expect(msg.split("\n").slice(0, 5)).toEqual([
      "Olá! Quero pedir na Nicoleli Glow:",
      "2 × Pincéis de maquiagem (coral)",
      "1 × Kit completo de maquiagem",
      "Como receber: Entrega em terminal de ônibus de Blumenau/SC (terminal e horário a combinar)",
      "Nome: Ana",
    ]);
    expect(msg).toMatch(/Total estimado: R\$\s56,00/);
    expect(msg).not.toMatch(/Para o dia|Para as/);
  });

  it("a mensagem do montador e o exemplo do contato começam com a mesma frase", () => {
    const msg = buildOrderMessage(config, withQty({ "kit-completo-maquiagem": 1 }));
    expect(msg.split("\n")[0]).toBe(config.order.messageLines[0]);
    expect(msg).toMatch(/^Olá! Quero pedir na Nicoleli Glow:/);
  });

  it("gera o link wa.me para o número da cliente com a mensagem codificada", () => {
    const msg = buildOrderMessage(config, withQty({ "pinceis-maquiagem~azul": 1 }));
    const href = whatsappLink(config.contact.whatsappE164!, msg);
    expect(href.startsWith("https://wa.me/5547989165299?text=")).toBe(true);
    expect(decodeURIComponent(href.split("text=")[1]!)).toContain("1 × Pincéis de maquiagem (azul)");
  });

  it("sem data e horário no montador: só exige itens e como receber", () => {
    const now = new Date("2026-11-30T10:00:00-03:00");
    expect(Object.keys(validateOrder(config, emptyOrderState(), now)).sort()).toEqual(["fulfillment", "items"]);
    expect(validateOrder(config, withQty({ "kit-completo-maquiagem": 1 }), now)).toEqual({});
  });
});

describe("fotos reais, pagamento e SEO", () => {
  const photos = config.products.flatMap((p) => p.images.map((i) => ({ p: p.key, i })));

  it("usa só as fotos do cliente (pincéis e peças do kit), nunca a embalagem com marca de terceiro", () => {
    expect(photos).toHaveLength(4);
    for (const { i } of photos) {
      expect(i.url.startsWith("/fotos/nicoleli/")).toBe(true);
      expect(i.url).not.toMatch(/ana|embalagem/i);
      expect(i.alt.length).toBeGreaterThan(40);
      expect(i.alt).not.toMatch(/\d/); // sem contar peças nem pincéis
      expect(i.represents).toBe("this");
      expect(i.sources.length).toBeGreaterThanOrEqual(2);
    }
    expect(raw).not.toMatch(/ANA ?1108/i);
  });

  it("todos os arquivos referenciados existem em public/ e são webp otimizados", () => {
    for (const { i } of photos) {
      for (const url of [i.url, ...i.sources.map((s) => s.url)]) {
        const f = path.resolve(import.meta.dirname, "../public", url.slice(1));
        expect(existsSync(f), url).toBe(true);
        expect(statSync(f).size, url).toBeLessThan(200_000);
        expect(f.endsWith(".webp")).toBe(true);
      }
    }
  });

  it("a foto das cores não diz que é de uma cor só e as cores não vêm do anúncio sem a foto", () => {
    const pinceis = config.products[0]!;
    expect(pinceis.images[0]!.caption).toMatch(/cores que aparecem na foto/i);
    expect(pinceis.variants.every((v) => !/sálvia|acinzentado/i.test(v.label))).toBe(true);
  });

  it("pagamento em dinheiro ou PIX, sem chave nem cartão; entrega a combinar", () => {
    expect(config.contact.deliveryInfo).toMatch(/dinheiro ou PIX/);
    expect(config.contact.deliveryInfo).toMatch(/a combinar pelo WhatsApp/);
    expect(raw).not.toMatch(/chave|cart[aã]o|cr[eé]dito|d[eé]bito/i);
  });

  it("SEO definido, sem preços, e canonical nulo enquanto for demo", () => {
    expect(config.seo.title).toBe("Nicoleli Glow | Pincéis e kits de maquiagem em Blumenau/SC");
    expect(config.seo.description).toBe("Pincéis e kit completo de maquiagem. Peça pelo WhatsApp e receba pelos terminais de ônibus de Blumenau/SC.");
    const seoText = JSON.stringify(config.seo);
    expect(seoText).not.toMatch(/R\$|\d+,\d{2}/);
    expect(config.seo.canonicalUrl).toBeNull();
  });
});

describe("páginas da família glow", () => {
  it("renderiza marca, preços e variantes com cor, sem vestígios das empadas", () => {
    expect(html).toContain("site cc glow");
    expect(html).toContain("Nicoleli Glow");
    expect(html.replace(/\u00a0/g, " ")).toContain("Pincéis a R$ 9,00 cada"); // o preço não parte: nbsp depois de "R$"
    expect(html).toMatch(/R\$\s9,00\spor\sunidade/);
    expect(html).toMatch(/R\$\s38,00/);
    for (const cor of ["Cinza e verde-claro", "Azul", "Coral", "Bege-rosado"]) expect(html).toContain(cor);
    expect(html).toContain("v-sw");
    expect(html).toContain("cat-saquinhos");
    expect(html).toContain("Buscar produto");
    expect(html).toContain("Quantidade por item");
    expect(html).toContain("/fotos/nicoleli/pinceis-saquinhos-piso-960.webp");
    expect(html).toMatch(/srcSet="[^"]*480w/);
    const text = html.replace(/<svg[\s\S]*?<\/svg>/g, " ").replace(/<[^>]+>/g, " ");
    expect(text).not.toMatch(/empada|forminha|carimbo|bandeja|Cassia/i);
    expect(text).not.toMatch(/(ZAP|PEDIDO)/);
    expect(html).not.toContain('class="bandeja"')
  });

  it("vocabulário das empadas não vaza: sem 'encomend', 'cardápio', 'sabor', 'Retirada' nos textos nem nos aria-labels", () => {
    const text = html.replace(/<svg[\s\S]*?<\/svg>/g, " ").replace(/<[^>]+>/g, " ");
    const aria = (html.match(/aria-label="[^"]*"/g) ?? []).join(" ");
    for (const [where, s] of [["texto", text], ["aria", aria]] as const) {
      expect(s, where).not.toMatch(/encomend|card[aá]pio|sabor|retirada/i);
    }
    expect(text).toContain("Montar meu pedido");
    expect(text).toContain("Entrega e pagamento");
  });

  it("não inventa avaliações, selos nem contagens", () => {
    expect(html).not.toMatch(/avalia|depoimento|estrelas|clientes satisfeitas|garantia/i);
  });
});
