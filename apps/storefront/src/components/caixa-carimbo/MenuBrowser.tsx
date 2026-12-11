"use client";

import Link from "next/link";
import { useEffect, useId, useMemo, useRef, useState, useSyncExternalStore, type CSSProperties } from "react";
import type { SiteConfig } from "@/site-config/schema";
import { menuSections } from "@/site-config/format";
import {
  cleanQuery,
  filterMenu,
  parseMenuParams,
  queryTerms,
  resultSummary,
  serializeMenuParams,
  type MenuFilter,
} from "@/site-config/menu-filter";
import { textOptions } from "@/site-config/theme";
import { EmptyState } from "../feedback";
import { nb } from "../nobreak";
import { ProductCardCaixa, type CaixaVariant } from "./ProductCardCaixa";
import { BoxSizes, Lines, SeasonalStamp } from "./sections";
import "./menu-filter.css";

/** Espera depois da última tecla até a lista mudar (curta: a resposta parece imediata). */
const FILTER_DEBOUNCE_MS = 200;
/** Espera até o leitor de tela ouvir o resumo: não anuncia a cada tecla. */
const ANNOUNCE_DEBOUNCE_MS = 800;
const URL_EVENT = "menu-filter-url";

const subscribeUrl = (cb: () => void) => {
  window.addEventListener("popstate", cb);
  window.addEventListener(URL_EVENT, cb);
  return () => {
    window.removeEventListener("popstate", cb);
    window.removeEventListener(URL_EVENT, cb);
  };
};
const readSearch = () => window.location.search;
const noopSubscribe = () => () => {};
const pad = (n: number) => String(n).padStart(2, "0");

/** Grava o filtro na URL sem recarregar nem criar entrada no histórico (funciona no export estático e com basePath). */
function writeUrl(filter: MenuFilter) {
  const next = serializeMenuParams(filter, window.location.search);
  if (next === window.location.search) return;
  window.history.replaceState(null, "", `${window.location.pathname}${next}${window.location.hash}`);
  window.dispatchEvent(new Event(URL_EVENT));
}

/**
 * Cardápio da família caixa-carimbo com busca e filtro por categoria. O HTML do servidor/export traz TODOS os
 * sabores (SEO e sem JavaScript); depois da hidratação o filtro só esconde/mostra itens (`hidden`). O estado
 * mora na URL (`?q=` e `?cat=`), lido e escrito com history.replaceState.
 */
