import type { SiteConfig } from "./schema";

/** Site que pode aparecer em buscadores: não é demonstração e tem aprovação comercial (publishable). */
export function isIndexable(config: SiteConfig): boolean {
  return !config.isDemo && config.publishable;
}
