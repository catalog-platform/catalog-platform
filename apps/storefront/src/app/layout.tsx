import type { Metadata } from "next";
import localFont from "next/font/local";
import { loadSiteConfig } from "@/site-config/load";
import { themeVars } from "@/site-config/theme";
import { isIndexable } from "@/site-config/validate";
import "./globals.css";

// Fontes auto-hospedadas (WOFF2 no repositório, licença OFL em src/fonts); nenhuma requisição a CDN em runtime.
const bitter = localFont({
  src: "../fonts/bitter-latin-wght-normal.woff2",
  weight: "100 900",
  variable: "--font-bitter",
  display: "swap",
});
const bigShoulders = localFont({
  src: "../fonts/big-shoulders-display-latin-wght-normal.woff2",
  weight: "100 900",
  variable: "--font-big-shoulders",
  display: "swap",
});

export function generateMetadata(): Metadata {
  const config = loadSiteConfig();
  return {
    title: config.isDemo ? `[Demonstração] ${config.seo.title}` : config.seo.title,
    description: config.seo.description,
    robots: isIndexable(config) ? { index: true, follow: true } : { index: false, follow: false },
    icons: config.theme.logoUrl ? { icon: config.theme.logoUrl } : undefined,
    alternates: config.seo.canonicalUrl ? { canonical: config.seo.canonicalUrl } : undefined,
  };
}

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="pt-BR" className={`${bitter.variable} ${bigShoulders.variable}`}>
      <body style={themeVars(loadSiteConfig())}>{children}</body>
    </html>
  );
}
