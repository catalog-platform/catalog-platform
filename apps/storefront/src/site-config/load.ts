import "server-only";
import { readFileSync } from "node:fs";
import path from "node:path";
import { resolveCatalogEnv } from "./env";
import { publishErrors, validateSiteConfig } from "./validate";
import type { SiteConfig } from "./schema";
import { seoIssues } from "./seo";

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
    const errors = publishErrors(result.config);
    if (errors.length) {
      throw new Error(`SiteConfig não publicável (${file}):\n- ${errors.join("\n- ")}`);
    }
  }
  return result.config;
}
