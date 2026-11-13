import Link from "next/link";
import type { CSSProperties } from "react";
import type { SiteConfig } from "@/site-config/schema";
import { menuSections, whatsappLink } from "@/site-config/format";
import { NavMenu } from "./NavMenu";
import { EmptyState } from "./feedback";
import { ProductCard } from "./ProductCard";

/** Componente de composição: toda marca, texto e cor vêm do SiteConfig. */
export function Storefront({ config }: { config: SiteConfig }) {
  const { identity, theme, contact, navigation } = config;
  const sections = menuSections(config);
  const style = {
    "--c-primary": theme.colors.primary,
    "--c-secondary": theme.colors.secondary,
    "--c-bg": theme.colors.background,
    "--c-text": theme.colors.text,
    "--f-heading": theme.fontHeading,
    "--f-body": theme.fontBody,
  } as CSSProperties;

  return (
    <div className="site" style={style}>
      <a className="skip-link" href="#conteudo">
        Ir para o conteúdo
      </a>
      {config.isDemo && (
        <p className="demo-banner" role="note">
          Demonstração: conteúdo ilustrativo ainda não aprovado pelo cliente. Não é uma loja real.
        </p>
      )}

      <header className="header">
        <Link className="brand" href="/">
          {identity.displayName}
        </Link>
        <NavMenu items={navigation} />
      </header>

      <main id="conteudo">
        <section className="hero" aria-labelledby="hero-title">
          <h1 id="hero-title">{identity.displayName}</h1>
          {identity.tagline && <p className="tagline">{identity.tagline}</p>}
          <a className="btn" href="#cardapio">
            Ver cardápio
          </a>
        </section>

        <section id="cardapio" className="menu" aria-labelledby="menu-title">
          <h2 id="menu-title">Cardápio</h2>
          {sections.length === 0 ? (
            <EmptyState title="O cardápio ainda está sendo preparado.">
              Volte em breve ou fale com a gente para saber o que está disponível.
            </EmptyState>
          ) : (
            sections.map(({ category, products }) => (
              <div key={category.key} className="category">
                <h3>{category.name}</h3>
                <ul className="products">
                  {products.map((p) => (
                    <ProductCard key={p.key} product={p} whatsappE164={contact.whatsappE164} />
                  ))}
                </ul>
              </div>
            ))
          )}
        </section>

        <section id="contato" className="contact" aria-labelledby="contact-title">
          <h2 id="contact-title">Contato e encomendas</h2>
          {contact.whatsappE164 ? (
            <a className="btn" href={whatsappLink(contact.whatsappE164, "Olá! Gostaria de fazer uma encomenda.")}>
              Chamar no WhatsApp
            </a>
          ) : (
            <EmptyState title="O canal de contato ainda não foi configurado.">
              Assim que o número for confirmado, o botão de WhatsApp aparece aqui.
            </EmptyState>
          )}
          <p className="note">O contato por WhatsApp não reserva produtos: a disponibilidade é confirmada na conversa.</p>
          {contact.hours && <p>Horário: {contact.hours}</p>}
          {contact.publicAddress && <p>{contact.publicAddress}</p>}
        </section>
      </main>

      <footer className="footer">
        <p>{identity.displayName}</p>
      </footer>
    </div>
  );
}
