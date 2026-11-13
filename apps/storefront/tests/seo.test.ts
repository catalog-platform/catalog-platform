import { describe, expect, it } from "vitest";
import { siteConfigSchema, type SiteConfig } from "@/site-config/schema";
import { publishErrors } from "@/site-config/validate";
import {
  buildJsonLd,
  buildRobots,
  buildSitemap,
  canonicalBase,
  jsonLdString,
  pageMetadata,
  pageUrl,
  seoIssues,
  shareImage,
  PAGE_KEYS,
} from "@/site-config/seo";
import { caixaInput } from "./fixtures";

/** Site indexável: não é demo, publishable e tem canonical https. */
function live(over: Record<string, unknown> = {}, seo: Record<string, unknown> = {}, contact: Record<string, unknown> = {}): SiteConfig {
  const i = caixaInput();
  return siteConfigSchema.parse({
    ...i,
    isDemo: false,
    publishable: true,
    seo: { ...i.seo, canonicalUrl: "https://gama.example.com", ...seo },
    contact: { ...i.contact, ...contact },
    ...over,
  });
}
const demo = () => live({ isDemo: true, publishable: false });

describe("metadados por página", () => {
  it("indexável: canonical absoluto por página, OG, Twitter e imagem (padrão = logo)", () => {
    const c = live({ theme: { ...caixaInput().theme, logoUrl: "/brand/logo.webp" } });
    const m = pageMetadata(c, "cardapio");
    expect(m.robots).toEqual({ index: true, follow: true });
    expect(m.alternates?.canonical).toBe("https://gama.example.com/cardapio");
    expect(m.openGraph).toMatchObject({
      title: "Cardápio · Forneria Gama Teste",
      url: "https://gama.example.com/cardapio",
      siteName: "Forneria Gama Teste",
      locale: "pt_BR",
      type: "website",
    });
    expect(JSON.stringify(m.openGraph)).toContain("https://gama.example.com/brand/logo.webp");
    expect(m.twitter).toMatchObject({ card: "summary_large_image" });
    expect(String(m.metadataBase)).toBe("https://gama.example.com/");
  });
  it("seo.shareImageUrl tem prioridade sobre a logo e leva o alt configurado", () => {
    const c = live({ theme: { ...caixaInput().theme, logoUrl: "/brand/logo.webp" } }, { shareImageUrl: "/img/share.jpg", shareImageAlt: "Caixa aberta" });
    expect(shareImage(c)).toEqual({ url: "https://gama.example.com/img/share.jpg", alt: "Caixa aberta" });
  });
  it("sem imagem alguma: card 'summary' e nenhuma og:image", () => {
    const m = pageMetadata(live(), "home");
    expect(m.twitter).toMatchObject({ card: "summary" });
    expect(JSON.stringify(m.openGraph)).not.toContain("images");
  });
  it("demo: noindex em todas as páginas, sem canonical, sem imagem, sem og:url e com [Demonstração]", () => {
    for (const p of PAGE_KEYS) {
      const m = pageMetadata(demo(), p);
      expect(m.robots).toEqual({ index: false, follow: false });
      expect(m.alternates).toBeUndefined();
      expect(String(m.title)).toMatch(/^\[Demonstração\]/);
      expect(JSON.stringify(m.openGraph)).not.toMatch(/"url"|images/);
      expect(m.twitter).toMatchObject({ card: "summary" });
      expect(m.metadataBase).toBeUndefined();
    }
  });
  it("não publicável (publishable=false), mesmo sem isDemo, também fica noindex e sem canonical", () => {
    const m = pageMetadata(live({ publishable: false }), "home");
    expect(m.robots).toEqual({ index: false, follow: false });
    expect(m.alternates).toBeUndefined();
  });
  it("títulos únicos entre as 4 páginas e seo.pages tem prioridade", () => {
    const c = live({}, { pages: { cardapio: { title: "Nosso cardápio", description: "Descrição própria." } } });
    expect(pageMetadata(c, "cardapio").title).toBe("Nosso cardápio");
    const titles = PAGE_KEYS.map((p) => String(pageMetadata(c, p).title));
    expect(new Set(titles).size).toBe(4);
  });
});

describe("canonical e barra final", () => {
  it("servidor Node: sem barra final nas rotas; home termina em /", () => {
    const c = live();
    expect(pageUrl(c, "home", false)).toBe("https://gama.example.com/");
    expect(pageUrl(c, "contato", false)).toBe("https://gama.example.com/contato");
  });
  it("export estático (trailingSlash): toda rota termina em /", () => {
    const c = live();
    expect(pageUrl(c, "home", true)).toBe("https://gama.example.com/");
    expect(pageUrl(c, "encomendar", true)).toBe("https://gama.example.com/encomendar/");
  });
  it("canonicalUrl com subcaminho e barra final não duplica barras", () => {
    const c = live({}, { canonicalUrl: "https://exemplo.github.io/lena/" });
    expect(canonicalBase(c)).toBe("https://exemplo.github.io/lena");
    expect(pageUrl(c, "cardapio", true)).toBe("https://exemplo.github.io/lena/cardapio/");
  });
  it("demo não tem base canônica", () => {
    expect(canonicalBase(demo())).toBeNull();
    expect(pageUrl(demo(), "home")).toBeNull();
  });
});

