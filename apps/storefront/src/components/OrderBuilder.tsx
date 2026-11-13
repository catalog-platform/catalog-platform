"use client";

import { useRef, useState, useSyncExternalStore } from "react";
import type { ChangeEvent, MouseEvent } from "react";
import type { SiteConfig } from "@/site-config/schema";
import { formatPrice, menuSections, whatsappLink } from "@/site-config/format";
import {
  MAX_NAME,
  MAX_NOTES,
  MAX_QUANTITY,
  buildOrderMessage,
  clampQuantity,
  emptyOrderState,
  firstErrorField,
  minOrderDate,
  orderTotals,
  pluralUnits,
  validateOrder,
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

/**
 * Montador de pedido. O estado vive só neste componente (navegador): nada é guardado nem enviado a
 * servidor, não há estoque, reserva, carrinho persistente nem pagamento. O resultado é um texto.
 */
export function OrderBuilder({ config }: { config: SiteConfig }) {
  const { order, contact } = config;
  const [state, setState] = useState<OrderState>(emptyOrderState);
  const [submitted, setSubmitted] = useState(false);
  const [status, setStatus] = useState<Status>(null);
  const [target, setTarget] = useState<string>("");
  const minute = useSyncExternalStore(subscribeMinute, minuteNow, serverNow);
  const refs = useRef<Partial<Record<OrderField, HTMLElement | null>>>({});
  const previewRef = useRef<HTMLPreElement>(null);

  const sections = menuSections(config);
  const message = buildOrderMessage(config, state);
  const totals = orderTotals(config, state);
  const now = minute > 0 ? new Date(minute * 60_000) : null;
  const errors: OrderErrors = submitted && now ? validateOrder(config, state, now) : {};
  const minDate = now ? minOrderDate(config, now) : undefined;
  const e164 = contact.whatsappE164;

  const set = (patch: Partial<OrderState>) => {
    setState((s) => ({ ...s, ...patch }));
    setStatus(null);
  };
  const setQty = (key: string, qty: number) =>
    set({ quantities: { ...state.quantities, [key]: clampQuantity(qty) } });

  /** Valida no momento da ação; mostra erros, leva o foco ao primeiro e devolve se está tudo certo. */
  function check(): boolean {
    const found = validateOrder(config, state, new Date());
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
    try {
      // Sem foco na aba, a Clipboard API pode ficar pendente: após 1,5 s cai para a cópia por seleção.
      await Promise.race([
        navigator.clipboard.writeText(message),
        new Promise<never>((_, reject) => setTimeout(() => reject(new Error("timeout")), 1500)),
      ]);
      setStatus({ kind: "ok", text: "Mensagem copiada. Cole no WhatsApp." });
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
    setStatus(
      copied
        ? { kind: "ok", text: "Mensagem copiada. Cole no WhatsApp." }
        : { kind: "error", text: "Não foi possível copiar. Selecione o texto e copie." },
    );
  }

  function onWhatsApp(e: MouseEvent<HTMLAnchorElement>) {
    if (!check()) e.preventDefault();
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

  const flat = sections.flatMap((s) => s.products);
  const targetKey = target || flat[0]?.key || "";

  return (
    <div className="ob">
      <form className="ob-form" noValidate onSubmit={(e) => e.preventDefault()} aria-label="Montar encomenda">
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
                onChange={(e: ChangeEvent<HTMLInputElement>) => set({ date: e.target.value })}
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
              {order.timeSlots.length > 0 ? (
                <select
                  id="ob-time"
                  ref={(el) => {
                    refs.current.time = el;
                  }}
                  value={state.time}
                  onChange={(e) => set({ time: e.target.value })}
                  aria-invalid={err("time") ? true : undefined}
                  aria-describedby={describe("time")}
                >
                  <option value="">Escolha</option>
                  {order.timeSlots.map((t) => (
                    <option key={t} value={t}>
                      {t}
                    </option>
                  ))}
                </select>
              ) : (
                <input
                  id="ob-time"
                  type="time"
                  ref={(el) => {
                    refs.current.time = el;
                  }}
                  value={state.time}
                  onChange={(e) => set({ time: e.target.value })}
                  aria-invalid={err("time") ? true : undefined}
                  aria-describedby={describe("time")}
                />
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
                    checked={state.fulfillment === o.key}
                    onChange={() => set({ fulfillment: o.key })}
                  />
                  <span>{o.label}</span>
                </label>
              ))}
            </div>
            {errEl("fulfillment")}
          </fieldset>
        )}

        <fieldset className="ob-box" aria-describedby={describe("items", "ob-total-note")}>
          <legend>Quantidade por sabor</legend>
          <p className="ob-hint" id="ob-total-note">
            Informe só os que quer. Os valores são estimados.
          </p>
          {config.boxSizes.length > 0 && flat.length > 0 && (
            <div className="ob-shortcuts" role="group" aria-label="Atalhos de caixa">
              <label htmlFor="ob-target">Somar ao sabor</label>
              <select id="ob-target" value={targetKey} onChange={(e) => setTarget(e.target.value)}>
                {flat.map((p) => (
                  <option key={p.key} value={p.key}>
                    {p.name}
                  </option>
                ))}
              </select>
              <div className="ob-chips">
                {config.boxSizes.map((b) => (
                  <button
                    key={b.key}
                    type="button"
                    onClick={() => setQty(targetKey, (state.quantities[targetKey] ?? 0) + b.count)}
                  >
                    + {b.label} ({b.count})
                  </button>
                ))}
              </div>
            </div>
          )}
          {sections.map(({ category, products }, ci) => (
            <div key={category.key} className="ob-cat" role="group" aria-label={category.name}>
              <h3>{category.name}</h3>
              <ul>
                {products.map((p, pi) => {
                  const q = state.quantities[p.key] ?? 0;
                  return (
                    <li key={p.key} className="ob-item">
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

      <div className="ob-sum" role="region" aria-labelledby="ob-sum-title">
        <h2 id="ob-sum-title">Sua mensagem</h2>
        <div aria-live="polite" aria-atomic="false" className="ob-live">
          <p className="ob-totals">
            <strong>{pluralUnits(config, totals.units)}</strong>
            {totals.totalCents !== null && (
              <>
                {" · "}
                <span>
                  Total estimado: <strong>{formatPrice(totals.totalCents)}</strong>
                </span>
              </>
            )}
          </p>
          <pre ref={previewRef} className="ob-preview" tabIndex={0} aria-label="Pré-visualização da mensagem">
            {message}
          </pre>
        </div>
        {totals.totalCents !== null && (
          <p className="ob-hint">
            Valor estimado, só para você ter uma ideia
            {config.isDemo ? " (preços de exemplo)" : ""}. O valor final é confirmado na conversa.
          </p>
        )}
        <div className="ob-actions">
          {e164 ? (
            <a
              className="ob-btn ob-primary"
              href={whatsappLink(e164, message)}
              target="_blank"
              rel="noopener noreferrer"
              onClick={onWhatsApp}
            >
              {order.whatsappLabel}
            </a>
          ) : (
            <button type="button" className="ob-btn ob-primary is-off" aria-disabled="true" aria-describedby="ob-wa-note">
              {order.whatsappLabel}
              <small id="ob-wa-note">{config.hero.ctaDisabledNote}</small>
            </button>
          )}
          <button type="button" className="ob-btn" onClick={copy}>
            Copiar mensagem
          </button>
        </div>
        <p className={`ob-status${status?.kind === "error" ? " is-error" : ""}`} role="status">
          {status?.text}
        </p>
        <p className="ob-fixed">O pedido não reserva produtos: a disponibilidade é confirmada na conversa.</p>
        <p className="ob-fixed">
          Nada do que você preenche aqui é guardado ou enviado: a mensagem só existe neste aparelho até você copiar
          ou abrir o WhatsApp.
        </p>
      </div>
    </div>
  );
}
