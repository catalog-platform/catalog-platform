#!/usr/bin/env node
/**
 * Auditoria mobile padronizada (viewport a viewport + métricas).
 * Uso:
 *   node scripts/mobile-audit.mjs --base http://localhost:3000 --routes / /cardapio /encomendar /contato \
 *        --out <pasta fora do repo> [--widths 320,360,390,412,768] [--fonts 100,130,160] [--step 600]
 * Achados: overflow-x, alvo-pequeno, fora-da-tela, campo-fora-do-tema, texto-cortado, coberto-por-fixo e palavra-partida
 * (palavra quebrada no meio entre duas linhas). Gera PNGs viewport a viewport (NÃO fullPage) e report.json/report.md. Sai com código 1 se houver achados bloqueantes.
 * Os screenshots DEVEM ser lidos por quem revisa: métricas não substituem olhar a tela (ver .claude/skills/mobile-viewport-audit).
 */
import { createRequire } from "node:module";
import { mkdirSync, writeFileSync, existsSync } from "node:fs";
import path from "node:path";
import { findBrokenWords } from "./broken-words.mjs";

const args = process.argv.slice(2);
const opt = (name, def) => {
  const i = args.indexOf(`--${name}`);
  if (i < 0) return def;
  const out = [];
  for (let j = i + 1; j < args.length && !args[j].startsWith("--"); j++) out.push(args[j]);
  return out.length === 1 ? out[0] : out;
};
const base = String(opt("base", "http://localhost:3000")).replace(/\/$/, "");
const routes = [].concat(opt("routes", ["/"]));
const out = String(opt("out", ""));
const widths = String(opt("widths", "320,360,390,412,768")).split(",").map(Number);
const fonts = String(opt("fonts", "100,130,160")).split(",").map(Number);
const step = Number(opt("step", 600));
if (!out) {
  console.error("Informe --out <pasta> (fora do repositório).");
  process.exit(2);
}
mkdirSync(out, { recursive: true });

const root = path.resolve(import.meta.dirname, "..");
const candidates = [root, process.cwd()].flatMap((b) => [path.join(b, "apps/storefront"), b]);
const pwDir = candidates.find((d) => existsSync(path.join(d, "node_modules/@playwright/test"))) ?? root;
const require = createRequire(path.join(pwDir, "package.json"));
const { chromium } = require("@playwright/test");

/** Executado no navegador: devolve achados para a página no scroll atual. */
const probe = () => {
  const vw = document.documentElement.clientWidth;
  const vh = window.innerHeight;
  const visible = (el) => {
    const r = el.getBoundingClientRect();
    const s = getComputedStyle(el);
    return r.width > 0 && r.height > 0 && s.visibility !== "hidden" && s.display !== "none";
  };
  const label = (el) => `${el.tagName.toLowerCase()}${el.id ? "#" + el.id : ""}${el.className && typeof el.className === "string" ? "." + el.className.trim().split(/\s+/)[0] : ""}`;
  const findings = [];
  const de = document.documentElement;
  if (de.scrollWidth > de.clientWidth + 1) findings.push({ kind: "overflow-x", sev: "bloqueante", el: "html", detail: `scrollWidth ${de.scrollWidth} > ${de.clientWidth}` });

  const controls = [...document.querySelectorAll("a[href], button, input:not([type=hidden]), select, textarea, [role=button], [tabindex]:not([tabindex='-1'])")].filter(visible);
  for (const el of controls) {
    // rádio/checkbox: o alvo de toque é o rótulo (ficha) que o envolve.
    const target = el.matches("input[type=radio], input[type=checkbox]") ? el.closest("label") ?? el : el;
    const r = target.getBoundingClientRect();
    const inline = el.tagName === "A" && getComputedStyle(el).display === "inline" && el.closest("p, li, nav") && el.textContent.trim().split(/\s+/).length > 3;
    if (!inline && (r.height < 44 || r.width < 44) && r.top < vh && r.bottom > 0) {
      findings.push({ kind: "alvo-pequeno", sev: "alta", el: label(el), detail: `${Math.round(r.width)}x${Math.round(r.height)} "${(el.textContent || el.getAttribute("aria-label") || "").trim().slice(0, 30)}"` });
    }
    if (r.right > vw + 1 || r.left < -1) findings.push({ kind: "fora-da-tela", sev: "bloqueante", el: label(el), detail: `left ${Math.round(r.left)} right ${Math.round(r.right)} (vw ${vw})` });
  }
  for (const el of document.querySelectorAll("input:not([type=hidden]):not([type=radio]):not([type=checkbox]), select, textarea")) {
    if (!visible(el)) continue;
    const bg = getComputedStyle(el).backgroundColor;
    if (bg === "rgb(255, 255, 255)" || bg === "rgba(0, 0, 0, 0)") findings.push({ kind: "campo-fora-do-tema", sev: "alta", el: label(el), detail: `fundo ${bg}` });
  }
  for (const el of document.querySelectorAll("body *")) {
    if (!visible(el)) continue;
    const rr = el.getBoundingClientRect();
    if (rr.width <= 2 || rr.height <= 2) continue; // texto só para leitor de tela (1px)
    const s = getComputedStyle(el);
    if ((s.overflow === "hidden" || s.textOverflow === "ellipsis" || s.overflowX === "hidden") && el.scrollWidth > el.clientWidth + 2 && el.textContent.trim()) {
      findings.push({ kind: "texto-cortado", sev: "alta", el: label(el), detail: `scrollWidth ${el.scrollWidth} > clientWidth ${el.clientWidth}: "${el.textContent.trim().slice(0, 40)}"` });
    }
  }
  const fixed = [...document.querySelectorAll("body *")].filter((el) => {
    const p = getComputedStyle(el).position;
    return (p === "fixed" || p === "sticky") && visible(el) && el.getBoundingClientRect().height > 0;
  });
  for (const f of fixed) {
    const fr = f.getBoundingClientRect();
    if (fr.height > vh * 0.2) findings.push({ kind: "fixo-alto-demais", sev: "media", el: label(f), detail: `${Math.round(fr.height)}px de ${vh}px (${Math.round((fr.height / vh) * 100)}%)` });
    for (const c of controls) {
      if (f.contains(c)) continue;
      const r = c.getBoundingClientRect();
      if (r.top >= vh || r.bottom <= 0) continue;
      const cx = Math.min(Math.max(r.left + r.width / 2, 0), vw - 1);
      const cy = Math.min(Math.max(r.top + r.height / 2, 0), vh - 1);
      const top = document.elementFromPoint(cx, cy);
      if (top && !c.contains(top) && !top.contains(c) && f.contains(top)) findings.push({ kind: "coberto-por-fixo", sev: "bloqueante", el: label(c), detail: `coberto por ${label(f)}` });
    }
  }
  const dedup = new Map();
  for (const f of findings) dedup.set(`${f.kind}|${f.el}|${f.detail}`, f);
  return [...dedup.values()];
};

