import { Storefront } from "@/components/Storefront";
import { loadSiteConfig } from "@/site-config/load";

export default function HomePage() {
  return <Storefront config={loadSiteConfig()} />;
}
