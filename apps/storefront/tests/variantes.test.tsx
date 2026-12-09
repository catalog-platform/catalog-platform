import { readFileSync } from "node:fs";
import path from "node:path";
import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { ProductCardCaixa } from "@/components/caixa-carimbo/ProductCardCaixa";
import { ProductMedia } from "@/components/ProductMedia";
import { Storefront } from "@/components/Storefront";
import { productVariantSchema, siteConfigSchema, type SiteConfig, type SiteConfigInput } from "@/site-config/schema";
import { publishErrors, validateSiteConfig } from "@/site-config/validate";
import {
  effectiveVariants,
  firstQuantity,
  imageNotice,
  isSumOfBoxes,
  lineKey,
  minLabel,
  nextQuantity,
  prevQuantity,
  priceFromText,
  quantityIssue,
  quantityNotice,
  tightUnits,
  saleLabel,
  variantPriceText,
} from "@/site-config/product-variants";
import { menuSections } from "@/site-config/format";
import {
  ORDER_STATE_VERSION,
  allOrderLines,
  buildOrderMessage,
  emptyOrderState,
  orderTotals,
  unpricedNote,
  parseOrderState,
  serializeOrderState,
  validateOrder,
  type OrderState,
} from "@/site-config/order";
import { caixaInput, legacyTenantA, tenantA } from "./fixtures";

type P = SiteConfigInput["products"][number];
const NOW = new Date(2026, 10, 13, 10, 0);
const tortaVariants = (miniPrice: number | null = null) => [
  { key: "mini", label: "Mini", descriptor: "Mini", weightLabel: "≈ 50 g", priceCents: miniPrice, saleMode: "unit" as const },
  { key: "grande", label: "Grande", descriptor: "Grande", weightLabel: "≈ 1,5 kg", priceCents: null, unitLabel: "torta", saleMode: "whole" as const },
];
const coquetel = (extra: Record<string, unknown> = {}) => ({
  key: "coquetel",
  label: "Coquetel",
  descriptor: "Coquetel",
  priceCents: null,
  saleMode: "box" as const,
  boxOnly: true,
  ...extra,
});
function product(extra: Partial<P> & { key: string }): P {
  return {
    name: "Torta de maracujá",
    slug: extra.key,
    description: null,
    priceCents: null,
    unitLabel: "unidade",
    imageUrl: null,
    categoryKeys: ["trad"],
    status: "PUBLISHED",
    availabilityMode: "MadeToOrder",
    trackStock: false,
    ...extra,
  } as P;
}
function withProducts(products: P[], showExample = false): SiteConfig {
  const input = caixaInput();
  input.products = products;
  input.sections = { ...input.sections, menu: { ...input.sections!.menu, showExamplePrices: showExample } };
  return siteConfigSchema.parse(input);
}
const state = (quantities: Record<string, number>): OrderState => ({ ...emptyOrderState(), quantities });

describe("schema: retrocompatibilidade", () => {
  it("config antiga (sem variants/images/publicSpec) continua válida, com defaults", () => {
    const r = validateSiteConfig(legacyTenantA());
    expect(r.ok).toBe(true);
    const p = tenantA().products[0]!;
    expect(p.variants).toEqual([]);
    expect(p.images).toEqual([]);
    expect(p.publicSpec).toBeNull();
    expect(p.flavor).toBeNull();
    expect(p.pendingFlavor).toBe(false);
    expect(tenantA().sections.menu.showExamplePrices).toBe(false);
  });
  it("produto sem variants tem uma variante implícita igual ao comportamento atual", () => {
    const v = effectiveVariants(tenantA().products[0]!);
    expect(v).toHaveLength(1);
    expect(v[0]).toMatchObject({ implicit: true, priceCents: 1250, unitLabel: "unidade", saleMode: "unit", boxOnly: false });
    expect(lineKey(tenantA().products[0]!, v[0]!)).toBe("item-1");
  });
  it("aceita variantes completas e rejeita imagem remota ou sem alt", () => {
    const ok = withProducts([product({ key: "a", variants: tortaVariants() })]);
    expect(ok.products[0]!.variants[1]!.saleMode).toBe("whole");
    const bad = (images: unknown) => {
      const i = caixaInput();
      i.products = [product({ key: "a", images: images as never })];
      return siteConfigSchema.safeParse(i).success;
    };
    expect(bad([{ url: "/fotos/a.jpg", alt: "Torta" }])).toBe(true);
    expect(bad([{ url: "https://exemplo.com/a.jpg", alt: "Torta" }])).toBe(false);
    expect(bad([{ url: "//exemplo.com/a.jpg", alt: "Torta" }])).toBe(false);
    expect(bad([{ url: "/fotos/a.jpg", alt: "" }])).toBe(false);
    expect(bad([{ url: "/fotos/a.jpg" }])).toBe(false);
  });
});

