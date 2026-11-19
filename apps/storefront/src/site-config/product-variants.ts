import type { Product, ProductImage, ProductVariant } from "./schema";
import { formatPrice } from "./format";

/**
 * Variantes de produto: funções puras, sem I/O. Produto sem `variants` tem UMA variante implícita derivada de
 * priceCents/unitLabel, então configs antigas (schemaVersion 1) continuam válidas e se comportam como antes.
 * Nenhuma regra de categoria é fixa aqui: a regra comercial (ex.: "empadinha nunca grande") é dado da cliente.
 */

/** Chave da variante implícita (produto sem `variants`). */
export const IMPLICIT_VARIANT_KEY = "default";

export interface EffectiveVariant extends ProductVariant {
  /** true = variante implícita (o produto não declara `variants`). */
  implicit: boolean;
}

/** Texto do preço pendente. */
export const PRICE_PENDING_TEXT = "Consulte";
/** Rótulo obrigatório de qualquer valor de exemplo. */
export const EXAMPLE_PRICE_TEXT = "(valor de exemplo)";
export const CONSULT_WHATSAPP_TEXT = "consulte pelo WhatsApp";
export const BOX_ONLY_TEXT = "só em caixa fechada";
export const RULE_PENDING_TEXT = "quantidade mínima a confirmar";

/** Produto declara variantes próprias? */
export function hasExplicitVariants(product: Product): boolean {
  return product.variants.length > 0;
}

function implicitVariant(product: Product): EffectiveVariant {
  return {
    key: IMPLICIT_VARIANT_KEY,
    label: product.unitLabel,
    descriptor: "",
    weightLabel: null,
    measureLabel: null,
    priceCents: product.priceCents,
    examplePriceCents: null,
    unitLabel: product.unitLabel,
    saleMode: "unit",
    boxOnly: false,
    minQuantity: null,
    quantityStep: null,
    boxSizes: [],
    status: "PUBLISHED",
    availability: "available",
    note: null,
    implicit: true,
  };
}

/** Variantes visíveis do produto: as PUBLISHED, na ordem declarada; sem `variants`, a implícita. */
export function effectiveVariants(product: Product): EffectiveVariant[] {
  if (!hasExplicitVariants(product)) return [implicitVariant(product)];
  return product.variants.filter((v) => v.status === "PUBLISHED").map((v) => ({ ...v, implicit: false }));
}

/** Chave estável da linha do pedido: a do produto (variante implícita) ou "produto~variante". */
export function lineKey(product: Pick<Product, "key">, variant: Pick<EffectiveVariant, "key" | "implicit">): string {
  return variant.implicit ? product.key : `${product.key}~${variant.key}`;
}

export interface PriceInfo {
  cents: number;
  /** true = valor de exemplo (não vale como preço da cliente). */
  example: boolean;
}

/** Preço efetivo: o real; senão, o de exemplo SE `showExample`; senão nulo (pendente). */
export function variantPrice(variant: ProductVariant, showExample = false): PriceInfo | null {
  if (variant.priceCents !== null) return { cents: variant.priceCents, example: false };
  if (showExample && variant.examplePriceCents !== null) return { cents: variant.examplePriceCents, example: true };
  return null;
}

/** "R$ 8,00 (valor de exemplo)" / "R$ 8,00" / "Consulte". */
export function variantPriceText(variant: ProductVariant, opts: { showExample?: boolean; pending?: string } = {}): string {
  const p = variantPrice(variant, opts.showExample);
  if (!p) return opts.pending ?? PRICE_PENDING_TEXT;
  return p.example ? `${formatPrice(p.cents)} ${EXAMPLE_PRICE_TEXT}` : formatPrice(p.cents);
}

/** Faixa "a partir de": o menor preço quando há mais de um valor (ou algum pendente); o preço único; "Consulte" sem nenhum. */
export function priceFromText(product: Product, opts: { showExample?: boolean; pending?: string } = {}): string {
  const variants = effectiveVariants(product);
  const prices = variants.map((v) => variantPrice(v, opts.showExample));
  const known = prices.filter((p): p is PriceInfo => p !== null);
  if (known.length === 0) return opts.pending ?? PRICE_PENDING_TEXT;
  const min = Math.min(...known.map((p) => p.cents));
  const example = known.some((p) => p.example);
  const multiple = known.length < prices.length || new Set(known.map((p) => p.cents)).size > 1;
  const text = `${multiple ? "a partir de " : ""}${formatPrice(min)}`;
  return example ? `${text} ${EXAMPLE_PRICE_TEXT}` : text;
}

