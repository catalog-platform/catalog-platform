import type { Product, SiteConfig } from "./schema";
import { formatPrice, menuSections } from "./format";
import {
  effectiveVariants,
  hasExplicitVariants,
  quantityNotice,
  isOrderable,
  lineKey,
  needsConsult,
  quantityIssue,
  variantPrice,
  type EffectiveVariant,
} from "./product-variants";

/**
 * Montador de pedido: funções puras, sem I/O. O pedido NUNCA é enviado a servidor; o navegador só o guarda em
 * sessionStorage (este aparelho, esta aba) para sobreviver a recarregar e a ir ao cardápio. O resultado é um texto
 * que a pessoa copia ou abre no WhatsApp. Não reserva estoque.
 */

export const MAX_QUANTITY = 999;
export const MAX_NOTES = 280;
/** A partir deste total de unidades o montador só avisa (sem regra de negócio): prazo e entrega se combinam na conversa. */
export const BIG_ORDER_UNITS = 500;
export const NOTES_CUT_TEXT = `Texto cortado em ${MAX_NOTES} caracteres`;
export const MAX_QTY_TEXT = `Máximo de ${MAX_QUANTITY} por sabor`;
export const BIG_ORDER_TEXT = "Pedido grande: combine prazo e entrega na conversa";
export const UNKNOWN_FLAVOR_TEXT = "Não encontramos esse sabor. Escolha abaixo.";
export const UNKNOWN_VARIANT_TEXT = "Não encontramos essa apresentação. Escolha abaixo.";
export const INCOMPLETE_LINK_TEXT = "Link incompleto: falta indicar o sabor. Escolha abaixo.";
export const MAX_NAME = 80;
export const MAX_ADDRESS = 200;
export const MAX_ADDRESS_NOTE = 120;
/** Mínimo de caracteres úteis (letras e números) de um endereço em texto livre, com ao menos 1 letra; CEP de 8 dígitos também vale. */
export const MIN_ADDRESS_CHARS = 6;

/** Marcadores aceitos em order.messageTemplate. */
export const MESSAGE_MARKERS = [
  "marca",
  "itens",
  "quando",
  "data",
  "hora",
  "entrega",
  "endereco",
  "complemento",
  "nome",
  "observacoes",
  "total",
];

export const DEFAULT_MESSAGE_TEMPLATE = [
  "Olá! Quero encomendar na {marca}:",
  "{itens}",
  "{quando}",
  "Como receber: {entrega}",
  "Endereço: {endereco}",
  "Complemento: {complemento}",
  "Nome: {nome}",
  "Obs.: {observacoes}",
  "Total estimado: {total}",
  "Pode confirmar a disponibilidade?",
].join("\n");

export interface OrderState {
  /** "YYYY-MM-DD" (valor do input date) ou "". */
  date: string;
  /** "HH:MM" ou "". */
  time: string;
  /** Chave de order.fulfillmentOptions ou "". */
  fulfillment: string;
  /** Endereço de entrega (texto livre ou CEP). Só entra na mensagem se a opção escolhida exigir endereço. */
  address: string;
  /** Complemento / ponto de referência (opcional). */
  addressNote: string;
  /** Quantidade por chave de linha (ver lineKey: produto, ou "produto~variante"). */
  quantities: Record<string, number>;
  name: string;
  notes: string;
}

export function emptyOrderState(): OrderState {
  return { date: "", time: "", fulfillment: "", address: "", addressNote: "", quantities: {}, name: "", notes: "" };
}

/** Nada preenchido (o estado vazio não é guardado). */
export function isEmptyOrder(state: OrderState): boolean {
  return (
    !state.date && !state.time && !state.fulfillment && !state.address && !state.addressNote && !state.name && !state.notes &&
    Object.values(state.quantities).every((q) => !q)
  );
}

/**
 * Versão do formato guardado na aba. v2: as chaves de `quantities` são chaves de LINHA (produto, ou "produto~variante").
 * Formatos de outra versão (v1 antigo ou futuro) são descartados com segurança (pedido volta vazio).
 */