describe("validação de integridade", () => {
  const errs = (products: P[]) => {
    const i = caixaInput();
    i.products = products;
    const r = validateSiteConfig(i);
    return r.ok ? [] : r.errors;
  };
  it("chave de variante duplicada e preço no produto com variantes", () => {
    const v = tortaVariants();
    expect(errs([product({ key: "a", variants: [v[0]!, { ...v[1]!, key: "mini" }] })]).join("\n")).toContain('variants: chave duplicada "mini"');
    expect(errs([product({ key: "a", priceCents: 500, variants: v })]).join("\n")).toContain("priceCents deve ser null");
  });
  it("não impõe regra por categoria: quiche com 1 variante e empadinha só com a que quiser é só dado", () => {
    expect(errs([product({ key: "q", variants: [tortaVariants()[1]!] })])).toEqual([]);
    expect(errs([product({ key: "e", variants: [{ ...tortaVariants()[0]!, key: "grande", descriptor: "Grande" }] })])).toEqual([]);
  });
  it("mínimo incoerente com passo ou caixa fixa", () => {
    expect(errs([product({ key: "a", variants: [coquetel({ minQuantity: 50, quantityStep: 12 })] })]).join("\n")).toContain("múltiplo de quantityStep");
    expect(errs([product({ key: "a", variants: [coquetel({ minQuantity: 10, boxSizes: [50, 100] })] })]).join("\n")).toContain("menor que a menor caixa");
    expect(errs([product({ key: "a", variants: [coquetel({ boxSizes: [50, 50] })] })]).join("\n")).toContain("duplicada");
  });
});

describe("publishErrors das variantes", () => {
  const pub = (products: P[]) => {
    const c = tenantA();
    const parsed = withProducts(products);
    return publishErrors({ ...c, products: parsed.products, categories: parsed.categories });
  };
  it("bloqueia variante PUBLISHED sem preço, exemplo, boxOnly sem regra e vaga pendente", () => {
    const e = pub([
      product({ key: "a", variants: [...tortaVariants(), coquetel()] }),
      product({ key: "b", pendingFlavor: true, variants: [{ ...tortaVariants()[0]!, priceCents: 100, examplePriceCents: 99 }] }),
    ]).join("\n");
    expect(e).toContain("products.a.variants.mini: priceCents obrigatório");
    expect(e).toContain("products.a.variants.coquetel: boxOnly sem regra definida");
    expect(e).toContain("pendingFlavor");
    expect(e).toContain("examplePriceCents");
  });
  it("variante DRAFT sem preço não bloqueia; com todas as regras definidas, passa", () => {
    const v = [
      { ...tortaVariants(500)[0]!, priceCents: 500 },
      { ...tortaVariants()[1]!, priceCents: null, status: "DRAFT" as const },
      coquetel({ priceCents: 4000, minQuantity: 50 }),
    ];
    expect(pub([product({ key: "a", variants: v })])).toEqual([]);
  });
  it("imagem remota é bloqueada mesmo por imageUrl legado", () => {
    expect(pub([product({ key: "a", priceCents: 100, imageUrl: "https://x.com/a.jpg" })]).join("\n")).toContain("arquivo interno");
  });
});

