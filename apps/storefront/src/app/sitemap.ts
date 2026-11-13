import type { MetadataRoute } from "next";
import { loadSiteConfig } from "@/site-config/load";
import { buildSitemap } from "@/site-config/seo";

// Gerado no build (também no export estático). Só páginas públicas e só quando indexável; em demo, urlset vazio.
export const dynamic = "force-static";

export default function sitemap(): MetadataRoute.Sitemap {
  return buildSitemap(loadSiteConfig());
}
