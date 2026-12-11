import Link from "next/link";
import type { ReactNode } from "react";
import type { SiteConfig } from "@/site-config/schema";
import { themeVars } from "@/site-config/theme";
import { activeSeasonal, formatPhone, instagramHandle, menuSections, orderMessageText, whatsappLink } from "@/site-config/format";
import { BrandLink } from "./BrandLink";
import { NavMenu } from "./NavMenu";
import { EmptyState } from "./feedback";
import { ProductCard } from "./ProductCard";
import { OrderBuilder } from "./OrderBuilder";
import { IllustrationDefs } from "./caixa-carimbo/illustration";
import { GlowDefs } from "./caixa-carimbo/glow-art";
import { BuilderHeading, ContactLabel, Hero, Order, OrderInfo } from "./caixa-carimbo/sections";
import { MenuBrowser } from "./caixa-carimbo/MenuBrowser";
import "./caixa-carimbo/caixa-carimbo.css";
import "./caixa-carimbo/glow.css";

/** Páginas do site. Rotas estáveis: / , /cardapio , /encomendar , /contato (docs/25). */
export type StorefrontPage = "home" | "menu" | "order" | "contact";

/**
 * Componente de composição: toda marca, texto e cor vêm do SiteConfig. A família visual vem de
 * theme.family e a página de `page`. Casca (skip-link, banner, cabeçalho, rodapé) é comum a todas.
 */
export function Storefront({ config, page }: { config: SiteConfig; page: StorefrontPage }) {
  const cc = config.theme.family !== "generic";
  return (
    <SiteShell config={config}>
      {cc ? <CaixaCarimboPage config={config} page={page} /> : <GenericPage config={config} page={page} />}
    </SiteShell>
  );
}

/** Casca do site (skip-link, faixa de demonstração, cabeçalho com menu, rodapé): usada pelas páginas e pela 404 (não há loading.tsx: ele deixava o conteúdo do HTML estático em fallback de Suspense, visível só com JavaScript). */
export function SiteShell({ config, children }: { config: SiteConfig; children: ReactNode }) {
  const glow = config.theme.family === "glow";
  const cc = config.theme.family !== "generic";
  const { identity, navigation } = config;
  const seasonal = activeSeasonal(config);
  const navBadge = seasonal?.navBadge ? { href: seasonal.ctaHref, text: seasonal.navBadge } : null;
  return (
    <div className={glow ? "site cc glow" : cc ? "site cc" : "site"} style={themeVars(config)}>
      {glow ? <GlowDefs /> : cc && <IllustrationDefs />}
      <a className="skip-link" href="#conteudo">
        Ir para o conteúdo
      </a>
      {config.isDemo && (
        <aside aria-label="Aviso de demonstração">
          <p className="demo-banner" role="note">
            <strong>Demonstração:</strong> site em validação, ainda sem aprovação final da cliente. Não é uma loja real.
          </p>
        </aside>
      )}
      <header className="header">
        <BrandLink config={config} />
        <NavMenu items={navigation} badge={navBadge} />
      </header>
      <main id="conteudo" tabIndex={-1}>
        {children}
      </main>
      <footer className="footer">
        <p>
          {identity.displayName}
          {cc && config.isDemo ? " · Demonstração; dados comerciais pendentes." : ""}
        </p>
      </footer>
    </div>
  );
}

function CaixaCarimboPage({ config, page }: { config: SiteConfig; page: StorefrontPage }) {
  switch (page) {
    case "home":
      return (
        <>
          <Hero config={config} />
          <OrderInfo config={config} />
        </>
      );
    case "menu":
      return <MenuBrowser config={config} />;
    case "order":
      return (
        <>
          <BuilderHeading config={config} />
          <OrderBuilder config={config} />
        </>
      );
    case "contact":
      return (
        <>
          <ContactLabel config={config} as="h1" />
          <Order config={config} />
        </>
      );
  }
}