describe("helpers de variante", () => {
  const v = (extra: Record<string, unknown>) => productVariantSchema.parse({ key: "x", label: "X", descriptor: "X", ...extra });
  it("preço: Consulte, 'a partir de' e valor de exemplo rotulado", () => {
    const p = withProducts([product({ key: "a", variants: tortaVariants(800) })]).products[0]!;
    expect(priceFromText(p).replace(/\s/g, " ")).toBe("a partir de R$ 8,00");
    const pend = withProducts([product({ key: "a", variants: tortaVariants() })]).products[0]!;
    expect(priceFromText(pend)).toBe("Consulte");
    expect(variantPriceText(pend.variants[0]!)).toBe("Consulte");
    const ex = withProducts([product({ key: "a", variants: [{ ...tortaVariants()[0]!, examplePriceCents: 800 }] })]).products[0]!;
    expect(variantPriceText(ex.variants[0]!)).toBe("Consulte"); // desligado por padrão
    expect(variantPriceText(ex.variants[0]!, { showExample: true })).toContain("(valor de exemplo)");
    expect(priceFromText(ex, { showExample: true })).toContain("(valor de exemplo)");
    const single = withProducts([product({ key: "a", priceCents: 700 })]).products[0]!;
    expect(priceFromText(single).replace(/\s/g, " ")).toBe("R$ 7,00");
  });
  it("rótulos de venda e mínimo só do que existe nos dados", () => {
    expect(saleLabel(v({ saleMode: "box", boxOnly: true }))).toBe("só em caixa fechada");
    expect(saleLabel(v({}))).toBeNull();
    expect(minLabel(v({ saleMode: "box", boxOnly: true }))).toBe("quantidade mínima a confirmar");
    expect(minLabel(v({ saleMode: "box", boxOnly: true, minQuantity: 50 }))).toBe("mínimo de 50");
    expect(minLabel(v({}))).toBeNull();
  });
  it("mensagens de quantidade em pt-BR", () => {
    const c = v({ label: "Coquetel", descriptor: "Coquetel", saleMode: "box", boxOnly: true, minQuantity: 50 });
    expect(quantityIssue(c, 20)).toBe("Coquetel: venda em caixa fechada, mínimo de 50.");
    expect(quantityIssue(c, 50)).toBeNull();
    expect(quantityIssue(v({ saleMode: "box", boxOnly: true }), 3)).toBeNull(); // regra pendente: nada inventado
    expect(quantityIssue(v({ quantityStep: 6 }), 7)).toContain("múltiplos de 6");
    expect(quantityIssue(v({ boxSizes: [50, 100] }), 70)).toContain("caixas de 50, 100");
    expect(quantityIssue(v({ boxSizes: [50, 100] }), 150)).toBeNull();
    expect(isSumOfBoxes(250, [50, 100])).toBe(true);
    expect(isSumOfBoxes(75, [50, 100])).toBe(false);
  });
  it("passos do + e do −", () => {
    const c = v({ saleMode: "box", boxOnly: true, minQuantity: 50, quantityStep: 10 });
    expect(firstQuantity(c)).toBe(50);
    expect(nextQuantity(c, 0)).toBe(50);
    expect(nextQuantity(c, 50)).toBe(60);
    expect(prevQuantity(c, 60)).toBe(50);
    expect(prevQuantity(c, 50)).toBe(0);
    expect(nextQuantity(v({}), 0)).toBe(1);
  });
  it("aviso de foto que representa outra versão", () => {
    expect(imageNotice({ url: "/a.jpg", alt: "a", represents: "variant-mini", caption: null })).toBe("Foto da versão mini");
    expect(imageNotice({ url: "/a.jpg", alt: "a", represents: "this", caption: null })).toBeNull();
  });
});

describe("pedido por variante", () => {
  const cfg = (showExample = false, miniPrice: number | null = null) =>
    withProducts(
      [
        product({ key: "torta-maracuja", name: "Torta de maracujá", variants: tortaVariants(miniPrice).map((x) => (showExample ? { ...x, examplePriceCents: 800 } : x)) }),
        product({ key: "simples", name: "Item simples", priceCents: 500 }),
        product({ key: "empadinha", name: "Frango", variants: [coquetel()] }),
        product({ key: "slot", name: "Sabor 3 a confirmar", pendingFlavor: true, variants: tortaVariants() }),
      ],
      showExample,
    );
  it("linhas por (produto, variante); vaga pendente fora; chaves estáveis", () => {
    expect(allOrderLines(cfg()).map((l) => l.key)).toEqual([
      "torta-maracuja~mini",
      "torta-maracuja~grande",
      "simples",
      "empadinha~coquetel",
    ]);
  });
  it("mensagem com a variante; sem variante, só o nome (retrocompatível)", () => {
    const m = buildOrderMessage(cfg(), state({ "torta-maracuja~mini": 2, simples: 1 }));
    expect(m).toContain("2 × Torta de maracujá (Mini)");
    expect(m).toContain("1 × Item simples");
  });
  it("total só quando todos os itens têm preço; pendente = consulte e nada de total", () => {
    const pend = orderTotals(cfg(), state({ "torta-maracuja~mini": 1, simples: 1 }));
    expect(pend).toMatchObject({ totalCents: null, needsConsult: true });
    expect(buildOrderMessage(cfg(), state({ "torta-maracuja~mini": 1, simples: 1 }))).not.toContain("Total estimado");
    const priced = cfg(false, 800);
    expect(orderTotals(priced, state({ "torta-maracuja~mini": 2, simples: 1 }))).toMatchObject({ totalCents: 2100, needsConsult: false, example: false });
    expect(buildOrderMessage(priced, state({ "torta-maracuja~mini": 2, simples: 1 }))).toContain("Total estimado: R$");
  });
  it("valor de exemplo calcula na tela mas NUNCA vai para a mensagem", () => {
    const c = cfg(true);
    const t = orderTotals(c, state({ "torta-maracuja~mini": 2 }));
    expect(t).toMatchObject({ totalCents: 1600, example: true });
    expect(buildOrderMessage(c, state({ "torta-maracuja~mini": 2 }))).not.toContain("Total estimado");
  });
  it("validação: mínimo só quando N existe; caixa fechada sem regra não inventa mínimo", () => {
    const base = { ...emptyOrderState(), date: "2026-11-20", time: "15:00" };
    const cfgPend = cfg();
    expect(validateOrder(cfgPend, { ...base, quantities: { "empadinha~coquetel": 3 } }, NOW).items).toBeUndefined();
    const withMin = withProducts([product({ key: "e", name: "Frango", variants: [coquetel({ minQuantity: 50 })] })]);
    expect(validateOrder(withMin, { ...base, quantities: { "e~coquetel": 20 } }, NOW).items).toBe(
      "Frango, Coquetel: venda em caixa fechada, mínimo de 50.",
    );
    expect(validateOrder(withMin, { ...base, quantities: { "e~coquetel": 50 } }, NOW).items).toBeUndefined();
  });
  it("sessionStorage: versão 2; formato antigo (v1) é descartado; chave de variante inexistente cai", () => {
    const c = cfg();
    const s = state({ "torta-maracuja~grande": 2, simples: 1 });
    const raw = serializeOrderState(s);
    expect(JSON.parse(raw).v).toBe(ORDER_STATE_VERSION);
    expect(parseOrderState(c, raw)?.quantities).toEqual({ "torta-maracuja~grande": 2, simples: 1 });
    expect(parseOrderState(c, JSON.stringify({ v: 1, quantities: { simples: 1 } }))).toBeNull();
    expect(parseOrderState(c, JSON.stringify({ v: 2, quantities: { "torta-maracuja~inexistente": 1, slot: 1 } }))).toBeNull();
  });
});

