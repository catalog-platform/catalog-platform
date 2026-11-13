import Link from "next/link";
import type { Metadata } from "next";
import { SiteShell } from "@/components/Storefront";
import { loadSiteConfig } from "@/site-config/load";

// Só o título: o Next já emite <meta name="robots" content="noindex"> na página não encontrada (uma única meta robots).
// Nada de canonical, og:url ou og:image herdados da home: o layout só traz o global.
export const metadata: Metadata = {
  title: "Página não encontrada",
  alternates: { canonical: null },
};

/** 404 dentro do tema: mesmo cabeçalho, menu, faixa de demonstração e rodapé das demais páginas. */
export default function NotFound() {
  const config = loadSiteConfig();
  return (
    <SiteShell config={config}>
      <section className="nf" aria-labelledby="nf-title">
        <p className="kicker">Erro 404</p>
        <h1 className="display" id="nf-title">
          Essa caixa
          <br />
          está vazia.
        </h1>
        <p className="lede">A página que você procura não está aqui. O endereço pode ter mudado ou estar incorreto.</p>
        <div className="cta-row">
          <Link className="etiqueta-btn" href="/">
            <i aria-hidden="true">INÍCIO</i>
            <span>Voltar ao início</span>
          </Link>
          <Link className="link-sub" href="/cardapio">
            Ver cardápio
          </Link>
        </div>
      </section>
    </SiteShell>
  );
}
