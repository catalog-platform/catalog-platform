import Link from "next/link";
import { Fragment, type CSSProperties, type ElementType } from "react";
import type { SiteConfig } from "@/site-config/schema";
import { dotsGrid, formatPhone, formatPrice, heroTitleLines, menuSections, orderMessageText, splitLines } from "@/site-config/format";
import { DEFAULT_FILLINGS, effectiveFillings, textOptions } from "@/site-config/theme";
import { EmptyState } from "../feedback";
import { ProductCardCaixa, type CaixaVariant } from "./ProductCardCaixa";
import { Tray } from "./illustration";
import { WhatsAppButton } from "./WhatsAppButton";

/** Título em várias linhas ("\n" no texto vira quebra). */
function Lines({ text }: { text: string }) {
  return (
    <>
      {splitLines(text).map((l, i) => (
        <Fragment key={i}>
          {i > 0 && <br />}
          {l}
        </Fragment>
      ))}
    </>
  );
}

/** Selo de conteúdo de exemplo: só aparece em demonstração. */
function ExampleBadge({ config }: { config: SiteConfig }) {
  return config.isDemo ? <span className="ex">exemplo</span> : null;
}

export function Hero({ config }: { config: SiteConfig }) {
  const { hero } = config;
  const lines = heroTitleLines(config);
  return (
    <section className="tampa" aria-labelledby="hero-title">
      <div className="txt-h">
        {hero.kicker && (
          <p className="kicker">
            {hero.kicker} <ExampleBadge config={config} />
          </p>
        )}
        <h1 className="display" id="hero-title">
          {lines.map((l, i) => (
            <Fragment key={i}>
              {i > 0 && " "}
              <span className={i === 1 ? "l2" : undefined}>{l}</span>
            </Fragment>
          ))}
        </h1>
      </div>
      <div className="txt-b">
        {hero.lede && <p className="lede">{hero.lede}</p>}
        <div className="cta-row">
          <Link className="etiqueta-btn" href="/encomendar">
            <i aria-hidden="true">PEDIDO</i>
            <span>{hero.ctaLabel}</span>
          </Link>
          <Link className="link-sub" href="/cardapio">
            {hero.secondaryLabel ?? "Ver cardápio"}
            <svg className="seta" viewBox="0 0 12 14" width="12" height="14" aria-hidden="true" focusable="false">
              <path d="M6 1v11M1.5 7.5 6 12l4.5-4.5" fill="none" stroke="currentColor" strokeWidth="2" />
            </svg>
          </Link>
        </div>
      </div>
      {hero.tray && (
        <div className="bandeja-wrap">
          <Tray
            cells={hero.tray.cells}
            fillings={effectiveFillings(config)}
            ariaLabel={hero.tray.ariaLabel}
            emptyLabel={hero.tray.emptyLabel}
            ribbon={hero.ribbon}
            stamp={hero.stamp}
          />
          {hero.illustrationCaption && <p className="legenda">{hero.illustrationCaption}</p>}
        </div>
      )}
    </section>
  );
}

const pad = (n: number) => String(n).padStart(2, "0");

