import { SiteShell } from "@/components/Storefront";
import { Skeleton } from "@/components/feedback";
import { loadSiteConfig } from "@/site-config/load";

export default function Loading() {
  return (
    <SiteShell config={loadSiteConfig()}>
      <section className="nf" aria-busy="true">
        <p className="visually-hidden" role="status">
          Carregando…
        </p>
        <Skeleton lines={4} />
      </section>
    </SiteShell>
  );
}
