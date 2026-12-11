"use client";

import { Fragment, useEffect, useRef, useState, useSyncExternalStore } from "react";
import type { CSSProperties, MouseEvent } from "react";
import type { SiteConfig } from "@/site-config/schema";
import { formatPhone, formatPrice, menuSections, orderMessageText, whatsappLink } from "@/site-config/format";
import {
  CONSULT_WHATSAPP_TEXT,
  needsConsult,
  variantPriceLine,
  variantPrice,
  nextQuantity,
  prevQuantity,
  variantDetails,
} from "@/site-config/product-variants";
import {
  BIG_ORDER_TEXT,
  BIG_ORDER_UNITS,
  fieldLabel,
  MAX_QTY_TEXT,
  NOTES_CUT_TEXT,
  UNKNOWN_VARIANT_TEXT,
  isEmptyOrder,
  parseOrderState,
  serializeOrderState,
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
  FIELD_ORDER,
  firstErrorField,
  orderTotals,
  unpricedNote,
  allOrderLines,
  lineIssue,
  lineNotice,
  lineName,
  toDateInput,
  pluralUnits,
  validateOrder,
  waLinkTooLong,
  type OrderErrors,
  type OrderField,
  type OrderState,
} from "@/site-config/order";
import { nb } from "./nobreak";
import { OrderDatePicker } from "./OrderDatePicker";
import "./order-builder.css";

const NEG_QTY_TEXT = "Use só números, sem sinal de menos. Para tirar o item, deixe 0.";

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
 * Montador de pedido. O estado vive neste componente e é guardado em sessionStorage (só neste aparelho e nesta aba,
 * nunca enviado a servidor) para sobreviver a recarregar e a uma ida ao cardápio. Não há estoque, reserva, carrinho
 * persistente em servidor nem pagamento. O resultado é um texto.
 */
export function OrderBuilder({ config }: { config: SiteConfig }) {
  // Lido uma vez por montagem, no cliente (sem Suspense, funciona no export estático): no servidor e na hidratação
  // vale "vazio" e, depois dela, a troca da chave remonta o montador já com o pedido guardado e/ou o ?sabor=.
  // Lido DEPOIS de montar: numa navegação do Next a página renderiza antes de a URL mudar, então ler no
  // render pegaria a URL anterior.
  // O subscribe roda ao montar (depois do commit): lê uma vez e avisa; o snapshot fica estável pela vida do componente.
  const bootRef = useRef<Boot | null>(null);
  const boot = useSyncExternalStore(
    (notify) => {
      bootRef.current ??= readBoot(config);
      notify();
      return () => {};
    },
    () => bootRef.current ?? SERVER_BOOT,
    () => SERVER_BOOT,
  );
  return <OrderBuilderInner key={boot.id} config={config} boot={boot} />;
}

interface Boot {
  id: string;
  saved: OrderState | null;
  /** Valor de ?sabor= (existente ou não); nulo se não veio. */
  flavor: string | null;
  flavorOk: boolean;
  /** Chave da linha (produto ou produto~variante) que ?sabor= e ?variante= apontam; nulo se não existe. */
  resolved: string | null;
  /** ?sabor= existe, mas ?variante= não: mensagem própria. */
  badVariant: boolean;
  /** ?sabor= de produto com várias apresentações e sem ?variante=: a pessoa escolhe (nada é somado). */
  needVariant: { key: string; names: string[] } | null;
  /** ?variante= sem ?sabor=. */
  incomplete: boolean;
  /** Veio algum parâmetro (?sabor= ou ?variante=). */
  hasParams: boolean;
  /** Quantidade da linha depois de somar o item vindo da URL (mínimo/passo da variante respeitados). */
  nextQty: number;
}
const SERVER_BOOT: Boot = { id: "s", saved: null, flavor: null, flavorOk: false, resolved: null, badVariant: false, needVariant: null, incomplete: false, hasParams: false, nextQty: 0 };
const storageKey = (config: SiteConfig) => `catalog-order:${config.tenantKey}`;
const appliedKey = (config: SiteConfig) => `catalog-applied:${config.tenantKey}`;
/** Chave da entrada atual do histórico (Navigation API): estável ao recarregar, ao voltar (Back) e ao trocar a URL com replaceState (o `id` muda a cada replaceState). Nulo sem suporte. */
function entryId(): string | null {
  try {
    return (window as unknown as { navigation?: { currentEntry?: { key?: string } } }).navigation?.currentEntry?.key ?? null;
  } catch {
    return null;
  }
}
function readApplied(config: SiteConfig): string[] {
  try {
    const raw = window.sessionStorage.getItem(appliedKey(config));
    const list: unknown = raw ? JSON.parse(raw) : [];
    return Array.isArray(list) ? list.filter((x): x is string => typeof x === "string") : [];
  } catch {
    return [];
  }
}
function markApplied(config: SiteConfig) {
  const id = entryId();
  if (!id) return;
  try {
    window.sessionStorage.setItem(appliedKey(config), JSON.stringify([...readApplied(config).filter((x) => x !== id), id].slice(-30)));
  } catch {
    // sem armazenamento: vale só a marca no estado do histórico
  }
}

