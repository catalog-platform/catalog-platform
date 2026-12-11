import Link from "next/link";
import { Fragment, type CSSProperties, type ElementType, type ReactNode } from "react";
import type { SiteConfig } from "@/site-config/schema";
import {
  activeSeasonal,
  dotsGrid,
  formatPhone,
  heroTitleLines,
  instagramHandle,
  orderMessageText,
  splitLines,
} from "@/site-config/format";
import { effectiveFillings } from "@/site-config/theme";
import { Tray } from "./illustration";
import { GlowTray, HeroPhoto, Lotus } from "./glow-art";
import { WhatsAppButton } from "./WhatsAppButton";

/** Título em várias linhas ("\n" no texto vira quebra). */
export function Lines({ text }: { text: string }) {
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

/**
 * Destaque sazonal (config.sections.seasonal): carimbo/etiqueta com o rótulo do cliente. Na home leva subtítulo e CTA
 * (`variant="home"`); no cardápio e em /encomendar é só o carimbo (`variant="page"`), com a nota opcional.
 * Sem o campo no config, não renderiza nada.
 */
export function SeasonalStamp({
  config,
  variant,
  note,
  skipIfInHeading,
}: {
  config: SiteConfig;
  variant: "home" | "page";
  note?: string | null;
  /** Título (h1) da página: se ele já diz o rótulo, o carimbo não repete a mesma frase logo acima. */
  skipIfInHeading?: string;
}) {
  const s = activeSeasonal(config);
  if (!s) return null;
  const flat = (t: string) => t.replace(/\s+/g, " ").trim().toLowerCase();
  if (skipIfInHeading && flat(skipIfInHeading).includes(flat(s.label))) return null;
  return (
    <div className={variant === "home" ? "sazonal sazonal-home" : "sazonal sazonal-pagina"} data-seasonal="true">
      <p className="sazonal-selo">{s.label}</p>
      {variant === "home" && (
        <>
          {s.subtitle && <p className="sazonal-sub">{s.subtitle}</p>}
          <Link className="sazonal-cta" href={s.ctaHref}>
            {s.ctaLabel}
            <svg className="seta" viewBox="0 0 14 12" width="14" height="12" aria-hidden="true" focusable="false">
              <path d="M1 6h11M7.5 1.5 12 6l-4.5 4.5" fill="none" stroke="currentColor" strokeWidth="2" />
            </svg>
          </Link>
        </>
      )}
      {variant === "page" && note && <p className="sazonal-sub">{note}</p>}
    </div>
  );
}

export function Hero({ config }: { config: SiteConfig }) {
  const { hero } = config;
  const lines = heroTitleLines(config);
  const glow = config.theme.family === "glow";
  return (
    <section className="tampa" aria-labelledby="hero-title">
      <div className="txt-h">
        {glow && <Lotus className="lotus" />}
        <SeasonalStamp config={config} variant="home" />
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
            {config.labels.orderTag && <i aria-hidden="true">{config.labels.orderTag}</i>}
            <span>{hero.ctaLabel}</span>
          </Link>
          <Link className="link-sub" href="/cardapio">
            {hero.secondaryLabel ?? "Ver cardápio"}
            <svg className="seta" viewBox="0 0 14 12" width="14" height="12" aria-hidden="true" focusable="false">
              <path d="M1 6h11M7.5 1.5 12 6l-4.5 4.5" fill="none" stroke="currentColor" strokeWidth="2" />
            </svg>
          </Link>
        </div>
      </div>
      {hero.tray && (
        <div className={hero.illustrationCaption ? "bandeja-wrap" : "bandeja-wrap sem-legenda"}>
          {glow && hero.image && <HeroPhoto image={hero.image} caption={hero.image.caption} />}
          {glow ? (
            <GlowTray cells={hero.tray.cells} fillings={effectiveFillings(config)} ariaLabel={hero.tray.ariaLabel} ribbon={hero.ribbon} />
          ) : (
            <Tray
              cells={hero.tray.cells}
              fillings={effectiveFillings(config)}
              ariaLabel={hero.tray.ariaLabel}
              emptyLabel={hero.tray.emptyLabel}
              ribbon={hero.ribbon}
              stamp={hero.stamp}
            />
          )}
          {hero.illustrationCaption && <p className="legenda">{hero.illustrationCaption}</p>}
        </div>
      )}
    </section>
  );
}

/** "Informações sobre os pedidos" (home): texto do cliente em cartão de comanda. Sem `sections.orderInfo`, não renderiza. */
export function OrderInfo({ config }: { config: SiteConfig }) {
  const info = config.sections.orderInfo;
  if (!info) return null;
  return (
    <section className="info-pedidos" aria-labelledby="order-info-title">
      <div className="comanda info-card">
        <h2 className="display" id="order-info-title">
          {info.heading}
        </h2>
        {info.paragraphs.map((p, i) => (
          <p key={i}>{p}</p>
        ))}
        {info.closing && <p className="info-fecho">{info.closing}</p>}
      </div>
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
          {order.caption && trayCells.length > 0 && config.theme.family !== "glow" && (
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

/** Glifo do Instagram (câmera arredondada) desenhado em SVG, decorativo: o nome acessível vem do texto do link. */
function InstagramIcon() {
  return (
    <svg className="ig-icone" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <rect x="3" y="3" width="18" height="18" rx="5.2" fill="none" stroke="currentColor" strokeWidth="2" />
      <circle cx="12" cy="12" r="4.1" fill="none" stroke="currentColor" strokeWidth="2" />
      <circle cx="17.4" cy="6.6" r="1.25" fill="currentColor" />
    </svg>
  );
}

/** Lista "Nome  (DD) número": cada número abre a conversa no WhatsApp. */
function WhatsAppList({ items }: { items: { name: string | null; whatsappE164: string }[] }) {
  return (
    <ul className="wa-lista">
      {items.map((w) => (
        <li key={w.whatsappE164}>
          {w.name && <span className="wa-nome">{w.name}</span>}
          <a className="link-sub" href={`https://wa.me/${w.whatsappE164}`} target="_blank" rel="noopener noreferrer">
            {formatPhone(w.whatsappE164)}
            <span className="visually-hidden"> (abre em nova aba)</span>
          </a>
        </li>
      ))}
    </ul>
  );
}

export function ContactLabel({ config, as: H = "h2" }: { config: SiteConfig; as?: ElementType }) {
  const { contact, identity, hero, sections } = config;
  const pending = config.isDemo ? "Pendente de aprovação" : null;
  const instagram = contact.instagramUrl ? instagramHandle(contact.instagramUrl) : null;
  // Todos os WhatsApps na mesma seção (o principal primeiro); a mensagem do pedido vai só para o principal.
  const whatsapps = [
    ...(contact.whatsappE164 ? [{ name: contact.whatsappName, whatsappE164: contact.whatsappE164 }] : []),
    ...contact.otherContacts.map((o) => ({ name: o.name as string | null, whatsappE164: o.whatsappE164 })),
  ];
  const rows: { label: string; value: ReactNode; big?: boolean }[] = [
    { label: config.labels.contactFromLabel, value: identity.displayName, big: true },
    { label: "WhatsApp", value: whatsapps.length > 1 ? <WhatsAppList items={whatsapps} /> : contact.whatsappE164 ? formatPhone(contact.whatsappE164) : pending, big: true },
    {
      label: "Instagram",
      value:
        contact.instagramUrl && instagram ? (
          <a className="link-sub ig-link" href={contact.instagramUrl} target="_blank" rel="noopener noreferrer">
            <span className="ig-tile">
              <InstagramIcon />
            </span>
            <span className="ig-nome">{instagram}</span>
            <span className="visually-hidden"> (abre em nova aba)</span>
          </a>
        ) : null,
    },
    { label: config.labels.contactHoursLabel, value: contact.hours ?? pending },
    { label: config.labels.contactDeliveryLabel, value: contact.deliveryInfo ?? pending },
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
          <dt>{config.labels.contactOrderLabel}</dt>
          <dd className="go">
            <WhatsAppButton
              e164={contact.whatsappE164}
              message={orderMessageText(config)}
              label="Chamar no WhatsApp"
              disabledNote={hero.ctaDisabledNote}
            />
            <Link className="link-sub" href="/encomendar">
              {config.labels.builderLink}
            </Link>
            <span>O contato por WhatsApp não reserva produtos: a disponibilidade é confirmada na conversa.</span>
            <div className="barras" aria-hidden="true" />
          </dd>
        </div>
      </dl>
    </section>
  );
}

/** Cabeçalho de /encomendar: título (h1) e introdução; o montador vem logo abaixo. */
export function BuilderHeading({ config }: { config: SiteConfig }) {
  const { heading, intro } = config.sections.builder;
  return (
    <section className="monte" aria-labelledby="builder-title">
      <SeasonalStamp config={config} variant="page" note={config.sections.seasonal?.builderNote} />
      <h1 className="display" id="builder-title">
        <Lines text={heading} />
      </h1>
      {intro && <p>{intro}</p>}
    </section>
  );
}
