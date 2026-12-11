import type { CSSProperties } from "react";
import type { SiteConfig } from "./schema";

/** Cores de recheio usadas quando o tenant não define theme.colors.fillings. Material de ilustração, não marca. */
export const DEFAULT_FILLINGS = ["#8A9A4F", "#D9A441", "#8B5E34", "#5F6B35"] as const;

export function effectiveFillings(config: SiteConfig): string[] {
  return config.theme.colors.fillings.length ? config.theme.colors.fillings : [...DEFAULT_FILLINGS];
}

/** Fontes auto-hospedadas (next/font no layout) por variável CSS; outros nomes passam como família CSS. */
export function fontStack(name: string): string {
  if (name === "Big Shoulders Display") {
    return 'var(--font-big-shoulders), "Big Shoulders Display", "Arial Narrow", Impact, sans-serif';
  }
  if (name === "Bitter") return "var(--font-bitter), Bitter, Georgia, serif";
  if (name === "Playfair Display") return 'var(--font-playfair), "Playfair Display", Georgia, serif';
  if (name === "Nunito Sans") return 'var(--font-nunito-sans), "Nunito Sans", system-ui, sans-serif';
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
  // Texto sobre o secundário (botões, passos do contador, faixa de demonstração): tinta ou papel, o de maior contraste.
  // Com a paleta oliva é o papel; um tenant com secundário claro (laranja) recebe a tinta e continua legível.
  vars["--c-on-secondary"] = pickTextColor(colors.secondary, textOptions(config)).color;
  if (colors.accent) vars["--c-accent"] = colors.accent;
  if (colors.surfaceDark) vars["--c-surface-dark"] = colors.surfaceDark;
  if (colors.paper) vars["--c-paper"] = colors.paper;
  if (colors.highlight) vars["--c-highlight"] = colors.highlight;
  if (colors.sand) vars["--c-sand"] = colors.sand;
  return vars as CSSProperties;
}

function luminance(hex: string): number {
  const ch = [1, 3, 5].map((i) => {
    const v = parseInt(hex.slice(i, i + 2), 16) / 255;
    return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * ch[0]! + 0.7152 * ch[1]! + 0.0722 * ch[2]!;
}

/** Razão de contraste WCAG entre duas cores #RRGGBB. */
export function contrastRatio(a: string, b: string): number {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x) as [number, number];
  return (hi + 0.05) / (lo + 0.05);
}

export const MIN_TEXT_CONTRAST = 4.5;
export const DEFAULT_PAPER = "#FBF6EA";

/** Tinta (escura) e papel (clara) que o tema usa como cor de texto sobre fundos de recheio. */
export function textOptions(config: SiteConfig): { ink: string; paper: string } {
  return { ink: config.theme.colors.primary, paper: config.theme.colors.paper ?? DEFAULT_PAPER };
}

/** Escolhe tinta ou papel, o que tiver maior contraste com `bg`. */
export function pickTextColor(bg: string, opts: { ink: string; paper: string }): { color: string; ratio: number } {
  const ink = contrastRatio(bg, opts.ink);
  const paper = contrastRatio(bg, opts.paper);
  return ink >= paper ? { color: opts.ink, ratio: ink } : { color: opts.paper, ratio: paper };
}