export const ORDER_STATE_VERSION = 2;

/** Estado -> texto para o sessionStorage (só quantidades > 0). */
export function serializeOrderState(state: OrderState): string {
  const quantities = Object.fromEntries(Object.entries(state.quantities).filter(([, q]) => q > 0));
  return JSON.stringify({ v: ORDER_STATE_VERSION, ...state, quantities });
}

/**
 * Texto do sessionStorage -> estado válido para ESTA config, ou nulo. Aceita só campos conhecidos do tipo certo; descarta
 * produtos que não existem mais, opção de entrega desconhecida e, com `today` ("YYYY-MM-DD"), data que já passou.
 */
export function parseOrderState(config: SiteConfig, raw: string | null | undefined, today?: string): OrderState | null {
  if (!raw) return null;
  let data: unknown;
  try {
    data = JSON.parse(raw);
  } catch {
    return null;
  }
  if (!data || typeof data !== "object" || (data as { v?: unknown }).v !== ORDER_STATE_VERSION) return null;
  const d = data as Record<string, unknown>;
  const str = (v: unknown, max: number) => (typeof v === "string" ? v.slice(0, max) : "");
  const keys = new Set(allOrderLines(config).map((l) => l.key));
  const quantities: Record<string, number> = {};
  if (d.quantities && typeof d.quantities === "object") {
    for (const [k, v] of Object.entries(d.quantities as Record<string, unknown>)) {
      const q = typeof v === "number" ? clampQuantity(v) : 0;
      if (keys.has(k) && q > 0) quantities[k] = q;
    }
  }
  const fulfillment = str(d.fulfillment, 60);
  const date = str(d.date, 10);
  const keepDate = parseDateInput(date) && (!today || date >= today);
  const state: OrderState = {
    date: keepDate ? date : "",
    time: keepDate ? str(d.time, 5) : "",
    fulfillment: config.order.fulfillmentOptions.some((o) => o.key === fulfillment) ? fulfillment : "",
    address: str(d.address, MAX_ADDRESS),
    addressNote: str(d.addressNote, MAX_ADDRESS_NOTE),
    quantities,
    name: str(d.name, MAX_NAME),
    notes: str(d.notes, MAX_NOTES),
  };
  return isEmptyOrder(state) ? null : state;
}

const WEEKDAYS_SHORT = ["dom", "seg", "ter", "qua", "qui", "sex", "sáb"];
const WEEKDAYS_LONG = ["domingo", "segunda-feira", "terça-feira", "quarta-feira", "quinta-feira", "sexta-feira", "sábado"];
const TIME_RE = /^([01]\d|2[0-3]):[0-5]\d$/;

/** Interpreta "YYYY-MM-DD" como data de calendário local (sem fuso). Inválida = null. */
export function parseDateInput(value: string): { y: number; m: number; d: number; weekday: number } | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!m) return null;
  const [y, mo, d] = [Number(m[1]), Number(m[2]), Number(m[3])];
  // UTC só para validar o calendário e achar o dia da semana: não depende do fuso da máquina.
  const utc = new Date(Date.UTC(y, mo - 1, d));
  if (utc.getUTCFullYear() !== y || utc.getUTCMonth() !== mo - 1 || utc.getUTCDate() !== d) return null;
  return { y, m: mo, d, weekday: utc.getUTCDay() };
}

const pad = (n: number) => String(n).padStart(2, "0");

/** "2026-11-20" -> "sex, 20/11". */
export function formatOrderDate(value: string): string {
  const p = parseDateInput(value);
  return p ? `${WEEKDAYS_SHORT[p.weekday]}, ${pad(p.d)}/${pad(p.m)}` : "";
}

