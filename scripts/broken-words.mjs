/**
 * Detector de "palavra partida": uma palavra de texto visível que o navegador quebrou em duas linhas no meio
 * (hífen automático, overflow-wrap, falta de largura). Regra do site: nenhuma palavra é partida no meio.
 * Corre DENTRO da página (page.evaluate / addScriptTag), então não pode usar nada de fora desta função.
 * Usado por scripts/mobile-audit.mjs (classe "palavra-partida") e por apps/storefront/e2e/palavra-partida.spec.ts.
 * Palavras com hífen ou barra podem quebrar nesses pontos (quebra tipográfica normal) e são ignoradas.
 */
export const findBrokenWords = () => {
  const out = [];
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  while (walker.nextNode()) {
    const node = walker.currentNode;
    const el = node.parentElement;
    if (!el || el.closest("script, style, noscript, svg, [hidden], .visually-hidden, .skip-link, .ob-preview")) continue;
    const cs = getComputedStyle(el);
    if (cs.display === "none" || cs.visibility === "hidden") continue;
    const text = node.textContent ?? "";
    const re = /\S+/g;
    let m;
    while ((m = re.exec(text))) {
      const word = m[0];
      if (word.length < 3 || /[-–—/]/.test(word)) continue;
      const range = document.createRange();
      range.setStart(node, m.index);
      range.setEnd(node, m.index + word.length);
      const rects = [...range.getClientRects()].filter((r) => r.width > 0 && r.height > 0);
      if (rects.length < 2) continue;
      const lineH = Math.min(...rects.map((r) => r.height));
      const tops = rects.map((r) => r.top);
      if (Math.max(...tops) - Math.min(...tops) > lineH * 0.6) {
        const tag = `${el.tagName.toLowerCase()}${el.className && typeof el.className === "string" ? "." + el.className.trim().split(/\s+/)[0] : ""}`;
        out.push({ word, el: tag, context: (el.textContent ?? "").trim().slice(0, 40) });
      }
    }
  }
  const seen = new Set();
  return out.filter((o) => (seen.has(o.word + o.el) ? false : seen.add(o.word + o.el)));
};