export function Menu({ config, as: H = "h2" }: { config: SiteConfig; as?: ElementType }) {
  const sections = menuSections(config);
  const { heading, intro, note } = config.sections.menu;
  const pricePending = config.isDemo ? "R$ —" : null;
  return (
    <section className="forno on-dark" id="cardapio" aria-labelledby="menu-title">
      <div className="cab-sec">
        <H className="display" id="menu-title">
          <Lines text={heading} />
        </H>
        {intro && <p>{intro}</p>}
      </div>
      {note && <p className="nota-menu">{note}</p>}
      {sections.length === 0 ? (
        <EmptyState title="O cardápio ainda está sendo preparado.">
          Volte em breve ou fale com a gente para saber o que está disponível.
        </EmptyState>
      ) : (
        sections.map(({ category, products }, i) => {
          const layout = category.layout;
          const variant: CaixaVariant =
            layout === "etiquetas" ? "etiqueta" : layout === "bandeja" ? "bandeja" : "talao";
          const cards = products.map((p, j) => (
            <ProductCardCaixa
              key={p.key}
              product={p}
              variant={variant}
              pricePending={pricePending}
              index={j}
              textOptions={textOptions(config)}
            />
          ));
          return (
            <div key={category.key} className={`cat cat-${layout}`}>
              <div className="cat-h">
                <span className="n" aria-hidden="true">
                  {pad(i + 1)}
                </span>
                <h2 className="display">{category.name}</h2>
                {category.description && <p>{category.description}</p>}
              </div>
              {layout === "etiquetas" ? (
                <ul className="tags">{cards}</ul>
              ) : layout === "bandeja" ? (
                <div className="mini">
                  <ul className="fila" style={{ "--n": Math.min(products.length, 6) } as CSSProperties}>
                    {cards}
                  </ul>
                </div>
              ) : (
                <div className={layout === "prosa" ? "talao curto" : "talao"}>
                  <ul>{cards}</ul>
                </div>
              )}
              <p className="cat-cta">
                <Link href="/encomendar" aria-label={`Encomendar estes sabores: ${category.name}`}>
                  Encomendar estes sabores
                </Link>
              </p>
            </div>
          );
        })
      )}
    </section>
  );
}

export function BoxSizes({ config, as: H = "h2" }: { config: SiteConfig; as?: ElementType }) {
  if (config.boxSizes.length === 0) return null;
  const { heading, intro, note } = config.sections.sizes;
  return (
    <section className="caixas" id="caixas" aria-labelledby="sizes-title">
      <div className="cab-cx">
        <H className="display" id="sizes-title">
          <Lines text={heading} />
        </H>
        {intro && <p>{intro}</p>}
      </div>
      <ul className="fila-cx">
        {config.boxSizes.map((b) => {
          const { cols, rows, small } = dotsGrid(b.count);
          return (
            <li key={b.key} className={small ? "cx grande" : "cx"} style={{ "--cols": cols, "--rows": rows } as CSSProperties}>
              <svg
                className="dots"
                viewBox={`0 0 ${cols} ${rows}`}
                role="img"
                aria-label={`${b.label}: ${b.count} pontos, um por unidade`}
              >
                {Array.from({ length: b.count }, (_, i) => (
                  <circle key={i} cx={(i % cols) + 0.5} cy={Math.floor(i / cols) + 0.5} r={small ? 0.36 : 0.4} />
                ))}
              </svg>
              <span className="n display" aria-hidden="true">
                {b.count}
              </span>
              <span className="l">{b.label}</span>
            </li>
          );
        })}
      </ul>
      {note && <p className="nota-cx cab-cx">{note}</p>}
    </section>
  );
}

export function Order({ config, as: H = "h2" }: { config: SiteConfig; as?: ElementType }) {
  const { order, sections } = config;
  if (order.steps.length === 0 && order.messageLines.length === 0) return null;
  const trayCells = config.hero.tray?.cells.filter((c) => c >= 0).slice(0, 8) ?? [];
  return (
    <section className="como" id="encomendar" aria-labelledby="order-title">
      <div>
        <H className="display" id="order-title">
          <Lines text={sections.order.heading} />
        </H>
        {order.steps.length > 0 && (
          <div className="comanda" data-label={order.comandaLabel}>
            <ol>
              {order.steps.map((s, i) => (
                <li key={i}>
                  <div>
                    <strong>{s.title}</strong>
                    <span>{s.text}</span>
                  </div>
                </li>
              ))}
            </ol>
          </div>
        )}
      </div>
      {order.messageLines.length > 0 && (
        <div className="zap">
          {order.messageHeading && (
            <h3>
              {order.messageHeading} <ExampleBadge config={config} />
            </h3>
          )}
          <div className="bolha">
            {order.messageLines.map((l, i) => (
              <p key={i}>{l}</p>
            ))}
          </div>
          {order.caption && trayCells.length > 0 && (
            <div className="caixa-fechada">
              <Tray cells={trayCells} fillings={effectiveFillings(config)} ariaLabel="" small />
              <p>{order.caption}</p>
            </div>
          )}
        </div>
      )}
    </section>
  );
}

