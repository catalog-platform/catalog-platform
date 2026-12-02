import type { SiteConfig } from "./schema";

/**
 * Domínio público do site em produção, vindo da variável de ambiente SITE_DOMAIN (nunca do repositório: o domínio ainda
 * será comprado pela cliente). Formato exigido: origem https, sem barra final, sem caminho, porta, query ou hash.
 * Ex.: https://exemplo.com.br
 */
const HOST = /^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)*\.[a-z][a-z0-9-]*[a-z0-9]$/;

export type SiteDomainResult = { ok: true; value: string } | { ok: false; error: string };

export function parseSiteDomain(raw: string | undefined): SiteDomainResult {
  const bad = (detail: string): SiteDomainResult => ({
    ok: false,
    error: `SITE_DOMAIN inválido (${detail}). Use o endereço https do site sem barra final, por exemplo https://exemplo.com.br.`,
  });
  if (raw === undefined || raw.trim() === "") {
    return {
      ok: false,
      error:
        "SITE_DOMAIN não definido. O build de produção precisa do domínio público do site (ex.: https://exemplo.com.br, sem barra final) " +
        "para gerar canonical, Open Graph, sitemap e robots. Defina a variável de ambiente SITE_DOMAIN; não há domínio padrão.",
    };
  }
  const v = raw.trim();
  if (v !== raw) return bad("há espaços no começo ou no fim");
  if (!v.startsWith("https://")) return bad("precisa começar com https://");
  if (v.endsWith("/")) return bad("remova a barra final");
  const host = v.slice("https://".length);
  if (/[/?#@:\\\s]/.test(host)) return bad("só o domínio, sem caminho, porta, usuário, query ou hash");
  if (host !== host.toLowerCase()) return bad("use letras minúsculas");
  if (!HOST.test(host)) return bad("domínio com formato inválido");
  return { ok: true, value: v };
}

/**
 * Em produção, o domínio vem de SITE_DOMAIN e substitui seo.canonicalUrl (única fonte de canonical, OG, sitemap, robots e
 * JSON-LD). Devolve a config alterada e/ou o erro; nunca inventa domínio.
 */
export function withSiteDomain(
  config: SiteConfig,
  env: Record<string, string | undefined>,
): { config: SiteConfig; errors: string[] } {
  const r = parseSiteDomain(env.SITE_DOMAIN);
  if (!r.ok) return { config, errors: [r.error] };
  return { config: { ...config, seo: { ...config.seo, canonicalUrl: r.value } }, errors: [] };
}