function readStorage(config: SiteConfig): string | null {
  try {
    return window.sessionStorage.getItem(storageKey(config));
  } catch {
    return null; // bloqueado (modo privado, política do navegador): o montador funciona sem guardar
  }
}
function writeStorage(config: SiteConfig, state: OrderState) {
  try {
    if (isEmptyOrder(state)) window.sessionStorage.removeItem(storageKey(config));
    else window.sessionStorage.setItem(storageKey(config), serializeOrderState(state));
  } catch {
    // sem armazenamento: segue só em memória
  }
}
function readBoot(config: SiteConfig): Boot {
  const params = new URLSearchParams(window.location.search);
  // Esta entrada do histórico já somou o item da URL (marca gravada no estado do histórico): recarregar ou voltar
  // (Back) com ?sabor= ainda na barra de endereço não soma de novo.
  const id = entryId();
  const applied = (window.history.state as { catalogOrderApplied?: boolean } | null)?.catalogOrderApplied === true || (id !== null && readApplied(config).includes(id));
  const flavor = applied ? null : params.get("sabor");
  const variant = applied ? null : params.get("variante");
  const saved = parseOrderState(config, readStorage(config), toDateInput(new Date()));
  const candidates = allOrderLines(config).filter((l) => l.product.key === flavor);
  // Sem ?variante=, só soma sozinho se o produto tem uma apresentação só (nunca escolhe a primeira por conta própria).
  const line = candidates.find((l) => (variant ? l.variant.key === variant : candidates.length === 1));
  const needVariant = !variant && candidates.length > 1 ? { key: candidates[0]!.key, names: candidates.map((l) => l.variant.descriptor || l.variant.label) } : null;
  const resolved = line?.key ?? null;
  const nextQty = line ? clampQuantity(nextQuantity(line.variant, saved?.quantities[line.key] ?? 0)) : 0;
  return { id: "c", saved, flavor, flavorOk: !!line, resolved, badVariant: candidates.length > 0 && !line && !needVariant,
    needVariant,
    incomplete: flavor === null && variant !== null,
    hasParams: flavor !== null || variant !== null,
    nextQty,
  };
}
const flatName = (config: SiteConfig, key: string) => {
  const line = allOrderLines(config).find((l) => l.key === key);
  return line ? lineName(line) : "";
};
const isTextField = (t: EventTarget) =>
  t instanceof HTMLElement && /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName) && (t as HTMLInputElement).type !== "radio";

/** Estado inicial: o pedido guardado + 1 unidade do ?sabor= (se existir). */
function initialState(boot: Boot): OrderState {
  const base = boot.saved ?? emptyOrderState();
  if (!boot.flavorOk || !boot.resolved) return base;
  return { ...base, quantities: { ...base.quantities, [boot.resolved]: boot.nextQty } };
}