function GenericPage({ config, page }: { config: SiteConfig; page: StorefrontPage }) {
  const { identity, contact, sections: copy } = config;
  const sections = menuSections(config);

  if (page === "home") {
    const info = copy.orderInfo;
    return (
      <>
        <section className="hero" aria-labelledby="hero-title">
          <h1 id="hero-title">{identity.displayName}</h1>
          {identity.tagline && <p className="tagline">{identity.tagline}</p>}
          <p className="cta-links">
            <Link className="btn" href="/cardapio">
              Ver cardápio
            </Link>{" "}
            <Link className="btn" href="/encomendar">
              Encomendar
            </Link>
          </p>
        </section>
        {info && (
          <section className="order-info" aria-labelledby="order-info-title">
            <h2 id="order-info-title">{info.heading}</h2>
            {info.paragraphs.map((p, i) => (
              <p key={i}>{p}</p>
            ))}
            {info.closing && <p>{info.closing}</p>}
          </section>
        )}
      </>
    );
  }

  if (page === "menu") {
    return (
      <section className="menu" aria-labelledby="menu-title">
        <h1 id="menu-title">{copy.menu.heading.replace("\n", " ")}</h1>
        {copy.menu.note && <p className="note">{copy.menu.note}</p>}
        {sections.length === 0 ? (
          <EmptyState title="O cardápio ainda está sendo preparado.">
            Volte em breve ou fale com a gente para saber o que está disponível.
          </EmptyState>
        ) : (
          sections.map(({ category, products }) => (
            <div key={category.key} className="category">
              <h2>{category.name}</h2>
              <ul className="products">
                {products.map((p) => (
                  <ProductCard key={p.key} product={p} whatsappE164={contact.whatsappE164} showExample={config.sections.menu.showExamplePrices} />
                ))}
              </ul>
            </div>
          ))
        )}
      </section>
    );
  }

  if (page === "order") {
    return (
      <>
        <BuilderHeading config={config} />
        <OrderBuilder config={config} />
      </>
    );
  }

  return (
    <section className="contact" aria-labelledby="contact-title">
      <h1 id="contact-title">{copy.contact.heading.replace("\n", " ")}</h1>
      {contact.whatsappE164 ? (
        <a className="btn" href={whatsappLink(contact.whatsappE164, orderMessageText(config))}>
          Chamar no WhatsApp
        </a>
      ) : (
        <EmptyState title="O canal de contato ainda não foi configurado.">
          Assim que o número for confirmado, o botão de WhatsApp aparece aqui.
        </EmptyState>
      )}
      <p className="note">
        O contato por WhatsApp não reserva produtos: a disponibilidade é confirmada na conversa.{" "}
        <Link href="/encomendar">Montar uma encomenda</Link>
      </p>
      {contact.whatsappE164 && contact.otherContacts.length > 0 && (
        <ul>
          <li>
            WhatsApp{contact.whatsappName ? ` ${contact.whatsappName}` : ""}: {formatPhone(contact.whatsappE164)}
          </li>
          {contact.otherContacts.map((o) => (
            <li key={o.whatsappE164}>
              WhatsApp {o.name}:{" "}
              <a href={`https://wa.me/${o.whatsappE164}`} target="_blank" rel="noopener noreferrer">
                {formatPhone(o.whatsappE164)}
                <span className="visually-hidden"> (abre em nova aba)</span>
              </a>
            </li>
          ))}
        </ul>
      )}
      {contact.instagramUrl && (
        <p>
          Instagram:{" "}
          <a href={contact.instagramUrl} target="_blank" rel="noopener noreferrer">
            {instagramHandle(contact.instagramUrl)}
            <span className="visually-hidden"> (abre em nova aba)</span>
          </a>
        </p>
      )}
      {contact.hours && <p>Horário: {contact.hours}</p>}
      {contact.deliveryInfo && <p>{contact.deliveryInfo}</p>}
      {contact.publicAddress && <p>{contact.publicAddress}</p>}
    </section>
  );
}
