"use client";

import { useEffect, useRef, useState, useSyncExternalStore } from "react";
import type { ChangeEvent, CSSProperties, MouseEvent } from "react";
import type { SiteConfig } from "@/site-config/schema";
import { formatPrice, menuSections, whatsappLink } from "@/site-config/format";
import {
  MAX_ADDRESS,
  MAX_ADDRESS_NOTE,
  MAX_NAME,
  MAX_NOTES,
  MAX_QUANTITY,
  NO_SLOTS_DATE_TEXT,
  NO_SLOTS_TODAY_TEXT,
  WA_TOO_LONG_TEXT,
  addressRequired,
  availableTimeSlots,
  normalizeOrderState,
  buildOrderMessage,
  clampQuantity,
  emptyOrderState,
  firstErrorField,
  minOrderDate,
  orderTotals,
  orderableProducts,
  toDateInput,
  pluralUnits,
  validateOrder,
  waLinkTooLong,
  type OrderErrors,
  type OrderField,
  type OrderState,
} from "@/site-config/order";
import "./order-builder.css";

/** Relógio por minuto: no servidor vale 0 (sem "agora"), então o HTML estático não depende da data do build. */
function subscribeMinute(cb: () => void) {
  const id = setInterval(cb, 60_000);
  return () => clearInterval(id);
}
const minuteNow = () => Math.floor(Date.now() / 60_000);
const serverNow = () => 0;

type Status = { kind: "ok" | "error"; text: string } | null;

const prefersReducedMotion = () =>
  typeof window !== "undefined" && window.matchMedia("(prefers-reduced-motion: reduce)").matches;

/**
 * Montador de pedido. O estado vive só neste componente (navegador): nada é guardado nem enviado a
 * servidor, não há estoque, reserva, carrinho persistente nem pagamento. O resultado é um texto.
 */
export function OrderBuilder({ config }: { config: SiteConfig }) {
  // /encomendar?sabor=<chave> pré-seleciona 1 unidade. A busca é lida no cliente (sem Suspense, funciona no export
  // estático): no servidor vale "" e, depois da hidratação, a troca da chave remonta o montador já com o sabor.
  const search = useSyncExternalStore(noopSubscribe, readSearch, () => "");
  const wanted = new URLSearchParams(search).get("sabor");
  const initialKey = wanted && orderableProducts(config).some((p) => p.key === wanted) ? wanted : null;
  return <OrderBuilderInner key={initialKey ?? "-"} config={config} initialKey={initialKey} />;
}

const flatName = (config: SiteConfig, key: string) => orderableProducts(config).find((p) => p.key === key)?.name ?? "";
const isTextField = (t: EventTarget) =>
  t instanceof HTMLElement && /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName) && (t as HTMLInputElement).type !== "radio";
const noopSubscribe = () => () => {};
const readSearch = () => window.location.search;

