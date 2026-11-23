import { expect, test, type Page } from "@playwright/test";

// F1-05: metadados, robots, sitemap e JSON-LD. Demo = tudo bloqueado; fixture indexável (loja-gama) = tudo liberado.
const ROUTES = ["/", "/cardapio", "/encomendar", "/contato"];


async function head(page: Page) {
  return page.evaluate(() => {
    const m = (s: string) => document.querySelector(s)?.getAttribute("content") ?? null;
    return {
      title: document.title,
      description: m('meta[name="description"]'),
      robots: m('meta[name="robots"]'),
      canonical: document.querySelector('link[rel="canonical"]')?.getAttribute("href") ?? null,
      hreflang: document.querySelectorAll('link[rel="alternate"][hreflang]').length,
      ogTitle: m('meta[property="og:title"]'),
      ogDescription: m('meta[property="og:description"]'),
      ogUrl: m('meta[property="og:url"]'),
      ogSite: m('meta[property="og:site_name"]'),
      ogLocale: m('meta[property="og:locale"]'),
      ogType: m('meta[property="og:type"]'),
      ogImage: m('meta[property="og:image"]'),
      ogImageAlt: m('meta[property="og:image:alt"]'),
      ogImageWidth: m('meta[property="og:image:width"]'),
      ogImageHeight: m('meta[property="og:image:height"]'),
      ogImageType: m('meta[property="og:image:type"]'),
      robotsCount: document.querySelectorAll('meta[name="robots"]').length,
      twCard: m('meta[name="twitter:card"]'),
      twTitle: m('meta[name="twitter:title"]'),
      twImage: m('meta[name="twitter:image"]'),
      ld: Array.from(document.querySelectorAll('script[type="application/ld+json"]')).map((s) => s.textContent ?? ""),
    };
  });
}

test.describe("demo das empadas: bloqueado para buscadores", () => {
  test.use({ baseURL: "http://localhost:3101" });

  for (const route of ROUTES) {
    test(`${route}: noindex, sem canonical, sem imagem de compartilhamento e sem JSON-LD`, async ({ page }) => {
      await page.goto(route);
      const h = await head(page);
      expect(h.robots).toBe("noindex, nofollow");
      expect(h.canonical).toBeNull();
      expect(h.hreflang).toBe(0);
      expect(h.title).toMatch(/^\[Demonstração\]/);
      expect(h.ogTitle).toBe(h.title);
      expect(h.ogUrl).toBeNull();
      expect(h.ogImage).toBeNull();
      expect(h.twCard).toBe("summary");
      expect(h.twImage).toBeNull();
      expect(h.ld).toEqual([]);
    });
  }

  test("nenhum placeholder [...] vaza nos metadados nem no corpo, e a descrição diz que é demonstração", async ({ page }) => {
    for (const route of ROUTES) {
      await page.goto(route);
      const h = await head(page);
      const meta = [h.description, h.ogDescription, h.ogTitle, h.twTitle].join(" | ");
      expect(meta, route).not.toMatch(/\[(?!Demonstração\])[^\]]+\]/);
      expect(meta, route).not.toMatch(/APROVAD/i);
    }
    await page.goto("/");
    expect((await head(page)).description).toMatch(/Demonstração/);
  });

  test("títulos únicos entre as páginas", async ({ page }) => {
    const titles: string[] = [];
    for (const route of ROUTES) {
      await page.goto(route);
      titles.push(await page.title());
    }
    expect(new Set(titles).size).toBe(4);
  });

  test("robots.txt bloqueia tudo e não anuncia sitemap; sitemap.xml é um urlset vazio", async ({ request }) => {
    const robots = await request.get("/robots.txt");
    expect(robots.status()).toBe(200);
    const text = await robots.text();
    expect(text).toMatch(/User-Agent: \*/i);
    expect(text).toContain("Disallow: /");
    expect(text).not.toMatch(/Sitemap:/i);
    expect(text).not.toMatch(/Allow: \//);
    const sitemap = await request.get("/sitemap.xml");
    expect(sitemap.status()).toBe(200);
    const xml = await sitemap.text();
    expect(xml).toContain("<urlset");
    expect(xml).not.toContain("<loc>");
  });

  test("404 também é noindex, com uma só meta robots", async ({ page }) => {
    const res = await page.goto("/nao-existe");
    expect(res?.status()).toBe(404);
    const h = await head(page);
    expect(h.robots).toMatch(/noindex/);
    expect(h.robotsCount).toBe(1);
    expect(h.canonical).toBeNull();
  });
});

