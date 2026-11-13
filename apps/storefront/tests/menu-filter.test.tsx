import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { Storefront } from "@/components/Storefront";
import {
  cleanQuery,
  filterMenu,
  highlightParts,
  normalizeText,
  parseMenuParams,
  queryTerms,
  resultSummary,
  saborCount,
  serializeMenuParams,
} from "@/site-config/menu-filter";
import type { SiteConfig } from "@/site-config/schema";
import { tenantC } from "./fixtures";

/** Cardápio fictício com acentos: três categorias, um produto em duas categorias e um rascunho. */
function config(): SiteConfig {
  const c = tenantC();
  const base = c.products[0]!;
  const p = (key: string, name: string, description: string | null, categoryKeys: string[], status: "PUBLISHED" | "DRAFT" = "PUBLISHED") => ({
    ...base,
    key,
    slug: key,
    name,
    description,
    categoryKeys,
    status,
  });
  return {
    ...c,
    categories: c.categories.filter((x) => ["trad", "esp", "mini"].includes(x.key)),
    products: [
      p("frango", "Frango", "Frango desfiado com temperos.", ["trad"]),
      p("limao", "Limão", "Doce de limão.", ["esp"]),
      p("camarao", "Camarão", null, ["esp", "mini"]),
      p("mini-frango", "Mini frango", null, ["mini"]),
      p("rascunho", "Frango secreto", null, ["trad"], "DRAFT"),
    ],
  };
}

describe("normalizeText e cleanQuery", () => {
  it("tira acento, maiúscula e aceita forma decomposta", () => {
    expect(normalizeText("Camarão")).toBe("camarao");
    expect(normalizeText("LIMÃO")).toBe("limao");
    expect(cleanQuery("  fran   go  ")).toBe("fran go");
    expect(cleanQuery("x".repeat(200))).toHaveLength(80);
    expect(queryTerms("  ")).toEqual([]);
    expect(queryTerms("Frango  REQUEIJÃO")).toEqual(["frango", "requeijao"]);
    expect(queryTerms("empada de frango")).toEqual(["frango"]);
    expect(queryTerms("Sabores da casa com o queijo e a")).toEqual(["casa", "queijo"]);
    expect(queryTerms("empadas")).toEqual([]);
  });
});

describe("filterMenu", () => {
  it("sem filtro devolve tudo que está publicado e conta cada sabor uma vez", () => {
    const r = filterMenu(config(), { q: "", category: null });
    expect(r.count).toBe(4);
    expect(r.total).toBe(4);
    expect(r.countAll).toBe(4);
    expect(r.countsByCategory).toEqual({ trad: 1, esp: 2, mini: 2 });
  });

  it("busca por nome e descrição, sem acento nem maiúscula, com 1 caractere", () => {
    const c = config();
    expect([...filterMenu(c, { q: "FRAN" }).visibleKeys].sort()).toEqual(["frango", "mini-frango"]);
    expect([...filterMenu(c, { q: "camarao" }).visibleKeys]).toEqual(["camarao"]);
    expect([...filterMenu(c, { q: "limão" }).visibleKeys]).toEqual(["limao"]);
    expect([...filterMenu(c, { q: "desfiado" }).visibleKeys]).toEqual(["frango"]);
    expect(filterMenu(c, { q: "f" }).count).toBe(2);
    expect(filterMenu(c, { q: "secreto" }).count).toBe(0);
  });

  it("todas as palavras precisam aparecer; sem nenhum sabor com todas, mostra os parciais (OR) e avisa", () => {
    const c = config();
    const and = filterMenu(c, { q: "frango desfiado" });
    expect(and.count).toBe(1);
    expect(and.partial).toBe(false);
    const part = filterMenu(c, { q: "frango limao" });
    expect(part.partial).toBe(true);
    expect([...part.visibleKeys].sort()).toEqual(["frango", "limao", "mini-frango"]);
    expect(part.countsByCategory).toEqual({ trad: 1, esp: 1, mini: 1 });
    // uma palavra sem resultado não vira parcial; duas sem nenhum acerto também não
    expect(filterMenu(c, { q: "zzz" }).partial).toBe(false);
    expect(filterMenu(c, { q: "zzz yyy" })).toMatchObject({ partial: false, count: 0 });
  });

  it("palavras naturais: 'empada de frango' e 'sabor de limão'; só palavras vazias mostra tudo", () => {
    const c = config();
    expect([...filterMenu(c, { q: "empada de frango" }).visibleKeys].sort()).toEqual(["frango", "mini-frango"]);
    expect(filterMenu(c, { q: "empada de frango" }).partial).toBe(false);
    expect([...filterMenu(c, { q: "sabor de limão" }).visibleKeys]).toEqual(["limao"]);
    expect(filterMenu(c, { q: "empadas" }).count).toBe(4);
  });

  it("casa também o nome da categoria, com singular e plural simples", () => {
    const base = config();
    const c = { ...base, categories: base.categories.map((x) => (x.key === "esp" ? { ...x, name: "Doces" } : x)) };
    expect([...filterMenu(c, { q: "doce" }).visibleKeys].sort()).toEqual(["camarao", "limao"]);
    expect([...filterMenu(c, { q: "doces" }).visibleKeys].sort()).toEqual(["camarao", "limao"]);
    expect([...filterMenu(c, { q: "doce", category: "esp" }).visibleKeys].sort()).toEqual(["camarao", "limao"]);
    const m = { ...base, categories: base.categories.map((x) => (x.key === "mini" ? { ...x, name: "Mini" } : x)) };
    expect([...filterMenu(m, { q: "minis" }).visibleKeys].sort()).toEqual(["camarao", "mini-frango"]);
    expect(filterMenu(m, { q: "mini" }).countsByCategory.mini).toBe(2);
  });

  it("combina categoria e busca; contagem por ficha ignora a categoria escolhida", () => {
    const r = filterMenu(config(), { q: "fran", category: "mini" });
    expect(r.sections.map((s) => s.category.key)).toEqual(["mini"]);
    expect(r.sections[0]!.products.map((p) => p.key)).toEqual(["mini-frango"]);
    expect(r.count).toBe(1);
    expect(r.countsByCategory).toEqual({ trad: 1, esp: 0, mini: 1 });
    expect(r.countAll).toBe(2);
  });

  it("categoria desconhecida vira Todos; busca sem resultado zera tudo", () => {
    const c = config();
    expect(filterMenu(c, { category: "nao-existe" }).activeCategory).toBeNull();
    expect(filterMenu(c, { category: "nao-existe" }).count).toBe(4);
    const none = filterMenu(c, { q: "zzz" });
    expect(none.count).toBe(0);
    expect(none.sections).toEqual([]);
    expect(none.total).toBe(4);
  });

  it("config sem produtos não quebra", () => {
    const r = filterMenu({ ...config(), products: [] }, { q: "frango", category: "trad" });
    expect(r).toMatchObject({ count: 0, total: 0, countAll: 0, sections: [], countsByCategory: {} });
  });
});

