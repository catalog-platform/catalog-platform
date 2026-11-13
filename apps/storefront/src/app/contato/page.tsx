import type { Metadata } from "next";
import { Storefront } from "@/components/Storefront";
import { pageMetadata } from "@/site-config/seo";
import { loadSiteConfig } from "@/site-config/load";

export const generateMetadata = (): Metadata => pageMetadata(loadSiteConfig(), "contato");

export default function ContatoPage() {
  return <Storefront config={loadSiteConfig()} page="contact" />;
}
