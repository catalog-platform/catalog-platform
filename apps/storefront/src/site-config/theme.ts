import type { CSSProperties } from "react";
import type { SiteConfig } from "./schema";

/** Tokens de tema do tenant como variáveis CSS. Aplicados no body (layout) e no wrapper do Storefront. */
export function themeVars(config: SiteConfig): CSSProperties {
  const { colors, fontHeading, fontBody } = config.theme;
  return {
    "--c-primary": colors.primary,
    "--c-secondary": colors.secondary,
    "--c-bg": colors.background,
    "--c-text": colors.text,
    "--f-heading": fontHeading,
    "--f-body": fontBody,
  } as CSSProperties;
}