function OrderBuilderInner({ config, boot }: { config: SiteConfig; boot: Boot }) {
  const { order, contact } = config;
  const initialKey = boot.flavorOk ? boot.resolved : null;
  const persist = boot.id === "c"; // na hidratação (servidor) nada é gravado, para não apagar o pedido guardado
  const [state, setState] = useState<OrderState>(() => initialState(boot));
  const [restored] = useState(() => boot.saved !== null);
  const [confirmClear, setConfirmClear] = useState(false);
  const [qtyWarnKey, setQtyWarnKey] = useState<string | null>(null);
  const [negKey, setNegKey] = useState<string | null>(null);
  const [noticeOff, setNoticeOff] = useState(false);
  const [undo, setUndo] = useState<OrderState | null>(null);
  const [topShown, setTopShown] = useState(false);
  const [focusTick, setFocusTick] = useState(0);
  const [notesCut, setNotesCut] = useState(false);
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
  const clearBtnRef = useRef<HTMLButtonElement>(null);
  const keepBtnRef = useRef<HTMLButtonElement>(null);
  const undoBtnRef = useRef<HTMLButtonElement>(null);
  const errsumRef = useRef<HTMLDivElement>(null);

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
  const e164 = contact.whatsappE164;
  const waHref = e164 ? whatsappLink(e164, message) : null;
  const tooLong = waHref ? waLinkTooLong(waHref) : false;
  const waOn = !!waHref && !tooLong;
  // Pedido vazio ou incompleto: o link não tem href (nada de abrir o WhatsApp por clique do meio ou toque longo); o clique mostra o que falta.
  const pendingErrors = now ? validateOrder(config, eff, now) : null;
  const orderValid = !!pendingErrors && Object.keys(pendingErrors).length === 0;
  const pendingText = pendingErrors ? `Faltam: ${FIELD_ORDER.filter((f) => pendingErrors[f]).map((f) => fieldLabel(config, f)).join(", ")}.` : "Carregando o formulário.";

  // Resumo curto para leitores de tela: anunciado só depois de ~800 ms sem mudanças, nunca a mensagem inteira.
  const summary =
    totals.units === 0
      ? `Escolha os ${config.labels.itemPlural}.`
      : `${pluralUnits(config, totals.units)}${totals.totalCents !== null ? `, total estimado ${formatPrice(totals.totalCents).split(String.fromCharCode(160)).join(" ")}${totals.example ? " (valor de exemplo)" : ""}.` : totals.unpricedCount > 0 ? `. ${unpricedNote(totals, config.labels.ownerName)}` : totals.needsConsult ? `, valor ${CONSULT_WHATSAPP_TEXT}.` : "."}`;
  // Guarda o pedido neste aparelho/aba a cada mudança; ?sabor= sai da URL (recarregar não soma de novo).
  // Com ?sabor= na URL o pedido só é guardado JUNTO com a marca de "aplicado" (abaixo, numa mesma chamada): assim um
  // recarregamento nunca vê o item já guardado sem a marca (somaria de novo).
  const appliedRef = useRef(!boot.hasParams);
  const stateRef = useRef(state);
  useEffect(() => {
    stateRef.current = state;
    if (persist && appliedRef.current) writeStorage(config, state);
  }, [config, state, persist]);
  useEffect(() => {
    if (!persist) return;
    const params = new URLSearchParams(window.location.search);
    if (!params.has("sabor") && !params.has("variante")) return;
    // 1) Marca esta entrada do histórico como aplicada (id da entrada em sessionStorage + estado do histórico, sem mexer
    // na URL, então sem disputar com o roteador do Next): recarregar ou voltar (Back) enquanto ?sabor= ainda está na
    // barra não soma o item de novo. O id é o que o Next não reescreve; o estado do histórico cobre navegadores sem a API.
    // O Next reescreve o estado do histórico (HistoryUpdater) no mesmo efeito de montagem, depois do nosso: a marca
    // vai num timeout 0, quando esses efeitos já rodaram, e parte do estado ATUAL (com o que o Next acabou de gravar).
    const mark = boot.hasParams
      ? setTimeout(() => {
          window.history.replaceState({ ...(window.history.state as object | null), catalogOrderApplied: true }, "");
          appliedRef.current = true;
          markApplied(config);
          writeStorage(config, stateRef.current);
        }, 0)
      : undefined;
    params.delete("sabor");
    params.delete("variante");
    const qs = params.toString();
    const url = `${window.location.pathname}${qs ? `?${qs}` : ""}${window.location.hash}`;
    // 2) Limpa a URL um instante depois. O Next remenda history.replaceState: com a URL trocada no meio da navegação que
    // acabou de abrir /encomendar, ou o <title> some (estado nulo: 3 de 180 cargas) ou a limpeza é desfeita (estado
    // preservado: 10 de 180). Esperar a navegação assentar (400 ms) evitou as duas falhas (0 de 180); a marca do passo 1
    // é o que garante que, nesse intervalo, nada some de novo.
    const id = setTimeout(() => window.history.replaceState(null, "", url), 400);
    return () => {
      clearTimeout(id);
      clearTimeout(mark);
    };
  }, [persist, boot.hasParams, config]);
  // Aviso de ?sabor=/?variante=: traz o aviso para o meio da tela (pode nascer abaixo da dobra, atrás da barra).
  useEffect(() => {
    if (!topShown || noticeOff || !boot.hasParams) return;
    const id = setTimeout(() => {
      const el = document.querySelector(".ob-top .ob-pre");
      if (!el) return;
      const r = el.getBoundingClientRect();
      if (r.top >= 0 && r.bottom <= window.innerHeight) return; // já está à vista
      el.scrollIntoView({ block: "center", behavior: prefersReducedMotion() ? "auto" : "smooth" });
    }, 120);
    return () => clearTimeout(id);
  }, [topShown, noticeOff, boot.hasParams]);
  // ?sabor= de produto com várias apresentações: leva a pessoa às linhas do sabor (sem somar nada).
  useEffect(() => {
    if (!boot.needVariant) return;
    const id = setTimeout(() => {
      const row = document.getElementById(`item-${boot.needVariant!.key}`);
      row?.scrollIntoView({ behavior: prefersReducedMotion() ? "auto" : "smooth", block: "center" });
      row?.querySelector<HTMLInputElement>("input")?.focus({ preventScroll: true });
    }, 350);
    return () => clearTimeout(id);
  }, [boot.needVariant]);
  const [announced, setAnnounced] = useState(summary);
  const hasOwnNotice = qtyWarnKey !== null || notesCut || totals.units >= BIG_ORDER_UNITS;
  useEffect(() => {
    // Com aviso próprio na tela o resumo fica vazio (um anúncio só); sem ele, acompanha o pedido, nunca fica parado.
    const id = setTimeout(() => setAnnounced(hasOwnNotice ? "" : summary), 800);
    return () => clearTimeout(id);
  }, [summary, hasOwnNotice]);

  // A barra fixa do mobile some quando o resumo já está na tela.
  useEffect(() => {
    const el = sumRef.current;
    if (!el || typeof IntersectionObserver === "undefined") return;
    const io = new IntersectionObserver(([entry]) => setSumVisible(!!entry?.isIntersecting));
    io.observe(el);
    return () => io.disconnect();
  }, []);

  const set = (patch: Partial<OrderState>) => {
    setNoticeOff(true); // o aviso do ?sabor= vale só até a primeira mudança da pessoa
    setState((s) => ({ ...s, ...patch }));
    setStatus(null);
  };
  const setQty = (key: string, qty: number) => {
    setNegKey(null);
    setQtyWarnKey(qty > MAX_QUANTITY ? key : null);
    // O aviso de 999 fica na linha do sabor: traz a linha inteira para a tela (sem rolar à toa se já estiver à vista).
    if (qty > MAX_QUANTITY) {
      requestAnimationFrame(() =>
        document.getElementById(`item-${key}`)?.scrollIntoView({ block: "nearest", behavior: prefersReducedMotion() ? "auto" : "smooth" }),
      );
    }
    set({ quantities: { ...state.quantities, [key]: clampQuantity(qty) } });
  };
  function clearOrder() {
    const previous = state;
    setNoticeOff(true);
    setState(emptyOrderState());
    setSubmitted(false);
    setStatus(null);
    setConfirmClear(false);
    setQtyWarnKey(null);
    setNotesCut(false);
    setUndo(previous);
    setAnnounced(`Escolha os ${config.labels.itemPlural}.`); // um só anúncio: "Pedido limpo." (o resumo atrasado não repete)
    requestAnimationFrame(() => undoBtnRef.current?.focus());
  }
  function undoClear() {
    if (!undo) return;
    setState(undo);
    setUndo(null);
    setStatus({ kind: "ok", text: "Pedido de volta." });
    requestAnimationFrame(() => clearBtnRef.current?.focus());
  }
  function cancelClear() {
    setConfirmClear(false);
    requestAnimationFrame(() => clearBtnRef.current?.focus());
  }
  // O "Desfazer" fica por alguns segundos; se o foco estiver nele quando some, volta para o início do formulário.
  useEffect(() => {
    if (!undo) return;
    const id = setTimeout(() => {
      if (document.activeElement === undoBtnRef.current) (refs.current.date ?? refs.current.fulfillment ?? refs.current.items)?.focus({ preventScroll: true });
      setUndo(null);
    }, 10_000);
    return () => clearTimeout(id);
  }, [undo]);
  // Ao abrir a confirmação o foco vai para a opção segura ("Manter").
  useEffect(() => {
    if (confirmClear) keepBtnRef.current?.focus();
  }, [confirmClear]);
  // Avisos do topo (restaurado, ?sabor=): a região já existe vazia e o texto entra ~300 ms depois, para ser anunciado.
  useEffect(() => {
    const id = setTimeout(() => setTopShown(true), 300);
    return () => clearTimeout(id);
  }, []);
  // Erro ao enviar/copiar: o foco vai ao resumo "Faltam: ...", que fica junto dos botões, e ele é trazido para a tela.
  useEffect(() => {
    if (focusTick === 0) return;
    const el = errsumRef.current;
    if (!el) return;
    el.focus({ preventScroll: true });
    el.scrollIntoView({ block: "center", behavior: prefersReducedMotion() ? "auto" : "smooth" });
  }, [focusTick]);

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
      setFocusTick((t) => t + 1);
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

  const failed = FIELD_ORDER.filter((f) => errors[f]);
  const FIELD_ID: Record<OrderField, string> = {
    date: "ob-date",
    time: "ob-time",
    fulfillment: "ob-fulfillment",
    address: "ob-address",
    addressNote: "ob-address-note",
    items: "ob-items",
    name: "ob-name",
    notes: "ob-notes",
  };
  function goToField(e: MouseEvent<HTMLAnchorElement>, f: OrderField) {
    e.preventDefault();
    const el = refs.current[f];
    el?.scrollIntoView({ block: "center", behavior: prefersReducedMotion() ? "auto" : "smooth" });
    el?.focus({ preventScroll: true });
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
  const allLines = allOrderLines(config);
  // Atalhos de caixa só para itens com sentido de caixa (empada individual); o Coquetel já é caixa fechada.
  const flat = allLines.filter((l) => l.variant.implicit || l.variant.boxShortcuts).map((l) => ({ key: l.key, name: lineName(l) }));
  const targetKey = target || flat[0]?.key || "";
  const showExample = config.sections.menu.showExamplePrices;
  // Primeiro aviso de linha (bloqueante ou não): anunciado numa região só.
  const rowWarnings =
    (qtyWarnKey !== null ? MAX_QTY_TEXT : negKey !== null ? NEG_QTY_TEXT : "") ||
    (allLines
      .map((l) => ({ ...l, quantity: state.quantities[l.key] ?? 0 }))
      .filter((l) => l.quantity > 0)
      .map((l) => lineIssue(l) ?? lineNotice(l, config.labels.ownerName))
      .find((t) => !!t) ?? "");

  const copyBtn = (primary: boolean) => (
    <button type="button" className={`ob-btn${primary ? " ob-primary" : ""}`} onClick={copy}>
      Copiar mensagem
    </button>
  );
  const waBtn = waOn && !orderValid ? (
    // Pedido vazio ou incompleto: botão (não link sem destino); ao ativar, mostra o que falta.
    <>
      <button type="button" className="ob-btn ob-primary" aria-disabled="true" aria-describedby="ob-wa-need" onClick={() => void check()}>
        {order.whatsappLabel}
      </button>
      <span className="visually-hidden" id="ob-wa-need">
        {pendingText}
      </span>
    </>
  ) : waOn ? (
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
      <noscript>
        <p className="ob-noscript">
          O montador precisa de JavaScript.{" "}
          {e164 ? (
            <>
              Chame no WhatsApp:{" "}
              <a href={whatsappLink(e164, orderMessageText(config))}>{formatPhone(e164)}</a>.
            </>
          ) : (
            "Ative o JavaScript no navegador ou fale com a gente por outro canal."
          )}
        </p>
      </noscript>
      {/* Região viva sempre presente: o aviso entra depois e é anunciado. */}
      <div className="ob-top" role="status">
        {topShown && !noticeOff && boot.hasParams &&
          (initialKey ? (
            <p className="ob-pre">
              <span>
                Adicionamos {boot.nextQty - (boot.saved?.quantities[initialKey] ?? 0)} {flatName(config, initialKey)}. Pedido:{" "}
                {pluralUnits(config, orderTotals(config, initialState(boot)).units)}.{boot.saved ? " Pedido anterior mantido." : ""}
              </span>{" "}
              <a href={`#item-${initialKey}`} onClick={(e) => goToItem(e, initialKey)}>
                {config.labels.itemSingular === "sabor" ? "Ver o sabor" : "Ver o item"}
              </a>
            </p>
          ) : (
            boot.needVariant ? (
              <p className="ob-pre">
                <span>
                  Escolha a apresentação: {boot.needVariant.names.slice(0, -1).join(", ")} ou {boot.needVariant.names[boot.needVariant.names.length - 1]}.
                </span>{" "}
                <a href={`#item-${boot.needVariant.key}`} onClick={(e) => goToItem(e, boot.needVariant!.key)}>
                  Ver as apresentações
                </a>
              </p>
            ) : (
              <p className="ob-pre ob-pre-warn">
                {boot.incomplete ? config.labels.incompleteLinkText : boot.badVariant ? UNKNOWN_VARIANT_TEXT : config.labels.unknownItemText}
              </p>
            )
          ))}
        {topShown && !noticeOff && restored && !boot.hasParams && (
          <p className="ob-pre ob-restored">Seu pedido anterior foi restaurado (guardado só neste aparelho, nesta aba).</p>
        )}
      </div>
      <form
        className="ob-form"
        noValidate
        onSubmit={(e) => e.preventDefault()}
        aria-label={config.labels.builderAria}
        // Com o teclado aberto (campo de texto em foco) a barra fixa sai da frente.
        onFocusCapture={(e) => {
          setEditing(isTextField(e.target));
          keepClearOfBar(e.target);
        }}
        onBlurCapture={() => setEditing(false)}
      >
        {order.scheduling === "required" && (
          <fieldset className="ob-box">
            <legend>Para quando</legend>
            <div className="ob-row">
              <div className="ob-field">
                <label htmlFor="ob-date" id="ob-date-label">Data</label>
                <OrderDatePicker
                  id="ob-date"
                  triggerRef={(el) => {
                    refs.current.date = el;
                  }}
                  value={state.date}
                  config={config}
                  now={now}
                  onChange={(date) => {
                    const stillOk = availableTimeSlots(config, date, now).includes(state.time);
                    set({ date, time: stillOk ? state.time : "" });
                  }}
                  invalid={!!err("date")}
                  describedBy={describe("date", order.minLeadHours > 0 ? "hint-date" : undefined)}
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
                  <option value="">Escolha</option>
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
        )}

        {order.fulfillmentOptions.length > 0 && (
          <fieldset className="ob-box" id="ob-fulfillment" aria-describedby={describe("fulfillment")}>
            <legend>{config.labels.fulfillmentLabel.charAt(0).toUpperCase() + config.labels.fulfillmentLabel.slice(1)}</legend>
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
                <p className="ob-hint">
                  O endereço só vai na mensagem do WhatsApp. Fica só neste aparelho, nesta aba, até você fechar ou limpar o pedido.
                </p>
              </div>
            )}
          </fieldset>
        )}

        <fieldset className="ob-box" aria-describedby={describe("items", "ob-total-note")}>
          <legend>Quantidade por {config.labels.itemSingular}</legend>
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
              <p className="ob-target">
                Somando em: <strong>{flat.find((f) => f.key === targetKey)?.name}</strong>
              </p>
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
            {sections.map(({ category }, ci) => allLines.some((l) => l.product.categoryKeys.includes(category.key)) && (

              <div key={category.key} className="ob-cat" role="group" aria-label={category.name}>
                <h2>{category.name}</h2>
                {allLines.some((l) => l.product.categoryKeys.includes(category.key) && l.variant.restrictionOnCategory) && category.description && (
                  <p className="ob-cat-note">{nb(category.description)}</p>
                )}
                <ul>
                  {allLines.filter((l) => l.product.categoryKeys.includes(category.key)).map((line, pi) => {
                    const { product: p, variant: v } = line;
                    const k = line.key;
                    const label = lineName(line);
                    const q = state.quantities[k] ?? 0;
                    const issue = q > 0 ? lineIssue({ ...line, quantity: q }) : null;
                    const consult = needsConsult(v, showExample);
                    const notice = q > 0 ? lineNotice({ ...line, quantity: q }, config.labels.ownerName) : null;
                    const warnText = qtyWarnKey === k ? MAX_QTY_TEXT : negKey === k ? NEG_QTY_TEXT : (issue ?? notice ?? "");
                    const details = variantDetails(v, true); // restrição do Coquetel é dita no cabeçalho da seção
                    return (
                      <li key={k} id={`item-${k}`} className="ob-item" data-picked={k === initialKey ? "true" : undefined}>
                        <div className="ob-name">
                          <span>{p.name}</span>
                          {!v.implicit && <span className="ob-var">{v.label}</span>}
                          {!v.implicit && <span className="visually-hidden">, </span>}
                          {v.implicit ? (
                            v.priceCents !== null && (
                              <small>
                                {formatPrice(v.priceCents)} / {v.unitLabel}
                              </small>
                            )
                          ) : (
                            <>
                              <small>{variantPriceLine(v, { showExample })}</small>
                              {details.length > 0 && <span className="visually-hidden">, </span>}
                              {details.map((d, i) => (
                                <small key={i}>{d}</small>
                              ))}
                            </>
                          )}
                          {consult && variantPrice(v, showExample) === null && <small className="ob-consult">Preço a confirmar</small>}
                        </div>
                        <div className="ob-step">
                          <button
                            type="button"
                            aria-label={`Diminuir ${label}`}
                            aria-disabled={q <= 0}
                            onClick={() => q > 0 && setQty(k, prevQuantity(v, q))}
                          >
                            <span aria-hidden="true">−</span>
                          </button>
                          <input
                            type="text"
                            inputMode="numeric"
                            pattern="[0-9]*"
                            autoComplete="off"
                            aria-label={`Quantidade de ${label}`}
                            aria-invalid={issue || negKey === k ? true : undefined}
                            aria-describedby={warnText ? `warn-${k}` : undefined}
                            ref={(el) => {
                              if (ci === 0 && pi === 0) refs.current.items = el;
                            }}
                            value={String(q)}
                            onFocus={(e) => e.target.select()}
                            onChange={(e) => {
                              const raw = e.target.value;
                              // Sinal de menos: não vira positivo; fica 0 e a linha explica.
                              const negative = raw.trim().startsWith("-");
                              setQty(k, negative ? 0 : Number(raw.replace(/\D/g, "").slice(0, 9) || 0));
                              if (negative) setNegKey(k);
                            }}
                          />
                          <button
                            type="button"
                            aria-label={`Aumentar ${label}`}
                            aria-disabled={q >= MAX_QUANTITY}
                            onClick={() => q < MAX_QUANTITY && setQty(k, nextQuantity(v, q))}
                          >
                            <span aria-hidden="true">+</span>
                          </button>
                        </div>
                        {/* O aviso aparece na própria linha do sabor, perto do campo em foco. */}
                        <p className="ob-warn ob-row-warn" id={`warn-${k}`}>
                          {warnText}
                        </p>
                      </li>
                    );
                  })}
                </ul>
              </div>
            ))}
          </div>
          {allLines.length === 0 && <p className="ob-hint">Ainda não dá para encomendar por aqui. Fale com a gente pelo WhatsApp.</p>}
          {errEl("items")}
          {/* Uma região viva só para os avisos das linhas (em vez de uma por linha). */}
          <p className="visually-hidden" role="status">
            {rowWarnings}
          </p>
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
              ref={(el) => {
                refs.current.notes = el;
              }}
              value={state.notes}
              onChange={(e) => {
                // Texto colado acima do limite é cortado COM aviso (sem maxLength, o navegador cortaria em silêncio).
                const cut = e.target.value.length > MAX_NOTES;
                setNotesCut(cut);
                set({ notes: cut ? e.target.value.slice(0, MAX_NOTES) : e.target.value });
              }}
              aria-describedby={describe("notes", "ob-notes-count")}
              aria-invalid={err("notes") ? true : undefined}
            />
            <p className="ob-hint" id="ob-notes-count">
              {state.notes.length}/{MAX_NOTES} caracteres
            </p>
            <p className="ob-warn" role="status">
              {notesCut ? NOTES_CUT_TEXT : ""}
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
          <strong>{totals.units === 0 ? `Escolha os ${config.labels.itemPlural}` : pluralUnits(config, totals.units)}</strong>
          {totals.totalCents !== null && (
            <>
              {" · "}
              <span>
                {totals.example ? "Total de exemplo" : "Total estimado"}: <strong>{formatPrice(totals.totalCents)}</strong>
              </span>
            </>
          )}
          {totals.unpricedCount > 0 ? (
            <>
              {" · "}
              <span data-testid="ob-unpriced">{unpricedNote(totals, config.labels.ownerName)}</span>
            </>
          ) : (
            totals.needsConsult && (
              <>
                {" · "}
                <span>Valor: {CONSULT_WHATSAPP_TEXT}</span>
              </>
            )
          )}
        </p>
        <p className="ob-warn" role={qtyWarnKey !== null ? undefined : "status"}>
          {totals.units >= BIG_ORDER_UNITS ? BIG_ORDER_TEXT : ""}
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
            {totals.example ? " (valor de exemplo, não vai na mensagem)" : ""}. Sem desconto por quantidade. O valor final é confirmado na conversa.
          </p>
        )}
        {failed.length > 0 && (
          <div className="ob-errsum" role="alert" ref={errsumRef} tabIndex={-1}>
            <strong>Faltam:</strong>{" "}
            {failed.map((f, i) => (
              <Fragment key={f}>
                {i > 0 && <span className="sep">{i === failed.length - 1 ? " e " : ", "}</span>}
                {/* o ponto final fica dentro do último link: nunca cai sozinho numa linha */}
                <a href={`#${FIELD_ID[f]}`} onClick={(e) => goToField(e, f)}>
                  {fieldLabel(config, f)}
                  {i === failed.length - 1 && "."}
                </a>
              </Fragment>
            ))}
            {/* a data tem regras (dia sem encomenda, antecedência): o motivo aparece junto do resumo, não só no campo lá em cima */}
            {errors.date && <p className="ob-errsum-why">{errors.date}</p>}
          </div>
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
          Nada é enviado a servidor. O pedido fica só neste aparelho, nesta aba, até você fechar a aba ou limpar o pedido.
        </p>
        <div className="ob-undo">
          <p className="ob-undo-msg" role="status">
            {undo ? "Pedido limpo." : ""}
          </p>
          {undo && (
            <button type="button" ref={undoBtnRef} className="ob-btn ob-secondary" onClick={undoClear}>
              Desfazer
            </button>
          )}
        </div>
        {!isEmptyOrder(state) &&
          (confirmClear ? (
            <div
              className="ob-confirm"
              role="group"
              aria-label="Confirmar limpeza do pedido"
              onKeyDown={(e) => {
                if (e.key === "Escape") {
                  e.preventDefault();
                  cancelClear();
                }
              }}
            >
              <p>{totals.units > 0 ? `Limpar o pedido de ${pluralUnits(config, totals.units)}?` : "Limpar o pedido?"}</p>
              <button type="button" className="ob-btn ob-secondary" onClick={clearOrder}>
                Sim, limpar
              </button>
              <button type="button" ref={keepBtnRef} className="ob-btn" onClick={cancelClear}>
                Manter
              </button>
            </div>
          ) : (
            <button type="button" ref={clearBtnRef} className="ob-btn ob-secondary ob-clear" onClick={() => setConfirmClear(true)}>
              Limpar pedido
            </button>
          ))}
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