describe("robots.txt e sitemap.xml", () => {
  it("demo: Disallow: / e nenhum Sitemap; sitemap vazio", () => {
    expect(buildRobots(demo())).toEqual({ rules: { userAgent: "*", disallow: "/" } });
    expect(buildSitemap(demo())).toEqual([]);
  });
  it("indexável: Allow: / e Sitemap absoluto; sitemap com as 4 páginas públicas e sem lastmod", () => {
    const c = live();
    expect(buildRobots(c)).toEqual({ rules: { userAgent: "*", allow: "/" }, sitemap: "https://gama.example.com/sitemap.xml" });
    const map = buildSitemap(c);
    expect(map.map((e) => e.url)).toEqual([
      "https://gama.example.com/",
      "https://gama.example.com/cardapio",
      "https://gama.example.com/encomendar",
      "https://gama.example.com/contato",
    ]);
    expect(map.every((e) => e.lastModified === undefined)).toBe(true); // nada de new Date() a cada build
  });
});

describe("JSON-LD", () => {
  it("demo: nenhum", () => {
    expect(buildJsonLd(demo())).toBeNull();
  });
  it("só campos reais presentes: sem preço, avaliação, endereço ou horário inventados", () => {
    const ld = buildJsonLd(live({}, {}, { publicAddress: null, instagramUrl: null, whatsappE164: null }))!;
    expect(ld).toMatchObject({ "@context": "https://schema.org", "@type": "FoodEstablishment", name: "Forneria Gama Teste", url: "https://gama.example.com/" });
    for (const k of ["address", "telephone", "sameAs", "aggregateRating", "priceRange", "openingHours", "review", "offers", "logo", "image"]) {
      expect(ld, k).not.toHaveProperty(k);
    }
  });
  it("com campos: telefone em E.164, instagram em sameAs, endereço como texto, logo e imagem absolutos", () => {
    const c = live(
      { theme: { ...caixaInput().theme, logoUrl: "/brand/logo.webp" } },
      { shareImageUrl: "/img/share.jpg" },
      { instagramUrl: "https://www.instagram.com/gama", publicAddress: "Rua Gama, 10", whatsappE164: "5511922223333" },
    );
    const ld = buildJsonLd(c)!;
    expect(ld.telephone).toBe("+5511922223333");
    expect(ld.sameAs).toEqual(["https://www.instagram.com/gama"]);
    expect(ld.address).toEqual({ "@type": "PostalAddress", streetAddress: "Rua Gama, 10" });
    expect(ld.logo).toBe("https://gama.example.com/brand/logo.webp");
    expect(ld.image).toBe("https://gama.example.com/img/share.jpg");
  });
  it("escape seguro: </script> e & nunca saem crus, e o JSON continua válido", () => {
    const name = 'Loja </script><script>alert(1)</script> & "Cia"';
    const text = jsonLdString({ name, sep: String.fromCharCode(0x2028) });
    expect(text).not.toContain("</script>");
    expect(text).not.toMatch(/[<>&]/);
    expect(JSON.parse(text).name).toBe(name);
  });
});

describe("limites de SEO e publishErrors", () => {
  it("avisa título > 60, descrição > 160 e títulos repetidos", () => {
    const c = live(
      {},
      {
        title: "T".repeat(61),
        description: "D".repeat(161),
        pages: { cardapio: { title: "Igual", description: "x" }, encomendar: { title: "Igual", description: "y" } },
      },
    );
    const issues = seoIssues(c).join(" | ");
    expect(issues).toMatch(/título de "home" tem 61/);
    expect(issues).toMatch(/descrição de "home" tem 161/);
    expect(issues).toMatch(/mesmo título/);
  });
  it("config válida não tem avisos", () => {
    expect(seoIssues(live())).toEqual([]);
  });
  it("produção exige shareImageUrl interna e respeita os limites; demo continua bloqueada", () => {
    const remote = live({}, { shareImageUrl: "https://cdn.example.com/x.jpg" });
    expect(publishErrors(remote).join(" ")).toContain("seo.shareImageUrl");
    expect(publishErrors(live({}, { title: "T".repeat(70) })).join(" ")).toMatch(/máximo 60/);
    expect(publishErrors(demo()).join(" ")).toContain("isDemo=true");
  });
  it("campos novos são opcionais com default (retrocompatível)", () => {
    const c = live();
    expect(c.seo.shareImageUrl).toBeNull();
    expect(c.seo.shareImageAlt).toBeNull();
  });
});
