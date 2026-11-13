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

/** Palavras da busca, normalizadas. Todas precisam aparecer (nome ou descrição). Busca vazia = sem palavras. */
export function queryTerms(q: string): string[] {
  const n = normalizeText(cleanQuery(q));
  return n ? n.split(" ") : [];
}

function matches(product: Product, terms: string[]): boolean {
  if (terms.length === 0) return true;
  const hay = normalizeText(`${product.name} ${product.description ?? ""}`);
  return terms.every((t) => hay.includes(t));
}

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
}

/**
 * Filtro puro do cardápio por texto (nome e descrição, sem acento/maiúscula, todas as palavras) e categoria.
 * Usa só categorias ativas e produtos publicados (as mesmas do cardápio). Config sem produtos devolve zeros.
 */
export function filterMenu(config: SiteConfig, filter: Partial<MenuFilter> = EMPTY_FILTER): FilteredMenu {
  const all = menuSections(config);
  const terms = queryTerms(filter.q ?? "");
  const activeCategory = filter.category && all.some((s) => s.category.key === filter.category) ? filter.category : null;
  const countsByCategory: Record<string, number> = {};
  const withQuery = all.map(({ category, products }) => {
    const found = products.filter((p) => matches(p, terms));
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
  };
}

/** "17 sabores" / "1 sabor" / "Nenhum sabor". */
export function saborCount(n: number): string {
  return n === 0 ? "Nenhum sabor" : n === 1 ? "1 sabor" : `${n} sabores`;
}

/** Resumo do resultado para a tela e para o leitor de tela. `categoryName` só quando há categoria escolhida. */
export function resultSummary(count: number, q: string, categoryName: string | null): string {
  const query = cleanQuery(q);
  if (count === 0) {
    if (query) return `Nenhum sabor encontrado para "${query}"${categoryName ? ` em ${categoryName}` : ""}`;
    return categoryName ? `Nenhum sabor em ${categoryName}` : "Nenhum sabor no cardápio";
  }
  const parts = [saborCount(count)];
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
  const useful = terms.filter(Boolean);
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
