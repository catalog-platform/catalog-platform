// Confere o export de apps/storefront/out e prova no navegador que navegar entre páginas, sob o subcaminho,
// não gera resposta 404 nem erro de console. Uso: NEXT_PUBLIC_BASE_PATH=/empadas-previews/lena node scripts/check-static-export.mjs
import { existsSync, readFileSync, statSync, createReadStream } from "node:fs";
import http from "node:http";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const out = path.join(root, "out");
const base = process.env.NEXT_PUBLIC_BASE_PATH ?? "/empadas-previews/lena";
const fail = (msg) => {
  console.error("FALHA: " + msg);
  process.exit(1);
};

for (const f of ["index.html", "cardapio/index.html", "encomendar/index.html", "contato/index.html", "404.html"]) {
  if (!existsSync(path.join(out, f))) fail(`out/${f} não existe`);
}
if (base && !readFileSync(path.join(out, "index.html"), "utf8").includes(base + "/")) {
  fail(`out/index.html não contém o basePath ${base}`);
}
console.log("Arquivos do export ok" + (base ? ` (basePath ${base})` : ""));
if (process.env.SKIP_BROWSER === "1") process.exit(0);

const types = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".woff2": "font/woff2", ".webp": "image/webp", ".txt": "text/plain", ".json": "application/json", ".svg": "image/svg+xml" };
const server = http.createServer((req, res) => {
  const u = decodeURIComponent((req.url ?? "/").split("?")[0]);
  if (!u.startsWith(base)) return void ((res.statusCode = 404), res.end());
  let file = path.join(out, u.slice(base.length));
  if (existsSync(file) && statSync(file).isDirectory()) file = path.join(file, "index.html");
  if (!existsSync(file)) return void ((res.statusCode = 404), res.end());
  res.setHeader("content-type", types[path.extname(file)] ?? "application/octet-stream");
  createReadStream(file).pipe(res);
});
await new Promise((r) => server.listen(0, r));
const origin = `http://localhost:${server.address().port}`;

const { chromium } = await import("@playwright/test");
const browser = await chromium.launch();
const page = await (await browser.newContext()).newPage();
const bad = [];
const external = [];
page.on("response", (r) => r.status() >= 400 && bad.push(`${r.status()} ${r.url()}`));
page.on("console", (m) => m.type() === "error" && bad.push("console: " + m.text()));
page.on("pageerror", (e) => bad.push("pageerror: " + e.message));
page.on("request", (r) => !r.url().startsWith(origin) && external.push(r.url()));

await page.goto(`${origin}${base}/`, { waitUntil: "networkidle" });
for (const name of ["Cardápio", "Encomendar", "Contato", "Início"]) {
  await page.locator('nav[aria-label="Principal"]').getByRole("link", { name }).click();
  await page.waitForFunction((n) => document.querySelector('nav [aria-current="page"]')?.textContent === n, name, { timeout: 5000 }).catch(() => {});
  await page.waitForLoadState("networkidle");
  const current = await page.locator('nav [aria-current="page"]').textContent();
  if (current !== name) bad.push(`aria-current esperado ${name}, veio ${current}`);
}
const logoOk = await page.evaluate(() => {
  const i = document.querySelector(".brand-img");
  return !i || (i.complete && i.naturalWidth > 0);
});
if (!logoOk) bad.push("logo não carregou");
await browser.close();
server.close();
if (external.length) bad.push("requisições externas: " + external.join(", "));
if (bad.length) fail("\n- " + bad.join("\n- "));
console.log("Navegação no export sem 404, sem erro de console e sem requisição externa.");