/** Data local no formato do input date. */
export function toDateInput(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** Data de (agora + antecedência mínima), no relógio local, sem olhar os horários. */
function leadDate(config: SiteConfig, now: Date): string {
  return toDateInput(new Date(now.getTime() + config.order.minLeadHours * 3_600_000));
}

/**
 * Primeira data aceita: a de (agora + antecedência); se nesse dia não sobra horário (noite, ou antecedência que
 * consome o dia), avança para o próximo dia em que há pelo menos um horário. Dias da semana bloqueados
 * (order.blockedWeekdays) também são pulados, para a data sugerida nunca cair num dia sem encomenda.
 */
export function minOrderDate(config: SiteConfig, now: Date): string {
  const first = leadDate(config, now);
  const p = parseDateInput(first);
  if (!p) return first;
  const blocked = config.order.blockedWeekdays;
  for (let i = 0; i < 14; i++) {
    const d = new Date(p.y, p.m - 1, p.d + i);
    if (blocked.includes(d.getDay())) continue;
    const day = toDateInput(d);
    if (availableTimeSlots(config, day, now).length > 0) return day;
  }
  return first;
}

/** A data ("YYYY-MM-DD") pode ser escolhida? Não pode cair num dia sem encomenda nem antes da primeira data aceita. */
export function isOrderDateSelectable(config: SiteConfig, date: string, now: Date): boolean {
  const p = parseDateInput(date);
  if (!p || config.order.blockedWeekdays.includes(p.weekday)) return false;
  return date >= minOrderDate(config, now);
}

/**
 * Produtos do montador: publicados, em categorias ativas, na ordem do cardápio, sem repetir. Fora: vagas de sabor
 * pendente e produtos sem nenhuma variante que possa ser pedida.
 */
export function orderableProducts(config: SiteConfig): Product[] {
  const seen = new Set<string>();
  const out: Product[] = [];
  for (const s of menuSections(config)) {
    for (const p of s.products) {
      if (!seen.has(p.key) && effectiveVariants(p).some((v) => isOrderable(p, v))) {
        seen.add(p.key);
        out.push(p);
      }
    }
  }
  return out;
}

export function clampQuantity(n: number): number {
  if (!Number.isFinite(n)) return 0;
  return Math.min(MAX_QUANTITY, Math.max(0, Math.trunc(n)));
}

/** Uma linha do montador: (produto, variante). */
export interface OrderLine {
  product: Product;
  variant: EffectiveVariant;
  /** Chave da linha em OrderState.quantities (ver lineKey). */
  key: string;
  quantity: number;
}

/** Todas as linhas pedíveis (produto x variante), na ordem do cardápio, com quantidade 0. */
export function allOrderLines(config: SiteConfig): OrderLine[] {
  return orderableProducts(config).flatMap((product) =>
    effectiveVariants(product)
      .filter((variant) => isOrderable(product, variant))
      .map((variant) => ({ product, variant, key: lineKey(product, variant), quantity: 0 })),
  );
}

/** Itens com quantidade > 0, só de produtos/variantes que ainda podem ser pedidos. */
export function orderLines(config: SiteConfig, state: OrderState): OrderLine[] {
  return allOrderLines(config)
    .map((l) => ({ ...l, quantity: clampQuantity(state.quantities[l.key] ?? 0) }))
    .filter((l) => l.quantity > 0);
}

export interface OrderTotals {
  units: number;
  /** Soma estimada em centavos; nulo se não há itens ou algum item escolhido não tem preço (ou regra em aberto). */
  totalCents: number | null;
  /** true = a soma usa valores de exemplo (demonstração): não vai para a mensagem. */
  example: boolean;
  /** Há item escolhido que precisa de consulta pelo WhatsApp (preço pendente ou regra de caixa em aberto). */
  needsConsult: boolean;
  /** Soma só dos itens COM preço, quando há também item sem preço (pedido misto); nunca é um total completo. */
  partialCents: number | null;
  /** Quantas linhas escolhidas não têm preço (ex.: Doces a confirmar). */
  unpricedCount: number;
  /** Nomes das categorias dos itens sem preço, sem repetição. */
  unpricedCategories: string[];
}

function unpricedInfo(config: SiteConfig, unpriced: OrderLine[]): string[] {
  const names: string[] = [];
  for (const l of unpriced) {
    const cat = config.categories.find((c) => l.product.categoryKeys.includes(c.key));
    const name = cat?.name ?? l.product.name;
    if (!names.includes(name)) names.push(name);
  }
  return names;
}

/** "Os Doces" / "As Tortas doces": artigo pela terminação da primeira palavra (empadas, tortas -> "As"). */
function withArticle(name: string): string {
  return `${/as$/i.test(name.split(/\s+/)[0] ?? "") ? "As" : "Os"} ${name}`;
}

/**
 * Frase do resumo quando há item sem preço: pedido só com itens sem preço, ou misto ("Itens com preço: R$ 60,00 · Doces:
 * preço a confirmar"). Nunca parece um total completo. Nulo quando todos os itens têm preço (ou o pedido é vazio).
 */
export function unpricedNote(t: Pick<OrderTotals, "partialCents" | "unpricedCount" | "unpricedCategories">, owner = "a Lena"): string | null {
  if (t.unpricedCount === 0) return null;
  const cats = t.unpricedCategories.join(" e ");
  if (t.partialCents === null) return `${withArticle(cats)} ainda estão sem preço; ${owner} informa o valor na conversa.`;
  return `Itens com preço: ${formatPrice(t.partialCents).replace(/ /g, " ")} · ${cats}: preço a confirmar.`;
}

export function orderTotals(config: SiteConfig, state: OrderState): OrderTotals {
  const showExample = config.sections.menu.showExamplePrices;
  const lines = orderLines(config, state);
  const units = lines.reduce((n, l) => n + l.quantity, 0);
  const consult = lines.some((l) => needsConsult(l.variant, showExample));
  const unpriced = lines.filter((l) => variantPrice(l.variant, showExample) === null);
  const unpricedCategories = unpricedInfo(config, unpriced);
  if (lines.length === 0 || consult) {
    const priced = lines.filter((l) => variantPrice(l.variant, showExample) !== null);
    const partialCents =
      unpriced.length > 0 && priced.length > 0 ? priced.reduce((n, l) => n + l.quantity * variantPrice(l.variant, showExample)!.cents, 0) : null;
    return { units, totalCents: null, example: false, needsConsult: consult, partialCents, unpricedCount: unpriced.length, unpricedCategories };
  }
  const prices = lines.map((l) => variantPrice(l.variant, showExample)!);
  return {
    units,
    totalCents: lines.reduce((n, l, i) => n + l.quantity * prices[i]!.cents, 0),
    example: prices.some((p) => p.example),
    needsConsult: false,
    partialCents: null,
    unpricedCount: 0,
    unpricedCategories: [],
  };
}

/** Nome do produto no pedido: orderName (ex.: "Empada de Frango Cremoso") ou o nome do cardápio. */
export function orderName(product: Product): string {
  return product.orderName ?? product.name;
}

/**
 * Nome da linha na mensagem e nas listas: "Empada de Frango Cremoso (Individual)", "Frango (Coquetel, caixa fechada)".
 * Variante implícita, ou única entre as publicadas (ex.: quiche só Grande), leva só o nome; a restrição de caixa fechada acompanha.
 */
export function lineName(line: Pick<OrderLine, "product" | "variant">): string {
  const { product, variant } = line;
  if (variant.implicit || !variant.descriptor) return orderName(product);
  const only = hasExplicitVariants(product) && effectiveVariants(product).length === 1 && !variant.boxOnly;
  if (only) return orderName(product);
  // A restrição que a cliente informou viaja junto: caixa fechada só onde foi dito; mínimo/"acima de" só onde existe.
  const rule = variant.minQuantity !== null ? `, ${variant.minExclusive ? "acima de" : "mínimo de"} ${variant.minQuantity} unidades` : "";
  return `${orderName(product)} (${variant.descriptor}${variant.boxOnly ? ", caixa fechada" : ""}${rule})`;
}

/** Aviso não bloqueante da linha (ex.: Coquetel abaixo do "acima de 50"), ou nulo. */
export function lineNotice(line: OrderLine, owner = "a Lena"): string | null {
  return quantityNotice(line.variant, line.quantity, owner);
}

/** Problema de quantidade da linha (mínimo, caixa fechada, múltiplo), em pt-BR, ou nulo. */
export function lineIssue(line: OrderLine): string | null {
  const issue = quantityIssue(line.variant, line.quantity);
  return issue && !line.variant.implicit ? `${orderName(line.product)}, ${issue}` : issue;
}

/** "1 empada" / "12 empadas". */
export function pluralUnits(config: SiteConfig, n: number): string {
  const { singular, plural } = config.order.unitNoun;
  return `${n} ${n === 1 ? singular : plural}`;
}

/** Substitui marcadores. Linha cujos marcadores ficaram todos vazios é descartada. */
function fillTemplate(template: string, values: Record<string, string>): string {
  const out: string[] = [];
  for (const line of template.split("\n")) {
    const markers = line.match(/\{[a-z]+\}/g) ?? [];
    if (markers.length > 0 && markers.every((m) => !(values[m.slice(1, -1)] ?? "").trim())) continue;
    out.push(line.replace(/\{([a-z]+)\}/g, (_, k: string) => values[k] ?? ""));
  }
  return out.join("\n");
}

/** Texto do pedido em pt-BR. Pura: mesma entrada, mesma saída. */
export function buildOrderMessage(config: SiteConfig, rawState: OrderState, now?: Date): string {
  // Com "agora", um horário que já não está disponível não entra na mensagem.
  const state = now ? normalizeOrderState(config, rawState, now) : rawState;
  const lines = orderLines(config, state);
  const { totalCents, example } = orderTotals(config, state);
  const date = formatOrderDate(state.date);
  const time = TIME_RE.test(state.time) ? state.time : "";
  const fulfillment = config.order.fulfillmentOptions.find((o) => o.key === state.fulfillment);
  const quando = date && time ? `Para o dia ${date} às ${time}` : date ? `Para o dia ${date}` : time ? `Para as ${time}` : "";
  const values: Record<string, string> = {
    marca: config.identity.displayName,
    // Item sem preço vai marcado: a cliente vê que o valor ainda será informado (decisão provisória, a confirmar com a Lena).
    itens: lines.map((l) => `${l.quantity} × ${lineName(l)}${variantPrice(l.variant, config.sections.menu.showExamplePrices) === null ? " (preço a confirmar)" : ""}`).join("\n"),
    quando,
    data: date,
    hora: time,
    entrega: fulfillment ? (fulfillment.messageLabel ?? fulfillment.label) : "",
    // Endereço só vai na mensagem quando a opção escolhida é de entrega (o texto digitado fica no estado, mas não sai).
    endereco: fulfillment?.requiresAddress ? formatAddress(state.address) : "",
    complemento: fulfillment?.requiresAddress ? state.addressNote.trim().replace(/\s+/g, " ") : "",
    nome: state.name.trim().replace(/\s+/g, " "),
    observacoes: state.notes.trim().replace(/\s*\n\s*/g, " "),
    // Valor de exemplo (demonstração) nunca vai para a mensagem enviada à cliente.
    total: totalCents === null || example ? "" : formatPrice(totalCents).replace(/ /g, " "),
  };
  return fillTemplate(config.order.messageTemplate ?? DEFAULT_MESSAGE_TEMPLATE, values);
}

/** Acima disso o link wa.me pode ser cortado pelo WhatsApp/navegador: orientamos a copiar a mensagem. */
export const WA_LINK_MAX = 1800;
export const WA_TOO_LONG_TEXT = "Pedido muito grande, use Copiar mensagem.";

export function waLinkTooLong(href: string): boolean {
  return href.length > WA_LINK_MAX;
}

const toMinutes = (hhmm: string) => Number(hhmm.slice(0, 2)) * 60 + Number(hhmm.slice(3, 5));
const toHHMM = (min: number) => `${pad(Math.floor(min / 60))}:${pad(min % 60)}`;

/** Horários oferecidos: order.timeSlots, se houver; senão, de timeRange.start a end (inclusive) a cada timeStepMinutes. */
export function timeSlotsFor(config: SiteConfig): string[] {
  const { timeSlots, timeRange, timeStepMinutes } = config.order;
  if (timeSlots.length > 0) return [...timeSlots];
  const out: string[] = [];
  for (let m = toMinutes(timeRange.start); m <= toMinutes(timeRange.end); m += timeStepMinutes) out.push(toHHMM(m));
  return out;
}

/** Instante local (relógio do navegador, sem fuso) de uma data "YYYY-MM-DD" e um horário "HH:MM". */
function localInstant(date: string, time: string): Date | null {
  const p = parseDateInput(date);
  if (!p || !TIME_RE.test(time)) return null;
  return new Date(p.y, p.m - 1, p.d, Number(time.slice(0, 2)), Number(time.slice(3, 5)));
}

/** Horários da data que ainda cumprem "agora + antecedência". Sem data válida, todos (nada a comparar). */
export function availableTimeSlots(config: SiteConfig, date: string, now: Date | null): string[] {
  const all = timeSlotsFor(config);
  if (!now) return all;
  const limit = now.getTime() + config.order.minLeadHours * 3_600_000;
  return all.filter((t) => {
    const when = localInstant(date, t);
    return !when || when.getTime() >= limit;
  });
}

/** Se o horário escolhido deixou de estar disponível (o relógio avançou, a data mudou), ele volta a vazio. */
export function normalizeOrderState(config: SiteConfig, state: OrderState, now: Date): OrderState {
  return availableTimeSlots(config, state.date, now).includes(state.time) ? state : { ...state, time: "" };
}

export const NO_SLOTS_TODAY_TEXT = "Sem horários disponíveis hoje, escolha outra data.";
/** Data futura sem horário por causa da antecedência mínima. */
export const NO_SLOTS_DATE_TEXT = "Sem horários disponíveis nesta data, escolha outra data.";

/** "89010-000", "89010000" ou "89 010.000" (só dígitos e separadores) -> "89010-000"; senão null. */
export function parseCep(text: string): string | null {
  if (!/^[\d\s.-]+$/.test(text)) return null;
  const digits = text.replace(/\D/g, "");
  return digits.length === 8 ? `${digits.slice(0, 5)}-${digits.slice(5)}` : null;
}

/** Endereço pronto para a mensagem: CEP vira "CEP 89010-000"; texto livre tem espaços e quebras unificados. */
export function formatAddress(text: string): string {
  const cep = parseCep(text.trim());
  if (cep) return `CEP ${cep}`;
  return text
    .trim()
    .replace(/\s*\n\s*/g, ", ")
    .replace(/\s+/g, " ");
}

/** A opção de retirada/entrega escolhida, se existir. */
export function selectedFulfillment(config: SiteConfig, state: OrderState) {
  return config.order.fulfillmentOptions.find((o) => o.key === state.fulfillment);
}

export function addressRequired(config: SiteConfig, state: OrderState): boolean {
  return selectedFulfillment(config, state)?.requiresAddress === true;
}

export type OrderField = "date" | "time" | "fulfillment" | "address" | "addressNote" | "items" | "name" | "notes";
export type OrderErrors = Partial<Record<OrderField, string>>;

/** Nome do campo na frase "Faltam: ...". "sabores" é o padrão; `fieldLabel` usa o substantivo do tenant. */
export const FIELD_LABEL: Record<OrderField, string> = {
  date: "data",
  time: "horário",
  fulfillment: "retirada ou entrega",
  address: "endereço",
  addressNote: "complemento",
  items: "sabores",
  name: "nome",
  notes: "observações",
};

/** Ordem em que os campos aparecem na página: o foco vai ao primeiro com erro. */
export const FIELD_ORDER: OrderField[] = ["date", "time", "fulfillment", "address", "addressNote", "items", "name", "notes"];

export function fieldLabel(config: SiteConfig, field: OrderField): string {
  if (field === "fulfillment") return config.labels.fulfillmentLabel;
  return field === "items" ? config.labels.itemPlural : FIELD_LABEL[field];
}

export function firstErrorField(errors: OrderErrors): OrderField | null {
  return FIELD_ORDER.find((f) => errors[f]) ?? null;
}

/** Validação em pt-BR. `now` vem de fora para a função continuar pura e testável. */
export function validateOrder(config: SiteConfig, state: OrderState, now: Date): OrderErrors {
  const errors: OrderErrors = {};
  const { minLeadHours, blockedWeekdays, fulfillmentOptions, unitNoun } = config.order;

  const date = parseDateInput(state.date);
  const scheduled = config.order.scheduling === "required";
  if (!scheduled) {
    // Sem data e horário no montador: nada a validar aqui.
  } else if (!state.date) errors.date = "Escolha a data.";
  else if (!date) errors.date = "Essa data não existe. Escolha outra.";
  else if (blockedWeekdays.includes(date.weekday)) {
    // Antes da antecedência: num dia sem encomenda a orientação certa é "escolha outro dia", não "espere mais horas".
    errors.date = `Não aceitamos encomendas para ${WEEKDAYS_LONG[date.weekday]}. Escolha outro dia.`;
  } else if (state.date < minOrderDate(config, now)) {
    const min = formatOrderDate(minOrderDate(config, now));
    errors.date =
      minLeadHours > 0
        ? `Precisamos de ao menos ${minLeadHours} h de antecedência. Escolha a partir de ${min}.`
        : state.date < leadDate(config, now)
          ? `Essa data já passou. Escolha a partir de ${min}.`
          : `Sem horários disponíveis nessa data. Escolha a partir de ${min}.`;
  }

  if (scheduled) {
    const noSlotsForDate = !!state.date && !!date && availableTimeSlots(config, state.date, now).length === 0;
    if (noSlotsForDate && !errors.date) errors.date = NO_SLOTS_DATE_TEXT;
    // Sem horário nenhum nessa data a orientação é a da data ("Sem horários disponíveis..."): não pede também o horário.
    if (!state.time) {
      if (!noSlotsForDate) errors.time = "Escolha o horário.";
    }
    else if (!timeSlotsFor(config).includes(state.time)) errors.time = "Escolha um dos horários da lista.";
    else if (date && !errors.date) {
      const when = localInstant(state.date, state.time);
      if (when && when.getTime() < now.getTime() + minLeadHours * 3_600_000) {
        errors.time =
          minLeadHours > 0
            ? `Escolha um horário com ao menos ${minLeadHours} h de antecedência.`
            : "Esse horário já passou. Escolha outro horário.";
      }
    }
  }

  if (fulfillmentOptions.length > 0 && !fulfillmentOptions.some((o) => o.key === state.fulfillment)) {
    errors.fulfillment = `Escolha ${config.labels.fulfillmentLabel}.`;
  }

  if (addressRequired(config, state)) {
    const text = state.address.trim();
    const useful = (text.match(/[\p{L}\p{N}]/gu) ?? []).length;
    const letters = (text.match(/\p{L}/gu) ?? []).length;
    if (!text) errors.address = "Informe o endereço de entrega ou o CEP.";
    else if (text.length > MAX_ADDRESS) errors.address = `O endereço pode ter até ${MAX_ADDRESS} caracteres.`;
    else if (!parseCep(text) && (useful < MIN_ADDRESS_CHARS || letters < 1)) {
      errors.address = "Esse endereço está muito curto: informe rua e número ou o CEP.";
    }
    if (state.addressNote.length > MAX_ADDRESS_NOTE) {
      errors.addressNote = `O complemento pode ter até ${MAX_ADDRESS_NOTE} caracteres.`;
    }
  }

  if (orderLines(config, state).length === 0) {
    errors.items = `Escolha ao menos ${unitNoun.oneText ?? `1 ${unitNoun.singular}`}.`;
  } else {
    const issue = orderLines(config, state).map(lineIssue).find((t) => t !== null);
    if (issue) errors.items = issue;
  }

  if (state.name.length > MAX_NAME) errors.name = `O nome pode ter até ${MAX_NAME} caracteres.`;
  if (state.notes.length > MAX_NOTES) errors.notes = `As observações podem ter até ${MAX_NOTES} caracteres.`;
  return errors;
}
