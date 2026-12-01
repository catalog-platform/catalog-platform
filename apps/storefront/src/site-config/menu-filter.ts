import type { Product, SiteConfig } from "./schema";
import { menuSections, type MenuSection } from "./format";

/** Estado do filtro do cardápio. `q` já normalizado em espaços (ver `cleanQuery`); `category` = chave ou nulo (todas). */
export interface MenuFilter {
  q: string;
  category: string | null;
}

export const EMPTY_FILTER: MenuFilter = { q: "", category: null };
/** Limite do texto da busca (também na URL): evita links gigantes e buscas sem sentido. */
export const MAX_QUERY = 80;

/** "Limão" -> "limao": minúsculas e sem acento (NFD sem marcas combinantes). */
export function normalizeText(text: string): string {
  return text.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase();
}

/** Texto digitado -> texto de busca: sem espaços nas pontas, espaços repetidos viram um, até MAX_QUERY. */
export function cleanQuery(raw: string): string {
  return raw.replace(/\s+/g, " ").trim().slice(0, MAX_QUERY).trim();
}

/** Palavras sem valor de busca ("empada de frango" busca só "frango"). */
export const STOP_WORDS: ReadonlySet<string> = new Set(["empada", "empadas", "de", "da", "do", "das", "dos", "com", "e", "sabor", "sabores", "a", "o"]);

/** Palavras da busca, normalizadas e sem palavras vazias. Busca só de palavras vazias = sem palavras (mostra tudo). */
export function queryTerms(q: string): string[] {
  const n = normalizeText(cleanQuery(q));
  return n ? n.split(" ").filter((t) => !STOP_WORDS.has(t)) : [];
}

/** Singular simples: "doces" -> "doce", "minis" -> "mini" (só com 4+ letras no plural). */
const singular = (t: string) => (t.length >= 4 && t.endsWith("s") ? t.slice(0, -1) : t);

/** Formas que valem como a palavra na hora de achar e de destacar ("doces" e "doce"). */
export function termForms(term: string): string[] {
  const one = singular(term);
  return one === term ? [term] : [term, one];
}

const termMatches = (hay: string, term: string) => termForms(term).some((f) => hay.includes(f));

export interface FilteredMenu {
  /** Seções com categoria e produtos que passam no filtro (categoria sem resultado não aparece). */
  sections: MenuSection[];
  /** Chaves dos produtos visíveis (um produto em duas categorias conta uma vez). */
  visibleKeys: Set<string>;
  /** Quantidade de sabores visíveis. */
  count: number;
  /** Quantidade de sabores do cardápio sem filtro. */
  total: number;
  /** Por categoria, só com a busca aplicada (a categoria escolhida não zera as outras fichas). */
  countsByCategory: Record<string, number>;
  /** Com a busca aplicada, em todas as categorias (contagem da ficha "Todos"). */
  countAll: number;
  /** Chave da categoria escolhida, ou nulo quando não existe no cardápio (tratado como "Todos"). */
  activeCategory: string | null;
  /** Nenhum sabor tem todas as palavras: o resultado mostra os que têm parte delas. */
  partial: boolean;
}

/**
 * Filtro puro do cardápio por texto e categoria. O texto casa com nome, descrição e nome da categoria (sem acento nem
 * maiúscula, singular/plural simples, palavras vazias ignoradas) e exige todas as palavras; se nenhum sabor tiver
 * todas e a busca tiver 2+ palavras, mostra os que casam com alguma (`partial`). Usa só categorias ativas e produtos
 * publicados (as mesmas do cardápio). Config sem produtos devolve zeros.
 */
export function filterMenu(config: SiteConfig, filter: Partial<MenuFilter> = EMPTY_FILTER): FilteredMenu {
  const all = menuSections(config);
  const terms = queryTerms(filter.q ?? "");
  const activeCategory = filter.category && all.some((s) => s.category.key === filter.category) ? filter.category : null;
  const catNames = new Map<string, string[]>();
  for (const { category, products } of all) {
    for (const p of products) catNames.set(p.key, [...(catNames.get(p.key) ?? []), normalizeText(category.name)]);
  }
  const hayOf = (p: Product) => normalizeText(`${p.name} ${p.flavor ?? ""} ${p.description ?? ""} ${p.variants.map((v) => v.descriptor).join(" ")}`) + " " + (catNames.get(p.key) ?? []).join(" ");
  const hits = (p: Product, mode: "all" | "any") => {
    if (terms.length === 0) return true;
    const hay = hayOf(p);
    return mode === "all" ? terms.every((t) => termMatches(hay, t)) : terms.some((t) => termMatches(hay, t));
  };
  const everyProduct = [...new Map(all.flatMap((s) => s.products).map((p) => [p.key, p])).values()];
  const partial = terms.length >= 2 && !everyProduct.some((p) => hits(p, "all")) && everyProduct.some((p) => hits(p, "any"));
  const mode = partial ? "any" : "all";
  const countsByCategory: Record<string, number> = {};
  const withQuery = all.map(({ category, products }) => {
    const found = products.filter((p) => hits(p, mode));
    countsByCategory[category.key] = found.length;
    return { category, products: found };
  });
  const sections = withQuery.filter((s) => s.products.length > 0 && (!activeCategory || s.category.key === activeCategory));
  const keysOf = (list: MenuSection[]) => new Set(list.flatMap((s) => s.products.map((p) => p.key)));
  const visibleKeys = keysOf(sections);
  return {
    sections,
    visibleKeys,
    count: visibleKeys.size,
    total: keysOf(all).size,
    countsByCategory,
    countAll: keysOf(withQuery).size,
    activeCategory,
    partial,
  };
}

