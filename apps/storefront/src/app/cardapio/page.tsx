import type { Metadata } from "next";
import { Storefront } from "@/components/Storefront";
import { pageMetadata } from "@/site-config/seo";
import { loadSiteConfig } from "@/site-config/load";

export const generateMetadata = (): Metadata => pageMetadata(loadSiteConfig(), "cardapio");

export default function CardapioPage() {
  return <Storefront config={loadSiteConfig()} page="menu" />;
}