export function ContactLabel({ config, as: H = "h2" }: { config: SiteConfig; as?: ElementType }) {
  const { contact, identity, hero, sections } = config;
  const pending = config.isDemo ? "Pendente de aprovação" : null;
  const rows: { label: string; value: string | null; big?: boolean }[] = [
    { label: "De", value: identity.displayName, big: true },
    { label: "WhatsApp", value: contact.whatsappE164 ? formatPhone(contact.whatsappE164) : pending, big: true },
    { label: "Horário de atendimento", value: contact.hours ?? pending },
    { label: "Retirada / entrega / área", value: contact.deliveryInfo ?? pending },
    { label: "Endereço", value: contact.publicAddress },
  ];
  return (
    <section className="contato on-dark" id="contato" aria-labelledby="contact-title">
      <H className="display" id="contact-title">
        <Lines text={sections.contact.heading} />
      </H>
      <dl className="rotulo">
        {rows
          .filter((r) => r.value)
          .map((r) => (
            <div key={r.label}>
              <dt>{r.label}</dt>
              <dd className={r.big ? "big display" : undefined}>{r.value}</dd>
            </div>
          ))}
        <div className="w">
          <dt>Pedido</dt>
          <dd className="go">
            <WhatsAppButton
              e164={contact.whatsappE164}
              message={orderMessageText(config)}
              label="Chamar no WhatsApp"
              disabledNote={hero.ctaDisabledNote}
            />
            <Link className="link-sub" href="/encomendar">
              Montar uma encomenda
            </Link>
            <span>O contato por WhatsApp não reserva produtos: a disponibilidade é confirmada na conversa.</span>
            <div className="barras" aria-hidden="true" />
          </dd>
        </div>
      </dl>
    </section>
  );
}

/** Destaques curtos da home: produtos escolhidos em home.highlightKeys, com cor do sabor e preço (se houver). */
export function Highlights({ config }: { config: SiteConfig }) {
  const keys = config.home.highlightKeys;
  const items = keys
    .map((k) => config.products.find((p) => p.key === k && p.status === "PUBLISHED"))
    .filter((p): p is NonNullable<typeof p> => !!p);
  if (items.length === 0) return null;
  return (
    <section className="destaques" aria-labelledby="highlights-title">
      <h2 className="display" id="highlights-title">
        {config.home.highlightHeading}
      </h2>
      <ul>
        {items.map((p, i) => (
          <li key={p.key} style={{ "--c": p.fillingColor ?? DEFAULT_FILLINGS[i % DEFAULT_FILLINGS.length] } as CSSProperties}>
            <span className="sw" aria-hidden="true" />
            <strong>{p.name}</strong>
            {p.priceCents !== null && (
              <span className="pr">
                {formatPrice(p.priceCents)} / {p.unitLabel}
                {config.isDemo && " (exemplo)"}
              </span>
            )}
          </li>
        ))}
      </ul>
      <p className="mais">
        <Link href="/cardapio">Ver cardápio completo</Link>
        <Link href="/encomendar">Encomendar</Link>
      </p>
    </section>
  );
}

/** Cabeçalho de /encomendar: título (h1) e introdução; o montador vem logo abaixo. */
export function BuilderHeading({ config }: { config: SiteConfig }) {
  const { heading, intro } = config.sections.builder;
  return (
    <section className="monte" aria-labelledby="builder-title">
      <h1 className="display" id="builder-title">
        <Lines text={heading} />
      </h1>
      {intro && <p>{intro}</p>}
    </section>
  );
}