export interface ItemNoun {
  singular: string;
  plural: string;
  /** Palavra para "cardápio" ("Nenhum sabor no cardápio"); padrão "cardápio". */
  menu?: string;
}
export const DEFAULT_ITEM_NOUN: ItemNoun = { singular: "sabor", plural: "sabores" };

/** "17 sabores" / "1 sabor" / "Nenhum sabor" (o substantivo vem de labels.itemSingular/itemPlural). */
export function saborCount(n: number, noun: ItemNoun = DEFAULT_ITEM_NOUN): string {
  return n === 0 ? `Nenhum ${noun.singular}` : n === 1 ? `1 ${noun.singular}` : `${n} ${noun.plural}`;
}

/** Resumo do resultado para a tela e para o leitor de tela. `categoryName` só quando há categoria escolhida. */
export function resultSummary(count: number, q: string, categoryName: string | null, noun: ItemNoun = DEFAULT_ITEM_NOUN): string {
  const query = cleanQuery(q);
  if (count === 0) {
    if (query) return `Nenhum ${noun.singular} encontrado para "${query}"${categoryName ? ` em ${categoryName}` : ""}`;
    return categoryName ? `Nenhum ${noun.singular} em ${categoryName}` : `Nenhum ${noun.singular} no ${noun.menu ?? "cardápio"}`;
  }
  const parts = [saborCount(count, noun)];
  if (categoryName) parts.push(`em ${categoryName}`);
  if (query) parts.push(`para "${query}"`);
  return parts.join(" ");
}

// ===== URL (?q= e ?cat=) =====

/** Lê `?q=` e `?cat=`. `validKeys` descarta categoria que não existe. Função pura (recebe a string de busca). */
export function parseMenuParams(search: string, validKeys?: readonly string[]): MenuFilter {
  const params = new URLSearchParams(search);
  const q = cleanQuery(params.get("q") ?? "");
  const cat = params.get("cat");
  const category = cat && (!validKeys || validKeys.includes(cat)) ? cat : null;
  return { q, category };
}

/**
 * Nova string de busca ("?q=...&cat=..." ou "") com o filtro aplicado sobre a busca atual:
 * os demais parâmetros (ex.: utm_*) ficam como estão; `q` e `cat` vazios saem da URL.
 */
export function serializeMenuParams(filter: MenuFilter, currentSearch = ""): string {
  const params = new URLSearchParams(currentSearch);
  const q = cleanQuery(filter.q);
  if (q) params.set("q", q);
  else params.delete("q");
  if (filter.category) params.set("cat", filter.category);
  else params.delete("cat");
  const s = params.toString();
  return s ? `?${s}` : "";
}

// ===== destaque do termo =====

export interface TextPart {
  text: string;
  match: boolean;
}

/** Texto normalizado com o intervalo do original que cada caractere ocupa (normalizar pode mudar o tamanho). */
function normalizeWithMap(text: string): { norm: string; starts: number[]; ends: number[] } {
  let norm = "";
  const starts: number[] = [];
  const ends: number[] = [];
  let pos = 0;
  for (const ch of text) {
    const seg = normalizeText(ch);
    const end = pos + ch.length;
    if (seg === "" && ends.length > 0) ends[ends.length - 1] = end; // marca combinante solta: anexa ao anterior
    for (let i = 0; i < seg.length; i++) {
      norm += seg[i];
      starts.push(pos);
      ends.push(end);
    }
    pos = end;
  }
  return { norm, starts, ends };
}

/** Divide `text` em trechos, marcando onde as palavras (já normalizadas) aparecem. Sem palavras: um trecho só. */
export function highlightParts(text: string, terms: readonly string[]): TextPart[] {
  const useful = [...new Set(terms.filter(Boolean).flatMap(termForms))];
  if (!text || useful.length === 0) return [{ text, match: false }];
  const { norm, starts, ends } = normalizeWithMap(text);
  const ranges: [number, number][] = [];
  for (const term of useful) {
    for (let from = norm.indexOf(term); from !== -1; from = norm.indexOf(term, from + term.length)) {
      ranges.push([starts[from]!, ends[from + term.length - 1]!]);
    }
  }
  if (ranges.length === 0) return [{ text, match: false }];
  ranges.sort((a, b) => a[0] - b[0]);
  const merged: [number, number][] = [];
  for (const r of ranges) {
    const last = merged[merged.length - 1];
    if (last && r[0] <= last[1]) last[1] = Math.max(last[1], r[1]);
    else merged.push([r[0], r[1]]);
  }
  const parts: TextPart[] = [];
  let cursor = 0;
  for (const [s, e] of merged) {
    if (s > cursor) parts.push({ text: text.slice(cursor, s), match: false });
    parts.push({ text: text.slice(s, e), match: true });
    cursor = e;
  }
  if (cursor < text.length) parts.push({ text: text.slice(cursor), match: false });
  return parts;
}

export type { SiteConfig };