describe("renderização", () => {
  const opts = { textOptions: { ink: "#1C1511", paper: "#EBD7B0" } };
  const cfg = withProducts([
    product({
      key: "torta-maracuja",
      name: "Torta de maracujá",
      variants: [...tortaVariants(), coquetel({ note: "a confirmar" })],
      images: [{ url: "/fotos/torta-mini.jpg", alt: "Torta de maracujá mini", represents: "variant-mini", caption: null }],
    }),
    product({ key: "sem-foto", name: "Sem foto", priceCents: 700 }),
    product({ key: "slot", name: "Sabor 3 a confirmar", pendingFlavor: true, variants: tortaVariants() }),
  ]);
  const [torta, simples, slot] = cfg.products as [SiteConfig["products"][number], SiteConfig["products"][number], SiteConfig["products"][number]];
  for (const variant of ["talao", "etiqueta", "bandeja"] as const) {
    it(`${variant}: mostra variantes, peso, Consulte, caixa fechada e links por versão`, () => {
      const html = renderToStaticMarkup(<ProductCardCaixa product={torta} variant={variant} {...opts} />).replace(/\u00a0/g, " ");
      expect(html).toContain("Mini");
      expect(html).toContain("≈ 50 g");
      expect(html).toContain("≈ 1,5 kg");
      expect(html).toContain("Consulte");
      expect(html).toContain("só em caixa fechada");
      expect(html).toContain("quantidade mínima a confirmar");
      expect(html).toContain("a confirmar");
      expect(html).toContain('aria-label="Pedir Torta de maracujá (Mini)"');
      expect(html).toContain("sabor=torta-maracuja&amp;variante=grande");
      expect(html).toContain("Foto da versão mini");
      expect(html).toContain('alt="Torta de maracujá mini"');
    });
    it(`${variant}: sem foto não renderiza imagem; produto simples fica como antes; vaga pendente sem Pedir`, () => {
      const a = renderToStaticMarkup(<ProductCardCaixa product={simples} variant={variant} {...opts} />);
      expect(a).not.toContain("<img");
      expect(a).not.toContain('class="vars');
      expect(a).toContain("R$");
      const b = renderToStaticMarkup(<ProductCardCaixa product={slot} variant={variant} {...opts} />);
      expect(b).not.toContain("Pedir");
      expect(b).toContain("Sabor 3 a confirmar");
    });
  }
  it("ProductMedia sem images não renderiza nada", () => {
    expect(renderToStaticMarkup(<ProductMedia product={simples} art="torta" color="#fff" />)).toBe("");
  });
  it("página do cardápio com variantes", () => {
    const html = renderToStaticMarkup(<Storefront config={cfg} page="menu" />);
    expect(html).toContain("Torta de maracujá");
    expect(html).toContain("Consulte");
  });
});

/**
 * Fixture ficticia (e2e/fixtures/loja-doces.json): snapshot do demo anterior ao cardapio de fim de ano. Os Doces da Lena sairam do
 * site (ARCHIVED), entao o fluxo "produto sem preco / Preco a confirmar / pedido misto" e as regras de coquetel de tortas
 * continuam cobertos aqui, com os mesmos dados e as mesmas contas de antes.
 */
