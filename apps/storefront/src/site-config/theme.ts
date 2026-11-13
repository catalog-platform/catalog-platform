import type { CSSProperties } from "react";
import type { SiteConfig } from "./schema";

/** Cores de recheio usadas quando o tenant não define theme.colors.fillings. Material de ilustração, não marca. */
export const DEFAULT_FILLINGS = ["#7C8A3C", "#D9593C", "#F1B52E", "#4A4424"] as const;

export function effectiveFillings(config: SiteConfig): string[] {
  return config.theme.colors.fillings.length ? config.theme.colors.fillings : [...DEFAULT_FILLINGS];
}

/** Fontes auto-hospedadas (next/font no layout) por variável CSS; outros nomes passam como família CSS. */
export function fontStack(name: string): string {
  if (name === "Big Shoulders Display") {
    return 'var(--font-big-shoulders), "Big Shoulders Display", "Arial Narrow", Impact, sans-serif';
  }
  if (name === "Bitter") return "var(--font-bitter), Bitter, Georgia, serif";
  return name;
}

/** Tokens de tema do tenant como variáveis CSS. Aplicados no body (layout) e no wrapper do Storefront. */
export function themeVars(config: SiteConfig): CSSProperties {
  const { colors, fontHeading, fontBody } = config.theme;
  const vars: Record<string, string> = {
    "--c-primary": colors.primary,
    "--c-secondary": colors.secondary,
    "--c-bg": colors.background,
    "--c-text": colors.text,
    "--f-heading": fontStack(fontHeading),
    "--f-body": fontStack(fontBody),
  };
  if (colors.accent) vars["--c-accent"] = colors.accent;
  if (colors.surfaceDark) vars["--c-surface-dark"] = colors.surfaceDark;
  if (colors.paper) vars["--c-paper"] = colors.paper;
  if (colors.highlight) vars["--c-highlight"] = colors.highlight;
  return vars as CSSProperties;
}