describe("textos de resumo", () => {
  it("singular, plural e nenhum", () => {
    expect(saborCount(1)).toBe("1 sabor");
    expect(saborCount(17)).toBe("17 sabores");
    expect(resultSummary(3, "", null)).toBe("3 sabores");
    expect(resultSummary(2, "fran", "Mini")).toBe('2 sabores em Mini para "fran"');
    expect(resultSummary(0, "xyz", null)).toBe('Nenhum sabor encontrado para "xyz"');
    expect(resultSummary(0, "", "Mini")).toBe("Nenhum sabor em Mini");
  });
});

describe("URL ?q= e ?cat=", () => {
  it("lê, limpa e valida a categoria", () => {
    expect(parseMenuParams("?q=fran%20go&cat=mini", ["mini"])).toEqual({ q: "fran go", category: "mini" });
    expect(parseMenuParams("?q=a+b&cat=x", ["mini"])).toEqual({ q: "a b", category: null });
    expect(parseMenuParams("", ["mini"])).toEqual({ q: "", category: null });
    expect(parseMenuParams("?cat=x").category).toBe("x");
  });

  it("serializa preservando outros parâmetros e removendo os vazios", () => {
    expect(serializeMenuParams({ q: "fran", category: "mini" })).toBe("?q=fran&cat=mini");
    expect(serializeMenuParams({ q: " ", category: null }, "?q=a&cat=b")).toBe("");
    expect(serializeMenuParams({ q: "limão", category: null }, "?utm_source=x&sabor=y")).toBe("?utm_source=x&sabor=y&q=lim%C3%A3o");
    const s = serializeMenuParams({ q: "Frango com requeijão", category: "esp" });
    expect(parseMenuParams(s)).toEqual({ q: "Frango com requeijão", category: "esp" });
  });
});

describe("highlightParts", () => {
  it("marca sem acento e devolve o texto original", () => {
    const parts = highlightParts("Camarão refogado", ["camar"]);
    expect(parts).toEqual([
      { text: "Camar", match: true },
      { text: "ão refogado", match: false },
    ]);
    expect(highlightParts("Limão", ["limao"])).toEqual([{ text: "Limão", match: true }]);
    expect(highlightParts("Frango com frango", ["fran"]).filter((p) => p.match)).toHaveLength(2);
    expect(highlightParts("Frango", [])).toEqual([{ text: "Frango", match: false }]);
    expect(highlightParts("Frango", ["zz"])).toEqual([{ text: "Frango", match: false }]);
    expect(highlightParts("abc", ["ab", "bc"])).toEqual([{ text: "abc", match: true }]);
    expect(highlightParts("Doce de limão", ["doces"]).filter((p) => p.match).map((p) => p.text)).toEqual(["Doce"]);
  });
});

describe("HTML do servidor (sem JavaScript)", () => {
  it("traz todos os sabores, sem hidden nem marca, e a barra só aparece pronta no cliente", () => {
    const html = renderToStaticMarkup(<Storefront config={tenantC()} page="menu" />);
    for (const p of tenantC().products.filter((x) => x.status === "PUBLISHED")) expect(html).toContain(p.name);
    expect(html).not.toContain("<mark");
    expect(html).not.toMatch(/<li[^>]*hidden/);
    expect(html).toContain('data-ready="false"');
    expect(html).toContain('role="status"');
  });
});
