import type { Metadata } from "next";
import { loadSiteConfig } from "@/site-config/load";
import { themeVars } from "@/site-config/theme";
import { isIndexable } from "@/site-config/validate";
import "./globals.css";

export function generateMetadata(): Metadata {
  const config = loadSiteConfig();
  return {
    title: config.isDemo ? `[Demonstração] ${config.seo.title}` : config.seo.title,
    description: config.seo.description,
    robots: isIndexable(config) ? { index: true, follow: true } : { index: false, follow: false },
    alternates: config.seo.canonicalUrl ? { canonical: config.seo.canonicalUrl } : undefined,
  };
}

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="pt-BR">
      <body style={themeVars(loadSiteConfig())}>{children}</body>
    </html>
  );
}