export function MenuBrowser({ config }: { config: SiteConfig }) {
  const search = useSyncExternalStore(subscribeUrl, readSearch, () => "");
  const ready = useSyncExternalStore(noopSubscribe, () => true, () => false);
  const all = useMemo(() => menuSections(config), [config]);
  const keys = useMemo(() => all.map((s) => s.category.key), [all]);
  const applied = useMemo(() => parseMenuParams(search, keys), [search, keys]);
  const result = useMemo(() => filterMenu(config, applied), [config, applied]);
  const terms = useMemo(() => queryTerms(applied.q), [applied.q]);

  // Texto em digitação (antes do debounce); nulo = mostrar o que está na URL.
  const [draft, setDraft] = useState<string | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const draftRef = useRef<string | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const toolsRef = useRef<HTMLDivElement>(null);
  const scrolled = useRef(false);
  const uid = useId();

  // /cardapio?sabor=<produto>&variante=<apresentação>: rola até o item indicado e o destaca (sem mexer na URL).
  useEffect(() => {
    if (!ready) return;
    const params = new URLSearchParams(window.location.search);
    const sabor = params.get("sabor");
    if (!sabor) return;
    const variante = params.get("variante");
    const row = variante ? document.querySelector<HTMLElement>(`[data-variant="${CSS.escape(`${sabor}~${variante}`)}"]`) : null;
    const el = row ?? document.getElementById(`prod-${sabor}`);
    if (!el) return;
    el.setAttribute("data-picked", "true");
    el.setAttribute("tabindex", "-1");
    el.focus({ preventScroll: true }); // teclado e leitor de tela começam no item indicado
    const reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    el.scrollIntoView({ block: "center", behavior: reduce ? "auto" : "smooth" });
  }, [ready]);

  const clearTimer = () => {
    if (timer.current) clearTimeout(timer.current);
    timer.current = null;
  };
  const commit = (filter: MenuFilter) => {
    clearTimer();
    draftRef.current = null;
    setDraft(null);
    writeUrl(filter);
  };

  useEffect(() => {
    // Voltar/Avançar: o que vale é a URL; texto pendente de digitação é descartado.
    const onPop = () => {
      clearTimer();
      draftRef.current = null;
      setDraft(null);
    };
    window.addEventListener("popstate", onPop);
    return () => {
      window.removeEventListener("popstate", onPop);
      clearTimer();
    };
  }, []);

  const inputValue = draft ?? applied.q;
  const onType = (value: string) => {
    draftRef.current = value;
    setDraft(value);
    clearTimer();
    timer.current = setTimeout(() => commit({ q: value, category: parseMenuParams(window.location.search, keys).category }), FILTER_DEBOUNCE_MS);
  };
  // Mudanças discretas (ficha, limpar) valem na hora e levam junto o texto já digitado.
  const pendingQ = () => draftRef.current ?? applied.q;
  const chooseCategory = (category: string | null) => commit({ q: pendingQ(), category });
  const clearSearch = () => {
    commit({ q: "", category: applied.category });
    inputRef.current?.focus();
  };
  const clearAll = () => {
    commit({ q: "", category: null });
    inputRef.current?.focus();
  };

  const activeName = result.activeCategory ? (all.find((s) => s.category.key === result.activeCategory)?.category.name ?? null) : null;
  const noun = { singular: config.labels.itemSingular, plural: config.labels.itemPlural, menu: config.labels.menuNoun };
  const summary = resultSummary(result.count, applied.q, activeName, noun);
  const partialNote = `Mostrando ${config.labels.itemPlural} que combinam com parte da busca`;
  const spoken = result.partial && result.count > 0 ? `${summary}. ${partialNote}` : summary;
  const filtering = cleanQuery(applied.q) !== "" || result.activeCategory !== null;

  // Resumo para leitor de tela: só depois de uma pausa (nada de anunciar a cada tecla).
  const [announced, setAnnounced] = useState(spoken);
  useEffect(() => {
    if (spoken === announced) return;
    const t = setTimeout(() => setAnnounced(spoken), ANNOUNCE_DEBOUNCE_MS);
    return () => clearTimeout(t);
  }, [spoken, announced]);

  const { heading, intro, note } = config.sections.menu;
  // ?sabor= (e ?variante=) que não existem: aviso curto no tema e foco no topo do cardápio.
  const sp = new URLSearchParams(search);
  const saborParam = sp.get("sabor");
  const varParam = sp.get("variante");
  const saborProduct = saborParam ? config.products.find((p) => p.key === saborParam && p.status === "PUBLISHED") : undefined;
  const missing =
    ready && saborParam
      ? !saborProduct
        ? `Não encontramos ${config.labels.itemSingular === "sabor" ? "esse sabor" : "esse item"}.`
        : varParam && !saborProduct.variants.some((v) => v.key === varParam)
          ? "Não encontramos essa apresentação."
          : null
      : null;
  useEffect(() => {
    if (!missing) return;
    const h = document.getElementById("menu-title");
    h?.focus({ preventScroll: true });
    h?.scrollIntoView({ block: "start" });
  }, [missing]);
  const pricePending = config.isDemo ? "Preço a confirmar" : null;
  const resultsId = `${uid}-results`;
  let visibleIndex = 0;

  return (
    <>
      <section className="forno on-dark" id="cardapio" aria-labelledby="menu-title">
        <SeasonalStamp config={config} variant="page" skipIfInHeading={heading} />
        <div className="cab-sec">
          <h1 className="display" id="menu-title" tabIndex={-1}>
            <Lines text={heading} />
          </h1>
          {intro && <p>{intro}</p>}
        </div>
        {note && <p className="nota-menu">{note}</p>}
        {missing && (
          <p className="mt-aviso" role="status">
            {missing}
          </p>
        )}
        {all.length === 0 ? (
          <EmptyState title={config.labels.menuEmpty}>
            Volte em breve ou fale com a gente para saber o que está disponível.
          </EmptyState>
        ) : (
          <>
            {/* Sem JavaScript a barra não faria nada: fica oculta até hidratar (e some com scripting: none). */}
            <div className="mt" ref={toolsRef} data-ready={ready ? "true" : "false"}>
              <form className="mt-busca" role="search" aria-label={config.labels.searchAria} onSubmit={(e) => { e.preventDefault(); commit({ q: pendingQ(), category: applied.category }); }}>
                <label htmlFor={`${uid}-q`}>{config.labels.searchLabel}</label>
                <div className="mt-campo">
                  <input
                    ref={inputRef}
                    id={`${uid}-q`}
                    type="search"
                    name="q"
                    value={inputValue}
                    maxLength={80}
                    autoComplete="off"
                    autoCapitalize="none"
                    spellCheck={false}
                    enterKeyHint="search"
                    placeholder={config.labels.searchPlaceholder}
                    aria-controls={resultsId}
                    onFocus={() => {
                      // Celular: traz a barra para o topo uma vez, para a lista que muda ficar à vista acima do teclado.
                      if (scrolled.current || window.innerWidth >= 768) return;
                      scrolled.current = true;
                      const reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
                      toolsRef.current?.scrollIntoView({ block: "start", behavior: reduce ? "auto" : "smooth" });
                    }}
                    onChange={(e) => onType(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === "Escape" && inputValue) {
                        e.preventDefault();
                        clearSearch();
                      }
                    }}
                  />
                  {inputValue !== "" && (
                    <button type="button" className="mt-x" onClick={clearSearch} aria-label="Apagar busca">
                      <svg viewBox="0 0 14 14" width="14" height="14" aria-hidden="true" focusable="false">
                        <path d="M2 2l10 10M12 2 2 12" fill="none" stroke="currentColor" strokeWidth="2.4" />
                      </svg>
                    </button>
                  )}
                </div>
              </form>
              <div className="mt-fichas" role="group" aria-label="Filtrar por categoria">
                <button type="button" aria-pressed={result.activeCategory === null} className={result.countAll === 0 ? "mt-ficha zero" : "mt-ficha"} onClick={() => chooseCategory(null)}>
                  <span>
                    Todos <span className="mt-n">({result.countAll})</span>
                  </span>
                </button>
                {all.map(({ category }) => {
                  const n = result.countsByCategory[category.key] ?? 0;
                  return (
                    <button
                      key={category.key}
                      type="button"
                      className={n === 0 ? "mt-ficha zero" : "mt-ficha"}
                      aria-pressed={result.activeCategory === category.key}
                      aria-disabled={n === 0 ? "true" : undefined}
                      onClick={() => {
                        if (n > 0) chooseCategory(category.key);
                      }}
                    >
                      <span>
                        {category.name} <span className="mt-n">({n})</span>
                      </span>
                    </button>
                  );
                })}
              </div>
              <div className="mt-meta">
                <p className="mt-count" aria-hidden="true">
                  {result.count > 0 && (
                    <>
                      {summary}
                      {result.partial && <span className="mt-parcial">{partialNote}</span>}
                    </>
                  )}
                </p>
                {/* sempre no lugar (visibility) para a lista não subir e descer ao digitar */}
                {(() => {
                  const on = filtering && result.count > 0;
                  return (
                    <button type="button" className="mt-limpar" data-off={on ? "false" : "true"} disabled={!on} onClick={clearAll}>
                      Limpar filtros
                    </button>
                  );
                })()}
              </div>
              <p className="visually-hidden" role="status">
                {announced}
              </p>
            </div>

            <div id={resultsId} className={filtering ? "mt-lista filtrando" : "mt-lista"}>
              {all.map(({ category, products }) => {
                const visible = products.filter((p) => result.visibleKeys.has(p.key));
                const show = visible.length > 0 && (!result.activeCategory || result.activeCategory === category.key);
                const n = show ? ++visibleIndex : 0;
                const layout = category.layout;
                const variant: CaixaVariant = layout === "etiquetas" ? "etiqueta" : layout === "bandeja" ? "bandeja" : layout === "saquinhos" ? "saquinho" : "talao";
                const cards = products.map((p, j) => (
                  <ProductCardCaixa
                    key={p.key}
                    product={p}
                    variant={variant}
                    pricePending={pricePending}
                    index={j}
                    textOptions={textOptions(config)}
                    hidden={!show || !result.visibleKeys.has(p.key)}
                    terms={terms}
                    variantTerms={config.theme.family === "glow" ? terms : []}
                    showExample={config.sections.menu.showExamplePrices}
                    art={category.illustration}
                    artNote={config.labels.illustrationNote}
                  />
                ));
                return (
                  <div key={category.key} id={`cat-${category.key}`} className={`cat cat-${layout}`} hidden={!show}>
                    <div className="cat-h">
                      <span className="n" aria-hidden="true">
                        {pad(n || 1)}
                      </span>
                      <h2 className="display">{category.name}</h2>
                      {category.description && <p>{nb(category.description)}</p>}
                      {config.labels.categoryAside && <p className="cat-aside">{nb(config.labels.categoryAside)}</p>}
                    </div>
                    {layout === "etiquetas" ? (
                      <ul className="tags">{cards}</ul>
                    ) : layout === "saquinhos" ? (
                      <ul className="sachets">{cards}</ul>
                    ) : layout === "bandeja" ? (
                      <div className="mini">
                        <ul className="fila" style={{ "--n": Math.max(1, Math.min(show ? visible.length : products.length, 6)) } as CSSProperties}>
                          {cards}
                        </ul>
                      </div>
                    ) : (
                      <div className={layout === "prosa" ? "talao curto" : "talao"}>
                        <ul>{cards}</ul>
                      </div>
                    )}
                    <p className="cat-cta">
                      <Link href="/encomendar" aria-label={`${config.labels.categoryCta}: ${category.name}`}>
                        {config.labels.categoryCta}
                      </Link>
                    </p>
                  </div>
                );
              })}
            </div>

            {result.count === 0 && (
              <div className="mt-vazio" data-testid="menu-vazio">
                <p className="state-title">{summary}</p>
                <p>
                  {result.activeCategory !== null && result.countAll > 0
                    ? "Tente outra palavra ou procure em todas as categorias."
                    : cleanQuery(applied.q) !== ""
                      ? `Tente outra palavra ou limpe a busca para ver ${config.labels.itemPlural === "sabores" ? "todos os sabores" : "tudo"}.`
                      : "Escolha outra categoria."}
                </p>
                <div className="mt-vazio-acoes">
                  {cleanQuery(applied.q) !== "" && (
                    <button type="button" className="mt-btn" onClick={clearSearch}>
                      Limpar busca
                    </button>
                  )}
                  {result.activeCategory !== null && result.countAll > 0 && (
                    <button
                      type="button"
                      className="mt-btn"
                      onClick={() => {
                        chooseCategory(null);
                        inputRef.current?.focus();
                      }}
                    >
                      Buscar em todas as categorias
                    </button>
                  )}
                </div>
              </div>
            )}
          </>
        )}
      </section>
      {!filtering && <BoxSizes config={config} />}
    </>
  );
}
