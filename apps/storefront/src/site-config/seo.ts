import type { Metadata, MetadataRoute } from "next";
import type { SiteConfig } from "./schema";
import { isIndexable } from "./indexable";
import { IS_STATIC_EXPORT, publicUrl } from "./base-path";

export type PageKey = "home" | "cardapio" | "encomendar" | "contato";

/** Rotas estáveis do storefront (docs/25). */
export const PAGE_PATHS: Record<PageKey, string> = {
  home: "/",
  cardapio: "/cardapio",
  encomendar: "/encomendar",
  contato: "/contato",
};
export const PAGE_KEYS = Object.keys(PAGE_PATHS) as PageKey[];

export const MAX_TITLE = 60;
export const MAX_DESCRIPTION = 160;

/** Título e descrição de cada página: seo.pages[rota] ou derivados do nome da marca e das seções. */
export function rawPageTexts(config: SiteConfig, page: PageKey): { title: string; description: string } {
  const custom = page === "home" ? null : config.seo.pages[page];
  if (custom) return custom;
  const name = config.identity.displayName;
  switch (page) {
    case "home":
      return { title: config.seo.title, description: config.seo.description };
    case "cardapio":
      return { title: `Cardápio · ${name}`, description: `Sabores e tamanhos de caixa da ${name}.` };
    case "encomendar":
      return {
        title: `Encomendar · ${name}`,
        description: `Monte sua encomenda da ${name} e envie a mensagem pelo WhatsApp. O pedido não reserva produtos.`,
      };
    case "contato":
      return { title: `Contato · ${name}`, description: `Como encomendar na ${name}: fale pelo WhatsApp e monte sua encomenda.` };
  }
}

/**
 * Metadados globais do layout: só base das URLs, título de reserva e ícone. Sem canonical, Open Graph nem robots: cada página
 * define o seu robots (e a 404 recebe só o noindex do próprio Next), então nunca há duas metas robots.
 */
export function globalMetadata(config: SiteConfig): Metadata {
  const origin = canonicalOrigin(config);
  return {
    title: config.isDemo ? `[Demonstração] ${config.seo.title}` : config.seo.title,
    ...(origin ? { metadataBase: new URL(origin) } : {}),
    icons: config.theme.logoUrl ? { icon: publicUrl(config.theme.logoUrl) } : undefined,
  };
}

const PLACEHOLDER = /\[[^\]]+\]/;

/** Limites de título (<= 60) e descrição (<= 160) e títulos únicos entre as 4 páginas. */
export function seoIssues(config: SiteConfig): string[] {
  const issues: string[] = [];
  const titles = new Map<string, PageKey>();
  for (const page of PAGE_KEYS) {
    const { title, description } = rawPageTexts(config, page);
    if (title.length > MAX_TITLE) issues.push(`seo: título de "${page}" tem ${title.length} caracteres (máximo ${MAX_TITLE}).`);
    if (description.length > MAX_DESCRIPTION) {
      issues.push(`seo: descrição de "${page}" tem ${description.length} caracteres (máximo ${MAX_DESCRIPTION}).`);
    }
    if (PLACEHOLDER.test(title) || PLACEHOLDER.test(description)) {
      issues.push(`seo: título ou descrição de "${page}" tem placeholder [...].`);
    }
    const dup = titles.get(title);
    if (dup) issues.push(`seo: "${page}" e "${dup}" têm o mesmo título.`);
    else titles.set(title, page);
  }
  if (config.seo.shareImageAlt && PLACEHOLDER.test(config.seo.shareImageAlt)) issues.push("seo: shareImageAlt tem placeholder [...].");
  const share = config.seo.shareImageUrl;
  if (share && /\.(webp|svg)$/i.test(share)) {
    issues.push("seo: shareImageUrl deve ser JPG ou PNG (WhatsApp e redes não leem .webp/.svg de forma confiável); recomendado 1200x630 e menos de 300 KB.");
  }
  return issues;
}

/** Base absoluta do site (canonicalUrl sem barra final). Só existe quando o site é indexável: nada de URL inventada em demo. */
export function canonicalBase(config: SiteConfig): string | null {
  if (!isIndexable(config) || !config.seo.canonicalUrl) return null;
  return config.seo.canonicalUrl.replace(/\/+$/, "");
}

/** Origem (esquema + host) de canonicalUrl; usada como metadataBase. */
export function canonicalOrigin(config: SiteConfig): string | null {
  const base = canonicalBase(config);
  return base ? new URL(base).origin : null;
}

/**
 * URL canônica ABSOLUTA da página: base + rota. No export estático (trailingSlash) toda rota termina em "/", para o
 * canonical bater com a URL realmente servida; no servidor Node a rota é sem barra final (a home é a própria base + "/").
 */
export function pageUrl(config: SiteConfig, page: PageKey, trailingSlash = IS_STATIC_EXPORT): string | null {
  const base = canonicalBase(config);
  if (!base) return null;
  const path = PAGE_PATHS[page];
  if (path === "/") return `${base}/`;
  return `${base}${path}${trailingSlash ? "/" : ""}`;
}

const MIME: Record<string, string> = { jpg: "image/jpeg", jpeg: "image/jpeg", png: "image/png", webp: "image/webp", svg: "image/svg+xml", gif: "image/gif" };

/**
 * Imagem de compartilhamento absoluta: seo.shareImageUrl ou, na falta, a logo (quadrada, então sem "large"). Só em site
 * indexável e com arquivo interno. `large` é verdadeiro só quando o tenant definiu seo.shareImageUrl.
 */
