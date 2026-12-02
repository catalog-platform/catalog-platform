#!/usr/bin/env node
/**
 * Gera clients/empadas/site-config.production.json = site-config.example.json + overrides (site-config.production.overrides.json).
 * Assim o catálogo (produtos, preços, variantes) tem UMA fonte: o example. Só o que muda na produção fica nos overrides.
 * Uso: node scripts/gen-site-config-production.mjs          (grava o arquivo)
 *      node scripts/gen-site-config-production.mjs --check  (falha se o arquivo gravado estiver fora de sincronia)
 * Determinístico: sem datas, sem aleatoriedade; saída com LF e 2 espaços. A comparação do --check é por conteúdo JSON.
 */
import { readFileSync, writeFileSync } from "node:fs";
import path from "node:path";

const dir = path.resolve(import.meta.dirname, "..", "clients", "empadas");
const read = (f) => JSON.parse(readFileSync(path.join(dir, f), "utf8"));
const example = read("site-config.example.json");
const { set } = read("site-config.production.overrides.json");

/** Aplica {path, value}; o caminho precisa existir no example (evita override que não faz mais nada). */
for (const { path: p, value } of set) {
  const keys = p.split(".");
  let node = example;
  for (const k of keys.slice(0, -1)) {
    node = node?.[k];
    if (node === undefined || node === null || typeof node !== "object") {
      console.error(`Override "${p}": caminho inexistente no example.`);
      process.exit(1);
    }
  }
  const last = keys.at(-1);
  if (!(last in node)) {
    console.error(`Override "${p}": campo inexistente no example.`);
    process.exit(1);
  }
  node[last] = value;
}
const generated = JSON.stringify(example, null, 2) + "\n";
const target = path.join(dir, "site-config.production.json");

if (process.argv.includes("--check")) {
  let current;
  try {
    current = JSON.stringify(JSON.parse(readFileSync(target, "utf8")), null, 2) + "\n";
  } catch {
    console.error("site-config.production.json ausente ou inválido. Rode: npm run gen:production-config");
    process.exit(1);
  }
  if (current !== generated) {
    console.error("site-config.production.json fora de sincronia com o example + overrides. Rode: npm run gen:production-config");
    process.exit(1);
  }
  console.log("site-config.production.json em sincronia com o example + overrides.");
} else {
  writeFileSync(target, generated, "utf8");
  console.log("Gerado " + path.relative(process.cwd(), target));
}
