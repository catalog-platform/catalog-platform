import Link from "next/link";
import type { CSSProperties } from "react";
import type { SiteConfig } from "@/site-config/schema";
import { formatPrice, menuSections, productMessage, whatsappLink } from "@/site-config/format";

/** Componente puro: toda marca, texto e cor vêm do SiteConfig. */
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
      {config.isDemo && (
        <p className="demo-banner" role="note">
          Demonstração: conteúdo ilustrativo ainda não aprovado pelo cliente. Não é uma loja real.
        </p>
      )}

      <header className="header">
        <Link className="brand" href="/">
          {identity.displayName}
        </Link>
        <nav aria-label="Principal">
          <ul>
            {navigation.map((item) => (
              <li key={`${item.href}|${item.label}`}>
                <a href={item.href}>{item.label}</a>
              </li>
            ))}
          </ul>
        </nav>
      </header>

      <main>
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
            <div className="state">
              <p className="state-title">O cardápio ainda está sendo preparado.</p>
              <p>Volte em breve ou fale com a gente para saber o que está disponível.</p>
            </div>
          ) : (
            sections.map(({ category, products }) => (
              <div key={category.key} className="category">
                <h3>{category.name}</h3>
                <ul className="products">
                  {products.map((p) => (
                    <li key={p.key} className="product">
                      <div className="product-head">
                        <h4>{p.name}</h4>
                        {p.priceCents !== null && (
                          <p className="price">
                            {formatPrice(p.priceCents)} <span>/ {p.unitLabel}</span>
                          </p>
                        )}
                      </div>
                      {p.description && <p>{p.description}</p>}
                      {contact.whatsappE164 && (
                        <a className="link" href={whatsappLink(contact.whatsappE164, productMessage(p.name))}>
                          Perguntar pelo WhatsApp
                        </a>
                      )}
                    </li>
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
            <div className="state">
              <p className="state-title">O canal de contato ainda não foi configurado.</p>
              <p>Assim que o número for confirmado, o botão de WhatsApp aparece aqui.</p>
            </div>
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