export function shareImage(
  config: SiteConfig,
): { url: string; alt: string; type?: string; width?: number; height?: number; large: boolean } | null {
  const base = canonicalBase(config);
  const explicit = config.seo.shareImageUrl;
  const path = explicit ?? config.theme.logoUrl;
  if (!base || !path || !path.startsWith("/") || path.startsWith("//")) return null;
  const ext = path.split(".").pop()?.toLowerCase() ?? "";
  const dims = explicit && config.seo.shareImageWidth && config.seo.shareImageHeight;
  return {
    url: `${base}${path}`,
    alt: config.seo.shareImageAlt ?? config.identity.displayName,
    ...(MIME[ext] ? { type: MIME[ext] } : {}),
    ...(dims ? { width: config.seo.shareImageWidth!, height: config.seo.shareImageHeight! } : {}),
    large: !!explicit,
  };
}

/** Metadados por página: título/descrição próprios, canonical absoluto, Open Graph e Twitter; noindex em demo. */
export function pageMetadata(config: SiteConfig, page: PageKey): Metadata {
  const { title: raw, description } = rawPageTexts(config, page);
  const indexable = isIndexable(config);
  const title = config.isDemo ? `[Demonstração] ${raw}` : raw;
  const icons = config.theme.logoUrl ? { icon: publicUrl(config.theme.logoUrl) } : undefined;
  const siteName = config.identity.displayName;
  const base = { title, description, icons };

  if (!indexable) {
    // Demonstração/rascunho: noindex em todas as páginas, sem canonical, sem imagem e sem URL que sugira loja real.
    return {
      ...base,
      robots: { index: false, follow: false },
      openGraph: { title, description, siteName, locale: "pt_BR", type: "website" },
      twitter: { card: "summary", title, description },
    };
  }

  const url = pageUrl(config, page);
  const origin = canonicalOrigin(config);
  const image = shareImage(config);
  return {
    ...base,
    ...(origin ? { metadataBase: new URL(origin) } : {}),
    robots: { index: true, follow: true },
    alternates: url ? { canonical: url } : undefined,
    openGraph: {
      title,
      description,
      siteName,
      locale: "pt_BR",
      type: "website",
      ...(url ? { url } : {}),
      ...(image
        ? { images: [{ url: image.url, alt: image.alt, ...(image.type ? { type: image.type } : {}), ...(image.width ? { width: image.width, height: image.height } : {}) }] }
        : {}),
    },
    twitter: {
      // summary_large_image só com imagem própria de compartilhamento; a logo quadrada cai em "summary".
      card: image?.large ? "summary_large_image" : "summary",
      title,
      description,
      ...(image ? { images: [{ url: image.url, alt: image.alt }] } : {}),
    },
  };
}

/** robots.txt: demonstração/preview bloqueia tudo e não anuncia sitemap; site indexável libera e aponta o sitemap. */
export function buildRobots(config: SiteConfig): MetadataRoute.Robots {
  const base = canonicalBase(config);
  if (!base) return { rules: { userAgent: "*", disallow: "/" } };
  return { rules: { userAgent: "*", allow: "/" }, sitemap: `${base}/sitemap.xml` };
}

/**
 * sitemap.xml: só as páginas públicas, só quando indexável. Sem lastmod (um valor novo a cada build não informaria nada).
 * Em demonstração o sitemap é um urlset vazio, coerente com o robots (sem Sitemap).
 */
export function buildSitemap(config: SiteConfig): MetadataRoute.Sitemap {
  if (!isIndexable(config)) return [];
  return PAGE_KEYS.map((page) => ({ url: pageUrl(config, page)! }));
}

/**
 * JSON-LD FoodEstablishment só com campos reais do config e só em site indexável. Nunca inventa preço, avaliação,
 * horário estruturado ou endereço: horário é texto livre no config e por isso não entra.
 */
export function buildJsonLd(config: SiteConfig): Record<string, unknown> | null {
  const base = canonicalBase(config);
  if (!base) return null;
  const image = shareImage(config);
  const logo = config.theme.logoUrl && config.theme.logoUrl.startsWith("/") ? `${base}${config.theme.logoUrl}` : null;
  const ld: Record<string, unknown> = {
    "@context": "https://schema.org",
    "@type": "FoodEstablishment",
    name: config.identity.displayName,
    url: `${base}/`,
  };
  if (config.seo.description) ld.description = config.seo.description;
  if (logo) ld.logo = logo;
  if (image) ld.image = image.url;
  if (config.contact.whatsappE164) ld.telephone = `+${config.contact.whatsappE164}`;
  if (config.contact.instagramUrl?.startsWith("https://")) ld.sameAs = [config.contact.instagramUrl];
  // address fica de fora: contact.publicAddress é texto livre e PostalAddress pede campos estruturados
  // (rua, cidade, UF, CEP); sem eles o Rich Results Test acusaria erro. Entra quando o config ganhar esses campos.
  return ld;
}

/** Serializa JSON para dentro de <script>: escapa "<", ">", "&" e separadores de linha, então "</script>" nunca fecha a tag. */
export function jsonLdString(value: unknown): string {
  return JSON.stringify(value)
    .replace(/</g, "\\u003c")
    .replace(/>/g, "\\u003e")
    .replace(/&/g, "\\u0026")
    .split(String.fromCharCode(0x2028))
    .join("\\u2028")
    .split(String.fromCharCode(0x2029))
    .join("\\u2029");
}
