import { describe, expect, it } from "vitest";
import { parseCanonicalUrl, siteConfigSchema, type SiteConfig } from "@/site-config/schema";
import { publishErrors } from "@/site-config/validate";
import {
  buildJsonLd,
  globalMetadata,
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
    // sem seo.shareImageUrl a logo quadrada serve de og:image, mas o card fica "summary"
    expect(m.twitter).toMatchObject({ card: "summary" });
    expect(String(m.metadataBase)).toBe("https://gama.example.com/");
  });
  it("seo.shareImageUrl tem prioridade sobre a logo e leva o alt configurado", () => {
    const c = live({ theme: { ...caixaInput().theme, logoUrl: "/brand/logo.webp" } }, { shareImageUrl: "/img/share.jpg", shareImageAlt: "Caixa aberta" });
    expect(shareImage(c)).toMatchObject({ url: "https://gama.example.com/img/share.jpg", alt: "Caixa aberta", type: "image/jpeg", large: true });
    expect(pageMetadata(c, "home").twitter).toMatchObject({ card: "summary_large_image" });
  });
  it("og:image:width/height/type saem quando configurados; sem dimensões, só o tipo", () => {
    const c = live({}, { shareImageUrl: "/img/share.png", shareImageWidth: 1200, shareImageHeight: 630 });
    expect(shareImage(c)).toMatchObject({ width: 1200, height: 630, type: "image/png" });
    expect(JSON.stringify(pageMetadata(c, "home").openGraph)).toContain('"width":1200');
    const semDims = shareImage(live({}, { shareImageUrl: "/img/share.png" }))!;
    expect(semDims.width).toBeUndefined();
  });
  it("imagem absoluta com canonicalUrl com subcaminho", () => {
    const c = live({}, { canonicalUrl: "https://exemplo.github.io/lena", shareImageUrl: "/img/share.png" });
    expect(shareImage(c)!.url).toBe("https://exemplo.github.io/lena/img/share.png");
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
  it("com campos: telefone em E.164, instagram em sameAs, logo e imagem absolutos (endereço livre não entra)", () => {
    const c = live(
      { theme: { ...caixaInput().theme, logoUrl: "/brand/logo.webp" } },
      { shareImageUrl: "/img/share.jpg" },
      { instagramUrl: "https://www.instagram.com/gama", publicAddress: "Rua Gama, 10", whatsappE164: "5511922223333" },
    );
    const ld = buildJsonLd(c)!;
    expect(ld.telephone).toBe("+5511922223333");
    expect(ld.sameAs).toEqual(["https://www.instagram.com/gama"]);
    expect(ld).not.toHaveProperty("address"); // publicAddress é texto livre: sem PostalAddress estruturado, nada de address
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

describe("canonicalUrl normalizado e sem lixo", () => {
  const ok = (v: string) => {
    const r = parseCanonicalUrl(v);
    return r.ok ? r.value : null;
  };
  it("rejeita query, hash, usuário/senha, // no caminho, http e espaços", () => {
    for (const bad of [
      "https://x.com?a=1",
      "https://x.com/?a=1",
      "https://x.com/#f",
      "https://x.com#",
      "https://u@host.com",
      "https://u:p@host.com/a",
      "https://x.com//a",
      "https://x.com/a//b",
      "http://x.com",
      "https://x.com/a b",
      "https://x.com/a" + String.fromCharCode(92) + "b",
    ]) {
      expect(ok(bad), bad).toBeNull();
    }
  });
  it("normaliza: host em minúsculas, porta padrão e barra final removidas", () => {
    expect(ok("https://X.COM")).toBe("https://x.com");
    expect(ok("https://Exemplo.GitHub.io/Lena/")).toBe("https://exemplo.github.io/Lena");
    expect(ok("https://x.com:443/a///")).toBeNull(); // // no caminho
    expect(ok("https://x.com:443/a/")).toBe("https://x.com/a");
    expect(ok("https://x.com:8443")).toBe("https://x.com:8443");
  });
  it("o schema aplica a normalização e recusa o lixo", () => {
    const i = caixaInput();
    const parse = (canonicalUrl: string) => siteConfigSchema.safeParse({ ...i, seo: { ...i.seo, canonicalUrl } });
    const good = parse("https://GAMA.example.com/");
    expect(good.success && good.data.seo.canonicalUrl).toBe("https://gama.example.com");
    expect(parse("https://x.com?a=1").success).toBe(false);
    expect(parse("https://u@host.com").success).toBe(false);
    expect(parse("https://x.com//a").success).toBe(false);
  });
});

describe("layout só global e canonical com subcaminho", () => {
  it("globalMetadata: sem canonical, sem Open Graph e sem robots em site indexável; noindex em demo", () => {
    const g = globalMetadata(live());
    expect(g.alternates).toBeUndefined();
    expect(g.openGraph).toBeUndefined();
    expect(g.robots).toBeUndefined();
    expect(String(g.metadataBase)).toBe("https://gama.example.com/");
    expect(globalMetadata(demo()).robots).toEqual({ index: false, follow: false });
    expect(globalMetadata(demo()).metadataBase).toBeUndefined();
  });
  it("home e sitemap usam a mesma URL com subcaminho (modo Node e export)", () => {
    const c = live({}, { canonicalUrl: "https://exemplo.github.io/lena" });
    expect(pageUrl(c, "home", false)).toBe("https://exemplo.github.io/lena/");
    expect(buildSitemap(c)[0]!.url).toBe(pageUrl(c, "home"));
    expect(buildSitemap(c).map((e) => e.url)).toEqual(PAGE_KEYS.map((p) => pageUrl(c, p)));
  });
});

describe("imagem de compartilhamento e placeholders em publishErrors/seoIssues", () => {
  it(".webp e .svg em shareImageUrl são recusados (JPG/PNG, 1200x630, < 300 KB)", () => {
    for (const ext of ["webp", "svg"]) {
      const issues = seoIssues(live({}, { shareImageUrl: "/img/share." + ext })).join(" ");
      expect(issues).toMatch(/JPG ou PNG/);
      expect(publishErrors(live({}, { shareImageUrl: "/img/share." + ext })).join(" ")).toMatch(/1200x630/);
    }
    expect(seoIssues(live({}, { shareImageUrl: "/img/share.png" }))).toEqual([]);
    expect(seoIssues(live({}, { shareImageUrl: "/img/share.JPG" }))).toEqual([]);
  });
  it("placeholders [...] em título, descrição e alt viram aviso", () => {
    expect(seoIssues(live({}, { title: "Loja [PENDENTE]" })).join(" ")).toMatch(/placeholder/);
    expect(seoIssues(live({}, { description: "Texto [A DEFINIR]" })).join(" ")).toMatch(/placeholder/);
    expect(seoIssues(live({}, { shareImageAlt: "[ALT]" })).join(" ")).toMatch(/shareImageAlt/);
  });
});
