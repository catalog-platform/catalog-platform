import type { Metadata } from "next";
import { Storefront } from "@/components/Storefront";
import { pageMetadata, buildJsonLd, jsonLdString } from "@/site-config/seo";
import { loadSiteConfig } from "@/site-config/load";

export const generateMetadata = (): Metadata => pageMetadata(loadSiteConfig(), "home");

export default function HomePage() {
  const config = loadSiteConfig();
  // JSON-LD só em site indexável e só com campos reais do config (nenhum em demonstração).
  const jsonLd = buildJsonLd(config);
  return (
    <>
      {jsonLd && <script type="application/ld+json" dangerouslySetInnerHTML={{ __html: jsonLdString(jsonLd) }} />}
      <Storefront config={config} page="home" />
    </>
  );
}
