import type { Metadata, Viewport } from "next";
import localFont from "next/font/local";
import { loadSiteConfig } from "@/site-config/load";
import { themeVars } from "@/site-config/theme";
import { globalMetadata } from "@/site-config/seo";
import "./globals.css";

// Fontes auto-hospedadas (WOFF2 no repositório, licença OFL em src/fonts); nenhuma requisição a CDN em runtime.
const bitter = localFont({
  src: "../fonts/bitter-latin-wght-normal.woff2",
  weight: "100 900",
  variable: "--font-bitter",
  display: "swap",
});
const playfair = localFont({
  src: [
    { path: "../fonts/playfair-display-latin-wght-normal.woff2", style: "normal" },
    { path: "../fonts/playfair-display-latin-wght-italic.woff2", style: "italic" },
  ],
  weight: "400 900",
  variable: "--font-playfair",
  display: "swap",
});
const nunitoSans = localFont({
  src: "../fonts/nunito-sans-latin-wght-normal.woff2",
  weight: "200 1000",
  variable: "--font-nunito-sans",
  display: "swap",
});
const bigShoulders = localFont({
  src: "../fonts/big-shoulders-display-latin-wght-normal.woff2",
  weight: "100 900",
  variable: "--font-big-shoulders",
  display: "swap",
});

/** Só o que é global: base das URLs, ícone e, em demonstração, noindex. Canonical, Open Graph e robots de site indexável ficam em cada página. */
export function generateMetadata(): Metadata {
  return globalMetadata(loadSiteConfig());
}

/** Cor da barra do navegador no celular: o cabeçalho escuro do tema (só na família caixa-carimbo; nas demais, o fundo). */
export function generateViewport(): Viewport {
  const { family, colors } = loadSiteConfig().theme;
  return { themeColor: family === "caixa-carimbo" && colors.surfaceDark ? colors.surfaceDark : colors.background };
}

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="pt-BR" className={`${bitter.variable} ${bigShoulders.variable} ${playfair.variable} ${nunitoSans.variable}`}>
      <body style={themeVars(loadSiteConfig())}>{children}</body>
    </html>
  );
}