describe("fixture com Doces sem preço e coquetel 'acima de 50' (loja-doces.json)", () => {
  const raw = JSON.parse(readFileSync(path.resolve(__dirname, "../e2e/fixtures/loja-doces.json"), "utf8"));
  const r = validateSiteConfig(raw);
  if (!r.ok) throw new Error(r.errors.join("; "));
  const demo = r.config;
  const NBSP = / /g;

  it("15 produtos: 12 com preço da cliente, 3 Doces sem preço; sem vagas pendentes nem 'Consulte'", () => {
    expect(demo.products).toHaveLength(15);
    const price = (key: string) => demo.products.find((p) => p.key === key)!.variants.map((v) => v.priceCents);
    expect(price("empada-frango-cremoso")).toEqual([500, 230]);
    expect(price("torta-bolada")).toEqual([1000, 350, 11500]);
    expect(price("quiche-caprese")).toEqual([14500]);
    expect(price("quiche-quatro-queijos")).toEqual([15500]);
    expect(demo.isDemo && !demo.publishable).toBe(true);
    const html = renderToStaticMarkup(<Storefront config={demo} page="menu" />);
    expect(html).not.toContain("Consulte");
    expect(html.replace(/Preços? a confirmar/g, "")).not.toContain("a confirmar"); // só os Doces dizem "Preço(s) a confirmar"
    expect(html.replace(/ /g, " ")).toContain("R$ 5,00 por unidade");
  });

  it("Doces: 3 empadas doces sem preço/descrição/variantes inventados, 'Preço a confirmar' recuado (pr pend) e primeira categoria", () => {
    expect([...demo.categories].sort((a, b) => a.sortOrder - b.sortOrder).map((c) => c.name)).toEqual(["Doces", "Tortas doces", "Empadas", "Quiches"]);
    const doces = demo.products.filter((p) => p.categoryKeys.includes("doces"));
    expect(doces.map((p) => p.orderName)).toEqual(["Empada de Morango", "Empada de Maracujá", "Empada de Limão"]);
    for (const p of doces) {
      expect(p).toMatchObject({ priceCents: null, description: null, status: "PUBLISHED", pendingFlavor: false });
      expect(p.variants).toEqual([]);
      expect(p.images).toEqual([]);
    }
    const html = renderToStaticMarkup(<Storefront config={demo} page="menu" />);
    expect((html.match(/class="pr pend"/g) ?? []).length).toBeGreaterThanOrEqual(3);
    expect(html).not.toMatch(/class="pr"[^>]*>Preço a confirmar/);
  });

  it("Doces no pedido: só Doces diz que ainda não têm preço; misto mostra 'Itens com preço' e nunca um total completo", () => {
    const only = orderTotals(demo, state({ "empada-doce-morango": 6 }));
    expect(only).toMatchObject({ totalCents: null, partialCents: null, unpricedCount: 1, unpricedCategories: ["Doces"] });
    expect(unpricedNote(only)).toBe("Os Doces ainda estão sem preço; a Lena informa o valor na conversa.");
    const mixedState = state({ "empada-doce-limao": 2, "empada-frango-cremoso~individual": 12 });
    const mixed = orderTotals(demo, mixedState);
    expect(mixed).toMatchObject({ totalCents: null, partialCents: 6000, unpricedCount: 1 });
    const note = unpricedNote(mixed)!.replace(NBSP, " ");
    expect(note).toBe("Itens com preço: R$ 60,00 · Doces: preço a confirmar.");
    expect(note).not.toMatch(/total/i);
    expect(unpricedNote(orderTotals(demo, state({ "empada-frango-cremoso~individual": 2 })))).toBeNull();
  });

  it("Doces na mensagem: linha marcada '(preço a confirmar)', sem total estimado e sem valor inventado para o Doce", () => {
    const msg = buildOrderMessage(demo, state({ "empada-doce-morango": 6, "empada-frango-cremoso~individual": 2 }));
    expect(msg).toContain("6 × Empada de Morango (preço a confirmar)");
    expect(msg).toContain("2 × Empada de Frango Cremoso (Individual)\n");
    expect(msg).not.toContain("Empada de Frango Cremoso (Individual) (preço a confirmar)");
    expect(msg).not.toContain("Total estimado");
  });

  it("a descrição é do produto e não se repete por variante; peso do coquetel da torta não aparece", () => {
    const torta = demo.products.find((p) => p.key === "torta-maracuja")!;
    const html = renderToStaticMarkup(<ProductCardCaixa product={torta} variant="etiqueta" textOptions={{ ink: "#1C1511", paper: "#EBD7B0" }} />);
    expect(html.split("Massa delicada com recheio cremoso de maracujá").length - 1).toBe(1);
    expect(torta.variants.find((v) => v.key === "coquetel")!.weightLabel).toBeNull();
    expect(torta.variants.find((v) => v.key === "individual")!.weightLabel!.replace(NBSP, " ")).toBe("≈ 50 g");
    expect(html.replace(NBSP, " ")).toContain("Rende ≈ 10 a 12 fatias.");
  });

  it("coquetel: 'acima de 50' (limite exclusivo) é só aviso e a mensagem leva a caixa fechada", () => {
    const line = (key: string) => allOrderLines(demo).find((l) => l.key === key)!;
    const cq = line("empada-frango-cremoso~coquetel");
    expect(minLabel(cq.variant)).toBe("acima de 50");
    expect(firstQuantity(cq.variant)).toBe(51);
    expect(quantityIssue(cq.variant, 20)).toBeNull(); // não bloqueia
    expect(quantityNotice(cq.variant, 50)).toBe("Caixas fechadas acima de 50 unidades; a Lena confirma na conversa.");
    expect(quantityNotice(cq.variant, 51)).toBeNull();
    const base = { ...emptyOrderState(), date: "2026-11-20", time: "15:00" };
    expect(validateOrder(demo, { ...base, quantities: { "empada-frango-cremoso~coquetel": 20 } }, NOW).items).toBeUndefined();
    const msg = buildOrderMessage(demo, state({ "empada-frango-cremoso~coquetel": 60, "empada-frango-cremoso~individual": 2, "quiche-caprese~grande": 1, "torta-maracuja~grande": 1 }));
    expect(msg).toContain("60 × Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)");
    expect(msg).toContain("2 × Empada de Frango Cremoso (Individual)");
    expect(msg).toContain("1 × Quiche Caprese");
    expect(msg).toContain("1 × Torta de Maracujá (Grande)");
    // torta Coquetel: "acima de 50 unidades", sem inventar "caixa fechada"
    expect(buildOrderMessage(demo, state({ "torta-maracuja~coquetel": 60 }))).toContain("60 × Torta de Maracujá (Coquetel, acima de 50 unidades)");
    expect(demo.boxSizes).toEqual([]); // sem atalhos nem seção de caixas de exemplo
    // 60×2,30 + 2×5,00 + 145 + 115 = 408,00, sem desconto
    expect(orderTotals(demo, state({ "empada-frango-cremoso~coquetel": 60, "empada-frango-cremoso~individual": 2, "quiche-caprese~grande": 1, "torta-maracuja~grande": 1 })).totalCents).toBe(40800);
  });

  it("espaço não separável entre número e unidade", () => {
    expect(tightUnits("forminha de 45 ml")).toBe("forminha de 45 ml");
    expect(tightUnits("≈ 1,5 kg")).toBe("≈ 1,5 kg");
    expect(tightUnits("acima de 50 unidades")).toBe("acima de 50 unidades");
  });
});

