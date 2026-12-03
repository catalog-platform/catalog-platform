import "server-only";
import { readFileSync } from "node:fs";
import path from "node:path";
import { resolveCatalogEnv } from "./env";
import { publishErrors, validateSiteConfig } from "./validate";
import type { SiteConfig } from "./schema";
import { seoIssues } from "./seo";
import { withSiteDomain } from "./site-domain";

let warned = false;
const DEFAULT_PATH = "../../clients/empadas/site-config.example.json";

/**
 * Carrega o SiteConfig do arquivo. Em CATALOG_ENV=production o build falha
 * para demonstração, placeholders ou campos públicos ausentes.
 */
export function loadSiteConfig(): SiteConfig {
  const mode = resolveCatalogEnv(process.env);
  const file =path.resolve(/*turbopackIgnore: true*/ process.cwd(), process.env.SITE_CONFIG_PATH ?? DEFAULT_PATH);
  const result = validateSiteConfig(JSON.parse(readFileSync(file, "utf8")));
  if (!result.ok) {
    throw new Error(`SiteConfig inválido (${file}):\n- ${result.errors.join("\n- ")}`);
  }
  if (mode !== "production" && !warned) {
    warned = true;
    for (const issue of seoIssues(result.config)) console.warn(`[seo] ${issue}`);
  }
  if (mode === "production") {
    // O domínio público vem de SITE_DOMAIN (sem ele o build falha); os erros de domínio saem junto dos de publicação.
    const withDomain = withSiteDomain(result.config, process.env);
    // Sem domínio válido o canonicalUrl continua vazio; esse erro já está coberto pela mensagem de SITE_DOMAIN.
    const errors = [
      ...withDomain.errors,
      ...publishErrors(withDomain.config).filter((e) => withDomain.errors.length === 0 || !e.startsWith("seo.canonicalUrl")),
    ];
    if (errors.length) {
      throw new Error(`SiteConfig não publicável (${file}):\n- ${errors.join("\n- ")}`);
    }
    return withDomain.config;
  }
  return result.config;
}