/** Regra de caixa fechada ainda não definida (sem mínimo, múltiplo nem caixas fixas): não fixamos nada sem confirmação. */
export function ruleIsPending(variant: ProductVariant): boolean {
  return variant.boxOnly && variant.minQuantity === null && variant.quantityStep === null && variant.boxSizes.length === 0;
}

/** Rótulo do modo de venda: "só em caixa fechada", "em caixa" ou nulo (unidade comum / peça inteira). */
export function saleLabel(variant: ProductVariant): string | null {
  if (variant.boxOnly) return BOX_ONLY_TEXT;
  return variant.saleMode === "box" ? "em caixa" : null;
}

/** "mínimo de 50" / "quantidade mínima a confirmar" (caixa fechada sem regra) / nulo. */
export function minLabel(variant: ProductVariant): string | null {
  if (variant.minQuantity !== null) return `mínimo de ${variant.minQuantity}`;
  return ruleIsPending(variant) ? RULE_PENDING_TEXT : null;
}

/** Linha de detalhes da variante: peso/medida, modo de venda e mínimo. Só o que existe. */
export function variantDetails(variant: ProductVariant): string[] {
  return [variant.weightLabel, variant.measureLabel, saleLabel(variant), minLabel(variant), ...(variant.boxSizes.length ? [`caixas de ${variant.boxSizes.join(", ")}`] : [])].filter(
    (t): t is string => !!t,
  );
}

/** A variante não pode ter o total calculado (preço pendente ou regra de caixa em aberto). */
export function needsConsult(variant: ProductVariant, showExample = false): boolean {
  return variantPrice(variant, showExample) === null || ruleIsPending(variant);
}

/** Variante entra no pedido? (publicada e disponível; o produto não pode ser vaga de sabor pendente.) */
export function isOrderable(product: Product, variant: ProductVariant): boolean {
  return !product.pendingFlavor && variant.status === "PUBLISHED" && variant.availability === "available";
}

/** Passo do "+"/"−": quantityStep, senão a menor caixa fixa, senão 1. */
export function variantStep(variant: ProductVariant): number {
  return variant.quantityStep ?? (variant.boxSizes.length ? Math.min(...variant.boxSizes) : 1);
}

/** Menor quantidade válida: o mínimo, arredondado ao passo; sem mínimo, o passo. */
export function firstQuantity(variant: ProductVariant): number {
  const step = variantStep(variant);
  const min = variant.minQuantity ?? step;
  return step > 1 ? Math.ceil(min / step) * step : min;
}

/** Próxima quantidade ao tocar em "+": de 0 vai para a primeira válida; depois soma o passo. */
export function nextQuantity(variant: ProductVariant, current: number): number {
  return current <= 0 ? firstQuantity(variant) : current + variantStep(variant);
}

/** Quantidade ao tocar em "−": abaixo da primeira válida volta a 0. */
export function prevQuantity(variant: ProductVariant, current: number): number {
  if (current <= 0) return 0;
  const next = current - variantStep(variant);
  return next < firstQuantity(variant) ? 0 : next;
}

/** `q` é soma de caixas fixas (qualquer combinação de `sizes`)? */
export function isSumOfBoxes(q: number, sizes: readonly number[]): boolean {
  const reach = new Array<boolean>(q + 1).fill(false);
  reach[0] = true;
  for (let n = 1; n <= q; n++) reach[n] = sizes.some((s) => n - s >= 0 && reach[n - s]);
  return reach[q] ?? false;
}

/**
 * Problema da quantidade `q` (> 0) para a variante, em pt-BR, ou nulo. Só fala de regra que EXISTE nos dados:
 * "Coquetel: venda em caixa fechada, mínimo de 50" aparece apenas quando minQuantity está definido.
 */
export function quantityIssue(variant: ProductVariant, q: number): string | null {
  if (q <= 0) return null;
  const name = variant.descriptor || variant.label;
  const { minQuantity: min, quantityStep: step, boxSizes } = variant;
  if (min !== null && q < min) return variant.boxOnly ? `${name}: venda em caixa fechada, mínimo de ${min}.` : `${name}: mínimo de ${min}.`;
  if (boxSizes.length > 0 && !isSumOfBoxes(q, boxSizes)) {
    return `${name}: venda em caixa fechada, escolha caixas de ${boxSizes.join(", ")}.`;
  }
  if (step !== null && step > 1 && q % step !== 0) return `${name}: venda em múltiplos de ${step}.`;
  return null;
}

/** Aviso padrão de uma foto que representa outra versão (nulo = nenhum aviso). */
export function imageNotice(image: ProductImage): string | null {
  switch (image.represents) {
    case "variant-mini":
      return "Foto da versão mini";
    case "variant-grande":
      return "Foto da versão grande";
    case "illustrative":
      return "Foto ilustrativa";
    default:
      return null;
  }
}