function OrderBuilderInner({ config, initialKey }: { config: SiteConfig; initialKey: string | null }) {
  const { order, contact } = config;
  const [state, setState] = useState<OrderState>(() =>
    initialKey ? { ...emptyOrderState(), quantities: { [initialKey]: 1 } } : emptyOrderState(),
  );
  const [editing, setEditing] = useState(false);
  const [submitted, setSubmitted] = useState(false);
  const [status, setStatus] = useState<Status>(null);
  const [target, setTarget] = useState<string>("");
  const [sumVisible, setSumVisible] = useState(false);
  const minute = useSyncExternalStore(subscribeMinute, minuteNow, serverNow);
  const refs = useRef<Partial<Record<OrderField, HTMLElement | null>>>({});
  const previewRef = useRef<HTMLPreElement>(null);
  const statusRef = useRef<HTMLParagraphElement>(null);
  const sumRef = useRef<HTMLDivElement>(null);
  const barRef = useRef<HTMLDivElement>(null);

  /** Controle focado (teclado) que ficaria sob a barra fixa: rola a página para ele ficar acima da barra. */
  function keepClearOfBar(target: EventTarget) {
    if (!(target instanceof HTMLElement)) return;
    requestAnimationFrame(() => {
      const bar = barRef.current;
      if (!bar || getComputedStyle(bar).display === "none") return;
      const b = bar.getBoundingClientRect();
      const t = target.getBoundingClientRect();
      if (t.bottom > b.top - 8 && t.top < b.bottom) {
        window.scrollBy({ top: t.bottom - b.top + 16, behavior: prefersReducedMotion() ? "auto" : "smooth" });
      }
    });
  }

  const sections = menuSections(config);
  const now = minute > 0 ? new Date(minute * 60_000) : null;
  // Horário que deixou de estar disponível (relógio avançou) não vale mais: select, prévia e validação o tratam como vazio.
  const eff = now ? normalizeOrderState(config, state, now) : state;
  const message = buildOrderMessage(config, eff);
  const totals = orderTotals(config, eff);
  const errors: OrderErrors = submitted && now ? validateOrder(config, eff, now) : {};
  const minDate = now ? minOrderDate(config, now) : undefined;
  const e164 = contact.whatsappE164;
  const waHref = e164 ? whatsappLink(e164, message) : null;
  const tooLong = waHref ? waLinkTooLong(waHref) : false;
  const waOn = !!waHref && !tooLong;

  // Resumo curto para leitores de tela: anunciado só depois de ~800 ms sem mudanças, nunca a mensagem inteira.
  const summary =
    totals.units === 0
      ? "Escolha os sabores."
      : `${pluralUnits(config, totals.units)}${totals.totalCents !== null ? `, total estimado ${formatPrice(totals.totalCents).split(String.fromCharCode(160)).join(" ")}` : ""}.`;
  const [announced, setAnnounced] = useState(summary);
  useEffect(() => {
    const id = setTimeout(() => setAnnounced(summary), 800);
    return () => clearTimeout(id);
  }, [summary]);

  // A barra fixa do mobile some quando o resumo já está na tela.
  useEffect(() => {
    const el = sumRef.current;
    if (!el || typeof IntersectionObserver === "undefined") return;
    const io = new IntersectionObserver(([entry]) => setSumVisible(!!entry?.isIntersecting));
    io.observe(el);
    return () => io.disconnect();
  }, []);

  const set = (patch: Partial<OrderState>) => {
    setState((s) => ({ ...s, ...patch }));
    setStatus(null);
  };
  const setQty = (key: string, qty: number) =>
    set({ quantities: { ...state.quantities, [key]: clampQuantity(qty) } });

  /** Mostra o resultado de uma ação e traz o status para a tela (o botão pode estar rente à borda). */
  function announce(next: Status) {
    setStatus(next);
    requestAnimationFrame(() =>
      statusRef.current?.scrollIntoView({ block: "nearest", behavior: prefersReducedMotion() ? "auto" : "smooth" }),
    );
  }

  /** Valida no momento da ação; mostra erros, leva o foco ao primeiro e devolve se está tudo certo. */
  function check(): boolean {
    const at = new Date();
    const found = validateOrder(config, normalizeOrderState(config, state, at), at);
    const first = firstErrorField(found);
    setSubmitted(true);
    if (first) {
      setStatus(null);
      refs.current[first]?.focus();
      return false;
    }
    return true;
  }

  function selectPreview(): boolean {
    const el = previewRef.current;
    const sel = window.getSelection();
    if (!el || !sel) return false;
    const range = document.createRange();
    range.selectNodeContents(el);
    sel.removeAllRanges();
    sel.addRange(range);
    return true;
  }

  async function copy() {
    if (!check()) return;
    const ok: Status = { kind: "ok", text: "Mensagem copiada. Cole no WhatsApp." };
    try {
      // Sem foco na aba, a Clipboard API pode ficar pendente: após 1,5 s cai para a cópia por seleção.
      await Promise.race([
        navigator.clipboard.writeText(message),
        new Promise<never>((_, reject) => setTimeout(() => reject(new Error("timeout")), 1500)),
      ]);
      announce(ok);
      return;
    } catch {
      // Sem permissão ou sem API (http, navegador antigo): tenta copiar a seleção.
    }
    selectPreview();
    let copied = false;
    try {
      copied = document.execCommand("copy");
    } catch {
      copied = false;
    }
    announce(copied ? ok : { kind: "error", text: "Não foi possível copiar. Selecione o texto e copie." });
  }

  function onWhatsApp(e: MouseEvent<HTMLAnchorElement>) {
    if (!check()) {
      e.preventDefault();
      return;
    }
    announce({ kind: "ok", text: "Abrindo o WhatsApp. Se não abrir, use Copiar mensagem." });
  }

  function goToItem(e: MouseEvent<HTMLAnchorElement>, key: string) {
    e.preventDefault();
    const row = document.getElementById(`item-${key}`);
    row?.scrollIntoView({ behavior: prefersReducedMotion() ? "auto" : "smooth", block: "center" });
    row?.querySelector<HTMLInputElement>("input")?.focus({ preventScroll: true });
  }

  function goToSummary(e: MouseEvent<HTMLAnchorElement>) {
    e.preventDefault();
    const h = document.getElementById("ob-sum-title");
    h?.scrollIntoView({ behavior: prefersReducedMotion() ? "auto" : "smooth", block: "start" });
    h?.focus({ preventScroll: true });
  }

  const err = (f: OrderField) => errors[f];
  const describe = (f: OrderField, extra?: string) =>
    [err(f) ? `err-${f}` : null, extra].filter(Boolean).join(" ") || undefined;
  const errEl = (f: OrderField) =>
    err(f) ? (
      <p className="ob-err" id={`err-${f}`}>
        {err(f)}
      </p>
    ) : null;

  // Horários do dia escolhido: para hoje (ou dentro da antecedência) os que já passaram saem da lista.
  const slots = availableTimeSlots(config, state.date, now);
  const noSlots = !!state.date && !!now && slots.length === 0;
  const needsAddress = addressRequired(config, eff);
  const flat = sections.flatMap((s) => s.products);
  const targetKey = target || flat[0]?.key || "";

  const copyBtn = (primary: boolean) => (
    <button type="button" className={`ob-btn${primary ? " ob-primary" : ""}`} onClick={copy}>
      Copiar mensagem
    </button>
  );
  const waBtn = waOn ? (
    <a
      className="ob-btn ob-primary"
      href={waHref!}
      target="_blank"
      rel="noopener noreferrer"
      onClick={onWhatsApp}
    >
      {order.whatsappLabel}
    </a>
  ) : (
    <button type="button" className="ob-btn is-off" aria-disabled="true" aria-describedby="ob-wa-note">
      {order.whatsappLabel}
      <small id="ob-wa-note">{tooLong ? WA_TOO_LONG_TEXT : config.hero.ctaDisabledNote}</small>
    </button>
  );

  return (
    <div className="ob" data-ready={now ? "true" : "false"}>
      {initialKey && (
        <p className="ob-pre" role="status">
          <span>{flatName(config, initialKey)} adicionado ao pedido (1 unidade).</span>{" "}
          <a href={`#item-${initialKey}`} onClick={(e) => goToItem(e, initialKey)}>
            Ver o sabor
          </a>
        </p>
      )}
      <form
        className="ob-form"
        noValidate
        onSubmit={(e) => e.preventDefault()}
        aria-label="Montar encomenda"
        // Com o teclado aberto (campo de texto em foco) a barra fixa sai da frente.
        onFocusCapture={(e) => {
          setEditing(isTextField(e.target));
          keepClearOfBar(e.target);
        }}
        onBlurCapture={() => setEditing(false)}
      >
        <fieldset className="ob-box">
          <legend>Para quando</legend>
          <div className="ob-row">
            <div className="ob-field">
              <label htmlFor="ob-date">Data</label>
              <input
                id="ob-date"
                type="date"
                ref={(el) => {
                  refs.current.date = el;
                }}
                value={state.date}
                min={minDate}
                onChange={(e: ChangeEvent<HTMLInputElement>) => {
                  const date = e.target.value;
                  const stillOk = availableTimeSlots(config, date, now).includes(state.time);
                  set({ date, time: stillOk ? state.time : "" });
                }}
                aria-invalid={err("date") ? true : undefined}
                aria-describedby={describe("date", order.minLeadHours > 0 ? "hint-date" : undefined)}
              />
              {order.minLeadHours > 0 && (
                <p className="ob-hint" id="hint-date">
                  Antecedência mínima: {order.minLeadHours} h.
                </p>
              )}
              {errEl("date")}
            </div>
            <div className="ob-field">
              <label htmlFor="ob-time">Horário</label>
              <select
                id="ob-time"
                ref={(el) => {
                  refs.current.time = el;
                }}
                value={eff.time}
                onChange={(e) => set({ time: e.target.value })}
                aria-invalid={err("time") ? true : undefined}
                aria-describedby={describe("time", noSlots ? "hint-time-none" : config.isDemo && order.timeSlots.length === 0 ? "hint-time-demo" : undefined)}
              >
                <option value="">Escolha o horário</option>
                {slots.map((t) => (
                  <option key={t} value={t}>
                    {t}
                  </option>
                ))}
              </select>
              {noSlots && (
                <p className="ob-hint" id="hint-time-none">
                  {now && state.date === toDateInput(now) ? NO_SLOTS_TODAY_TEXT : NO_SLOTS_DATE_TEXT}
                </p>
              )}
              {config.isDemo && order.timeSlots.length === 0 && (
                <p className="ob-hint" id="hint-time-demo">
                  Horários de exemplo, a confirmar com o horário real.
                </p>
              )}
              {errEl("time")}
            </div>
          </div>
        </fieldset>

        {order.fulfillmentOptions.length > 0 && (
          <fieldset className="ob-box" aria-describedby={describe("fulfillment")}>
            <legend>Retirada ou entrega</legend>
            <div className="ob-radios">
              {order.fulfillmentOptions.map((o, i) => (
                <label key={o.key} className="ob-radio">
                  <input
                    type="radio"
                    name="fulfillment"
                    value={o.key}
                    ref={(el) => {
                      if (i === 0) refs.current.fulfillment = el;
                    }}
                    aria-controls={needsAddress && o.requiresAddress ? "ob-address-block" : undefined}
                    checked={state.fulfillment === o.key}
                    onChange={() => set({ fulfillment: o.key })}
                  />
                  <span>{o.label}</span>
                </label>
              ))}
            </div>
            {errEl("fulfillment")}
            {/* Avisa leitores de tela que o campo apareceu; o foco não se move. */}
            <p className="visually-hidden" role="status">
              {needsAddress ? "Campo de endereço exibido." : ""}
            </p>
            {needsAddress && (
              <div className="ob-address" id="ob-address-block" data-testid="ob-address">
                <div className="ob-field">
                  <label htmlFor="ob-address">Endereço ou CEP</label>
                  <textarea
                    id="ob-address"
                    rows={2}
                    maxLength={MAX_ADDRESS}
                    autoComplete="street-address"
                    ref={(el) => {
                      refs.current.address = el;
                    }}
                    value={state.address}
                    onChange={(e) => set({ address: e.target.value })}
                    aria-invalid={err("address") ? true : undefined}
                    aria-describedby={describe("address", "hint-address")}
                  />
                  <p className="ob-hint" id="hint-address">
                    Ex.: Rua das Flores, 123, Centro ou <span className="nowrap">89010-000</span>
                  </p>
                  {errEl("address")}
                </div>
                <div className="ob-field">
                  <label htmlFor="ob-address-note">
                    Complemento / ponto de referência <span className="ob-opt">(opcional)</span>
                  </label>
                  <input
                    id="ob-address-note"
                    type="text"
                    maxLength={MAX_ADDRESS_NOTE}
                    autoComplete="address-line2"
                    ref={(el) => {
                      refs.current.addressNote = el;
                    }}
                    value={state.addressNote}
                    onChange={(e) => set({ addressNote: e.target.value })}
                    aria-invalid={err("addressNote") ? true : undefined}
                    aria-describedby={describe("addressNote")}
                  />
                  {errEl("addressNote")}
                </div>
                <p className="ob-hint">O endereço só vai na mensagem do WhatsApp; este site não guarda seus dados.</p>
              </div>
            )}
          </fieldset>
        )}

        <fieldset className="ob-box" aria-describedby={describe("items", "ob-total-note")}>
          <legend>Quantidade por sabor</legend>
          <p className="ob-hint" id="ob-total-note">
            Informe só os que quer. Os valores são estimados.
          </p>

          {config.boxSizes.length > 0 && flat.length > 0 && (
            <div className="ob-shortcuts" role="group" aria-label="Atalhos de caixa">
              <label htmlFor="ob-target">Somar caixa a:</label>
              <select id="ob-target" value={targetKey} onChange={(e) => setTarget(e.target.value)}>
                {flat.map((p) => (
                  <option key={p.key} value={p.key}>
                    {p.name}
                  </option>
                ))}
              </select>
              <div className="ob-chips" style={{ "--n": Math.min(config.boxSizes.length, 3) } as CSSProperties}>
                {config.boxSizes.map((b) => (
                  <button
                    key={b.key}
                    type="button"
                    onClick={() => setQty(targetKey, (state.quantities[targetKey] ?? 0) + b.count)}
                  >
                    <strong>+{b.count}</strong>
                    <small>{b.label}</small>
                  </button>
                ))}
              </div>
            </div>
          )}
          <div className="ob-cats">
            {sections.map(({ category, products }, ci) => (
              <div key={category.key} className="ob-cat" role="group" aria-label={category.name}>
                <h2>{category.name}</h2>
                <ul>
                  {products.map((p, pi) => {
                    const q = state.quantities[p.key] ?? 0;
                    return (
                      <li key={p.key} id={`item-${p.key}`} className="ob-item" data-picked={p.key === initialKey ? "true" : undefined}>
                        <div className="ob-name">
                          <span>{p.name}</span>
                          {p.priceCents !== null && (
                            <small>
                              {formatPrice(p.priceCents)} / {p.unitLabel}
                            </small>
                          )}
                        </div>
                        <div className="ob-step" role="group" aria-label={`Quantidade de ${p.name}`}>
                          <button
                            type="button"
                            aria-label={`Diminuir ${p.name}`}
                            aria-disabled={q <= 0}
                            onClick={() => q > 0 && setQty(p.key, q - 1)}
                          >
                            <span aria-hidden="true">−</span>
                          </button>
                          <input
                            type="text"
                            inputMode="numeric"
                            pattern="[0-9]*"
                            autoComplete="off"
                            maxLength={3}
                            aria-label={`Quantidade de ${p.name}`}
                            ref={(el) => {
                              if (ci === 0 && pi === 0) refs.current.items = el;
                            }}
                            value={String(q)}
                            onFocus={(e) => e.target.select()}
                            onChange={(e) => setQty(p.key, Number(e.target.value.replace(/\D/g, "")))}
                          />
                          <button
                            type="button"
                            aria-label={`Aumentar ${p.name}`}
                            aria-disabled={q >= MAX_QUANTITY}
                            onClick={() => q < MAX_QUANTITY && setQty(p.key, q + 1)}
                          >
                            <span aria-hidden="true">+</span>
                          </button>
                        </div>
                      </li>
                    );
                  })}
                </ul>
              </div>
            ))}
          </div>
          {errEl("items")}
        </fieldset>

        <fieldset className="ob-box">
          <legend>Seus dados</legend>
          <div className="ob-field">
            <label htmlFor="ob-name">
              Nome <span className="ob-opt">(opcional)</span>
            </label>
            <input
              id="ob-name"
              type="text"
              autoComplete="given-name"
              maxLength={MAX_NAME}
              ref={(el) => {
                refs.current.name = el;
              }}
              value={state.name}
              onChange={(e) => set({ name: e.target.value })}
              aria-describedby={describe("name")}
              aria-invalid={err("name") ? true : undefined}
            />
            {errEl("name")}
          </div>
          <div className="ob-field">
            <label htmlFor="ob-notes">
              Observações <span className="ob-opt">(opcional)</span>
            </label>
            <textarea
              id="ob-notes"
              rows={3}
              maxLength={MAX_NOTES}
              ref={(el) => {
                refs.current.notes = el;
              }}
              value={state.notes}
              onChange={(e) => set({ notes: e.target.value })}
              aria-describedby={describe("notes", "ob-notes-count")}
              aria-invalid={err("notes") ? true : undefined}
            />
            <p className="ob-hint" id="ob-notes-count">
              {state.notes.length}/{MAX_NOTES} caracteres
            </p>
            {errEl("notes")}
          </div>
        </fieldset>
      </form>

      <div className="ob-sum" ref={sumRef} role="region" aria-labelledby="ob-sum-title">
        <h2 id="ob-sum-title" tabIndex={-1}>
          Sua mensagem
        </h2>
        <p className="ob-totals">
          <strong>{totals.units === 0 ? "Escolha os sabores" : pluralUnits(config, totals.units)}</strong>
          {totals.totalCents !== null && (
            <>
              {" · "}
              <span>
                Total estimado: <strong>{formatPrice(totals.totalCents)}</strong>
              </span>
            </>
          )}
        </p>
        {/* Anúncio curto e atrasado para leitores de tela; a mensagem inteira não é uma região viva. */}
        <p className="visually-hidden" role="status" data-testid="ob-summary-status">
          {announced}
        </p>
        <pre ref={previewRef} className="ob-preview" tabIndex={0} role="region" aria-label="Pré-visualização da mensagem">
          {message}
        </pre>
        {totals.totalCents !== null && (
          <p className="ob-hint">
            Valor estimado, só para você ter uma ideia
            {config.isDemo ? " (preços de exemplo)" : ""}. O valor final é confirmado na conversa.
          </p>
        )}
        <div className="ob-actions">
          {waOn ? (
            <>
              {waBtn}
              {copyBtn(false)}
            </>
          ) : (
            <>
              {copyBtn(true)}
              {waBtn}
            </>
          )}
        </div>
        <p
          ref={statusRef}
          tabIndex={-1}
          role="status"
          className={`ob-status${status?.kind === "error" ? " is-error" : ""}`}
        >
          {status?.text}
        </p>
        <p className="ob-fixed">O pedido não reserva produtos: a disponibilidade é confirmada na conversa.</p>
        <p className="ob-fixed">
          Nada do que você preenche aqui é guardado ou enviado: a mensagem só existe neste aparelho até você copiar
          ou abrir o WhatsApp.
        </p>
      </div>

      <div className="ob-bar" ref={barRef} data-hidden={sumVisible || editing || totals.units === 0} data-testid="ob-bar">
        <p className="ob-bar-info">
          <strong>{pluralUnits(config, totals.units)}</strong>
          {totals.totalCents !== null && (
            <span>
              {formatPrice(totals.totalCents)} <small>est.</small>
            </span>
          )}
        </p>
        <a className="ob-btn" href="#ob-sum-title" onClick={goToSummary}>
          Ver mensagem
        </a>
      </div>
    </div>
  );
}