describe("Cardápio de Fim de Ano da Lena (dez/2026): preços, itens e regras", () => {
  const raw = JSON.parse(readFileSync(path.resolve(__dirname, "../../../clients/empadas/site-config.example.json"), "utf8"));
  const r = validateSiteConfig(raw);
  if (!r.ok) throw new Error(r.errors.join("; "));
  const cfg = r.config;
  const NBSP = / /g;
  const published = cfg.products.filter((p) => p.status === "PUBLISHED");
  const find = (key: string) => cfg.products.find((p) => p.key === key)!;
  /** Preços em centavos por variante (ou do produto, sem variantes). */
  const prices = (key: string) => {
    const p = find(key);
    return p.variants.length ? p.variants.map((v) => v.priceCents) : [p.priceCents];
  };

  it("tabela da cliente: 21 itens publicados com o preço exato de cada linha", () => {
    expect(published).toHaveLength(21);
    const table: Record<string, [string, number[]]> = {
      "quiche-lorraine": ["Lorraine (Alho-poró e Bacon)", [15500]],
      "quiche-brocolis-bacon": ["Brócolis com Bacon", [15500]],
      "quiche-caprese": ["Caprese", [15500]],
      "quiche-quatro-queijos": ["Quatro Queijos", [15500]],
      "torta-maracuja": ["Torta de Maracujá", [11500]],
      "torta-limao": ["Torta de Limão", [11500]],
      "torta-bolacha": ["Torta de Bolacha", [14500]],
      "torta-banoffe": ["Banoffe", [14500]],
      "bolo-pote-abacaxi-coco": ["Abacaxi com Coco", [1500]],
      "bolo-pote-dois-amores": ["Dois Amores", [1500]],
      "bolo-pote-chocolate": ["Chocolate", [1500]],
      "bolo-pote-prestigio": ["Prestígio", [1500]],
      "bolo-pote-baunilha-doce-de-leite": ["Baunilha com Doce de Leite", [1500]],
      "empada-frango-cremoso": ["Frango Cremoso", [800, 350]],
      "empada-brocolis-bacon": ["Brócolis com Bacon", [800, 350]],
      "empada-linguica-blumenau": ["Linguiça Blumenau", [800, 350]],
      "empada-presunto-queijo": ["Presunto com Queijo", [800, 350]],
      "torta-fria-frango": ["Torta fria de frango", [11000]],
      "pao-picante": ["Pão picante", [15000]],
      "empadao-frango-palmito": ["Empadão Frango com palmito", [18000]],
      "empadao-alho-poro-cebola": ["Empadão Alho poró e Cebola", [15000]],
    };
    expect(published.map((p) => p.key).sort()).toEqual(Object.keys(table).sort());
    for (const [key, [name, cents]] of Object.entries(table)) {
      expect(find(key).name, key).toBe(name);
      expect(prices(key), key).toEqual(cents);
    }
  });

  it("empadas: individual (forminha de 45 ml) e coquetel R$ 3,50, caixa fechada acima de 50 (só aviso, não trava)", () => {
    for (const key of ["empada-frango-cremoso", "empada-brocolis-bacon", "empada-linguica-blumenau", "empada-presunto-queijo"]) {
      const [ind, coq] = find(key).variants;
      expect(ind).toMatchObject({ key: "individual", priceCents: 800 });
      expect(ind!.measureLabel!.replace(NBSP, " ")).toBe("forminha de 45 ml");
      expect(coq).toMatchObject({ key: "coquetel", priceCents: 350, boxOnly: true, saleMode: "box", minQuantity: 50, minExclusive: true, minAdvisory: true });
      expect(quantityIssue(coq!, 20)).toBeNull();
    }
    const cq = allOrderLines(cfg).find((l) => l.key === "empada-frango-cremoso~coquetel")!;
    expect(firstQuantity(cq.variant)).toBe(51);
    expect(quantityNotice(cq.variant, 50)).toBe("Caixas fechadas acima de 50 unidades; a Lena confirma na conversa.");
  });

  it("tortas: só a apresentação Grande; Maracujá/Limão com 1,5 kg e fatias; Bolacha e Banoffe sem peso nem fatias inventados", () => {
    for (const key of ["torta-maracuja", "torta-limao", "torta-bolacha", "torta-banoffe"]) {
      expect(find(key).variants.map((v) => v.key), key).toEqual(["grande"]);
    }
    for (const key of ["torta-maracuja", "torta-limao"]) {
      expect(find(key).variants[0]!.weightLabel!.replace(NBSP, " ")).toBe("≈ 1,5 kg");
      expect(find(key).variants[0]!.note).toBe("Rende ≈ 10 a 12 fatias.");
    }
    for (const key of ["torta-bolacha", "torta-banoffe"]) {
      const p = find(key);
      expect(p.variants[0]!.weightLabel, key).toBeNull();
      expect(p.variants[0]!.note, key).toBeNull();
      expect(p.imageUrl, key).toBeNull();
      expect(p.images, key).toEqual([]);
    }
    expect(find("torta-banoffe").description).toBeNull();
    expect(find("torta-bolacha").description).toMatch(/camadas de bolacha crocante/); // descrição da cliente, da antiga Torta Bolada
    expect(cfg.products.some((p) => p.key === "torta-bolada")).toBe(false);
    const html = renderToStaticMarkup(<Storefront config={cfg} page="menu" />).replace(NBSP, " ");
    expect(html).not.toContain("≈ 50 g"); // sem individual nem coquetel das tortas
    expect(html).not.toContain("R$ 10,00");
  });

  it("Salgados: 4 itens sem descrição, sem variantes e sem peso/tamanho (pendentes da cliente)", () => {
    const salgados = published.filter((p) => p.categoryKeys.includes("salgados"));
    expect(salgados.map((p) => p.name)).toEqual(["Torta fria de frango", "Pão picante", "Empadão Frango com palmito", "Empadão Alho poró e Cebola"]);
    for (const p of salgados) {
      expect(p, p.key).toMatchObject({ description: null, variants: [], unitLabel: "unidade", imageUrl: null, fillingColor: null, publicSpec: null });
      expect(p.images, p.key).toEqual([]);
    }
    expect(cfg.categories.find((c) => c.key === "salgados")).toMatchObject({ active: true, layout: "talao" });
  });

  it("Bolos no pote: 5 sabores a R$ 15,00 (250 ml), texto da cliente e aviso geral de disponibilidade no cardápio", () => {
    const html = renderToStaticMarkup(<Storefront config={cfg} page="menu" />).replace(NBSP, " ");
    const sec = menuSections(cfg).find((s) => s.category.key === "bolos-no-pote")!;
    expect(sec.products.map((p) => p.name)).toEqual(["Abacaxi com Coco", "Dois Amores", "Chocolate", "Prestígio", "Baunilha com Doce de Leite"]);
    for (const p of sec.products) {
      expect(p.variants).toHaveLength(1);
      expect(p.variants[0]!.priceCents).toBe(1500);
      expect(p.variants[0]!.measureLabel).toBe("250 ml");
    }
    expect(html).toContain("Bolos no pote");
    expect(html).toContain("R$ 15,00");
    expect(html).toContain("250 ml");
    expect(html).toContain("geleia artesanal de abacaxi e coco");
    expect(html).toContain("Todos preparados artesanalmente, com muito carinho e ingredientes selecionados.");
    // "Sabores sujeitos à disponibilidade." é aviso geral da página (nota do cardápio), não da categoria
    expect(cfg.sections.menu.note).toBe("Sabores sujeitos à disponibilidade.");
    expect(html).toContain('class="nota-menu"');
    expect(html).toContain("Sabores sujeitos à disponibilidade.");
    expect(sec.category.description ?? "").not.toContain("disponibilidade");
    expect(html.match(/Sabores sujeitos à disponibilidade\./g)).toHaveLength(1);
  });

  it("ordem das categorias é a da imagem; Doces e Torta de Morango ficam fora do site em todas as superfícies", () => {
    expect(menuSections(cfg).map((s) => s.category.name)).toEqual(["Quiches", "Tortas doces", "Bolos no pote", "Empadas", "Salgados"]);
    expect(cfg.categories.find((c) => c.key === "doces")!.active).toBe(false);
    for (const key of ["empada-doce-morango", "empada-doce-maracuja", "empada-doce-limao", "torta-morango"]) {
      expect(find(key).status, key).toBe("ARCHIVED"); // o dado continua no arquivo
      expect(menuSections(cfg).some((s) => s.products.some((p) => p.key === key)), key).toBe(false);
      expect(allOrderLines(cfg).some((l) => l.product.key === key), key).toBe(false);
    }
    for (const page of ["home", "menu", "order"] as const) {
      const html = renderToStaticMarkup(<Storefront config={cfg} page={page} />);
      expect(html, page).not.toContain("Morango");
      expect(html, page).not.toMatch(/Doces/);
      expect(html, page).not.toContain("Preço a confirmar");
      expect(html, page).not.toContain("Consulte");
    }
    const menu = renderToStaticMarkup(<Storefront config={cfg} page="menu" />).replace(NBSP, " ");
    expect(menu).toContain("R$ 3,50 por unidade");
    expect(menu).toContain("R$ 8,00 por unidade");
    expect(cfg.sections.menu.heading).toBe("Cardápio de\nfim de ano");
    expect(cfg.order.steps[0]!.text).toContain("salgados");
    expect(cfg.isDemo && !cfg.publishable).toBe(true);
    expect(publishErrors(cfg).join(" ")).toContain("isDemo=true"); // produção segue bloqueada
  });

  it("pedido misto: totais certos e mensagem do WhatsApp com Salgados, coquetel e torta", () => {
    const q = { "empada-frango-cremoso~coquetel": 60, "empada-frango-cremoso~individual": 2, "quiche-caprese~grande": 1, "torta-maracuja~grande": 1, "pao-picante": 1, "empadao-frango-palmito": 1 };
    // 60×3,50 + 2×8,00 + 155 + 115 + 150 + 180 = 826,00, sem desconto
    expect(orderTotals(cfg, state(q))).toMatchObject({ totalCents: 82600, unpricedCount: 0 });
    const msg = buildOrderMessage(cfg, state(q));
    expect(msg).toContain("60 × Empada de Frango Cremoso (Coquetel, caixa fechada, acima de 50 unidades)");
    expect(msg).toContain("2 × Empada de Frango Cremoso (Individual)");
    expect(msg).toContain("1 × Quiche Caprese");
    expect(msg).toContain("1 × Torta de Maracujá");
    expect(msg).toContain("1 × Pão picante");
    expect(msg).toContain("1 × Empadão Frango com palmito");
    expect(msg).not.toContain("preço a confirmar");
    expect(unpricedNote(orderTotals(cfg, state(q)))).toBeNull();
    expect(orderTotals(cfg, state({ "torta-banoffe~grande": 1, "torta-bolacha~grande": 1 })).totalCents).toBe(29000);
    expect(orderTotals(cfg, state({ "torta-fria-frango": 2, "empadao-alho-poro-cebola": 1 })).totalCents).toBe(37000);
  });
});
