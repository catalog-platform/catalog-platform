import type { MetadataRoute } from "next";
import { loadSiteConfig } from "@/site-config/load";
import { buildRobots } from "@/site-config/seo";

// Gerado no build (também no export estático). Demonstração/preview: "Disallow: /" e sem Sitemap.
export const dynamic = "force-static";

export default function robots(): MetadataRoute.Robots {
  return buildRobots(loadSiteConfig());
}
