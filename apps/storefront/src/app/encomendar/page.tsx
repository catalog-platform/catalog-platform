import type { Metadata } from "next";
import { Storefront } from "@/components/Storefront";
import { pageMetadata } from "@/site-config/seo";
import { loadSiteConfig } from "@/site-config/load";

export const generateMetadata = (): Metadata => pageMetadata(loadSiteConfig(), "encomendar");

export default function EncomendarPage() {
  return <Storefront config={loadSiteConfig()} page="order" />;
}