const browser = await chromium.launch();
const report = [];
let blocking = 0;
for (const w of widths) {
  const h = w >= 768 ? 1024 : w <= 320 ? 640 : w === 375 ? 667 : w === 412 ? 915 : w === 360 ? 740 : 844;
  const ctx = await browser.newContext({ viewport: { width: w, height: h }, deviceScaleFactor: 2, isMobile: w < 768, hasTouch: true });
  const page = await ctx.newPage();
  for (const font of fonts) {
    for (const route of routes) {
      await page.goto(base + route, { waitUntil: "networkidle" });
      await page.addStyleTag({ content: `html{font-size:${font}% !important}` });
      await page.waitForTimeout(400);
      const total = await page.evaluate(() => document.documentElement.scrollHeight);
      const slug = route.replace(/[^a-z0-9]+/gi, "_").replace(/^_|_$/g, "") || "home";
      const seen = new Map();
      for (let i = 0, y = 0; ; i++, y += step) {
        const yy = Math.min(y, Math.max(0, total - h));
        await page.evaluate((v) => window.scrollTo(0, v), yy);
        await page.waitForTimeout(150);
        const file = `${w}_f${font}_${slug}_${String(i).padStart(2, "0")}.png`;
        await page.screenshot({ path: path.join(out, file) });
        for (const f of await page.evaluate(probe)) seen.set(`${f.kind}|${f.el}|${f.detail}`, { ...f, scrollY: yy, shot: file });
        if (yy >= total - h) break;
      }
      // Classe "palavra-partida": nenhuma palavra pode ser quebrada no meio (ver scripts/broken-words.mjs).
      for (const b of await page.evaluate(findBrokenWords)) {
        seen.set(`palavra-partida|${b.el}|${b.word}`, { kind: "palavra-partida", sev: "alta", el: b.el, detail: `"${b.word}" em "${b.context}"`, scrollY: 0, shot: `${w}_f${font}_${slug}_00.png` });
      }
      const list = [...seen.values()];
      blocking += list.filter((f) => f.sev === "bloqueante" || f.sev === "alta").length;
      report.push({ width: w, font, route, height: total, findings: list });
    }
  }
  await ctx.close();
}
await browser.close();

writeFileSync(path.join(out, "report.json"), JSON.stringify(report, null, 2));
const lines = ["# Auditoria mobile", "", `Base: ${base} | larguras: ${widths.join(", ")} | fontes: ${fonts.join("%, ")}%`, ""];
for (const r of report) {
  lines.push(`## ${r.width}px · fonte ${r.font}% · ${r.route} (altura ${r.height}px)`);
  if (!r.findings.length) lines.push("- sem achados automáticos", "");
  else {
    for (const f of r.findings) lines.push(`- [${f.sev}] ${f.kind}: ${f.el} — ${f.detail} (${f.shot})`);
    lines.push("");
  }
}
lines.push("", "> Métricas não substituem olhar cada PNG. Leia todas as imagens e registre o que viu.");
writeFileSync(path.join(out, "report.md"), lines.join("\n"));
console.log(`Relatório: ${path.join(out, "report.md")} | achados bloqueantes/altos: ${blocking}`);
process.exit(blocking ? 1 : 0);