test.describe("loja indexável (fixture loja-gama)", () => {
  test.use({ baseURL: "http://localhost:3102" });
  const ORIGIN = "https://gama.example.com";

  for (const route of ROUTES) {
    test(`${route}: index/follow, canonical absoluto, Open Graph e Twitter`, async ({ page }) => {
      await page.goto(route);
      const h = await head(page);
      const url = route === "/" ? `${ORIGIN}/` : `${ORIGIN}${route}`;
      expect(h.robots).toBe("index, follow");
      // A home é a própria origem: o Next serializa o canonical dela sem a barra final (mesma URL).
      const noSlash = (u: string | null) => (u ?? "").split("/").filter((p, i, a) => !(p === "" && i === a.length - 1)).join("/");
      expect(noSlash(h.canonical)).toBe(noSlash(url));
      expect(h.hreflang).toBe(0);
      expect(h.title).not.toMatch(/Demonstração/);
      expect(h.title.length).toBeLessThanOrEqual(60);
      expect((h.description ?? "").length).toBeLessThanOrEqual(160);
      expect(h.ogTitle).toBe(h.title);
      expect(h.ogDescription).toBe(h.description);
      expect(noSlash(h.ogUrl)).toBe(noSlash(url));
      expect(h.ogSite).toBe("Forneria Gama Teste");
      expect(h.ogLocale).toBe("pt_BR");
      expect(h.ogType).toBe("website");
      expect(h.ogImage).toBe(`${ORIGIN}/share-teste.png`);
      expect(h.ogImageWidth).toBe("1200");
      expect(h.ogImageHeight).toBe("630");
      expect(h.ogImageType).toBe("image/png");
      expect(h.ogImageAlt).toBe("Imagem de compartilhamento de teste");
      expect(h.twCard).toBe("summary_large_image");
      expect(h.twTitle).toBe(h.title);
      expect(h.twImage).toBe(`${ORIGIN}/share-teste.png`);
    });
  }

  test("títulos únicos e dentro dos limites nas 4 páginas", async ({ page }) => {
    const titles: string[] = [];
    for (const route of ROUTES) {
      await page.goto(route);
      titles.push(await page.title());
    }
    expect(new Set(titles).size).toBe(4);
  });

  test("JSON-LD é JSON válido, só na home, só com campos presentes", async ({ page }) => {
    await page.goto("/");
    const { ld } = await head(page);
    expect(ld).toHaveLength(1);
    const data = JSON.parse(ld[0]!);
    expect(data).toMatchObject({
      "@context": "https://schema.org",
      "@type": "FoodEstablishment",
      name: "Forneria Gama Teste",
      url: `${ORIGIN}/`,
      telephone: "+5511922223333",
      sameAs: ["https://www.instagram.com/gama.teste"],
      image: `${ORIGIN}/share-teste.png`,
    });
    for (const k of ["address", "aggregateRating", "priceRange", "openingHours", "review", "offers"]) expect(data).not.toHaveProperty(k);
    await page.goto("/cardapio");
    expect((await head(page)).ld).toEqual([]);
  });

  test("robots.txt libera e aponta o sitemap; sitemap.xml lista as 4 páginas públicas sem lastmod", async ({ request }) => {
    const text = await (await request.get("/robots.txt")).text();
    expect(text).toContain("Allow: /");
    expect(text).not.toContain("Disallow: /");
    expect(text).toContain(`Sitemap: ${ORIGIN}/sitemap.xml`);
    const xml = await (await request.get("/sitemap.xml")).text();
    const locs = Array.from(xml.matchAll(/<loc>([^<]+)<\/loc>/g)).map((m) => m[1]);
    expect(locs).toEqual([`${ORIGIN}/`, `${ORIGIN}/cardapio`, `${ORIGIN}/encomendar`, `${ORIGIN}/contato`]);
    expect(xml).not.toContain("<lastmod>");
  });

  test("404 de site indexável: noindex único, sem canonical, sem og:url nem og:image herdados da home", async ({ page }) => {
    const res = await page.goto("/nao-existe");
    expect(res?.status()).toBe(404);
    const h = await head(page);
    expect(h.robots).toMatch(/noindex/);
    expect(h.robotsCount).toBe(1);
    expect(h.canonical).toBeNull();
    expect(h.ogUrl).toBeNull();
    expect(h.ogImage).toBeNull();
    expect(h.twImage).toBeNull();
    expect(h.ld).toEqual([]);
  });
});

test.describe("fixture sem WhatsApp: JSON-LD só com o que existe", () => {
  test.use({ baseURL: "http://localhost:3103" });

  test("sem telefone no config, sem telephone no JSON-LD", async ({ page }) => {
    await page.goto("/");
    const { ld } = await head(page);
    const data = JSON.parse(ld[0]!);
    expect(data).not.toHaveProperty("telephone");
    expect(data.name).toBe("Loja Sem Zap Teste");
  });
});
