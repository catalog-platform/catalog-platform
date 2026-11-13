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
// robots.txt e sitemap.xml gerados no export, coerentes entre si e com o canonical das páginas.
for (const f of ["robots.txt", "sitemap.xml"]) if (!existsSync(path.join(out, f))) fail(`out/${f} não existe`);
{
  const robots = readFileSync(path.join(out, "robots.txt"), "utf8");
  const sitemap = readFileSync(path.join(out, "sitemap.xml"), "utf8");
  const locs = Array.from(sitemap.matchAll(new RegExp("<loc>([^<]+)</loc>", "g"))).map((m) => m[1]);
  const canonicalOf = (file) => readFileSync(path.join(out, file), "utf8").match(/<link rel="canonical" href="([^"]+)"/)?.[1] ?? null;
  if (process.env.EXPECT_INDEXABLE === "1") {
    if (!robots.includes("Allow: /") || robots.includes("Disallow: /")) fail("robots.txt indexável deveria liberar tudo");
    const sm = robots.match(new RegExp("Sitemap: (\\S+)"))?.[1];
    if (!sm || !sm.endsWith("/sitemap.xml")) fail("robots.txt sem a linha Sitemap");
    if (locs.length !== 4) fail(`sitemap deveria ter 4 URLs e tem ${locs.length}`);
    // trailingSlash no export: toda rota (menos a home) termina em "/", igual ao canonical da página
    const pages = [["index.html", locs[0]], ["cardapio/index.html", locs[1]], ["encomendar/index.html", locs[2]], ["contato/index.html", locs[3]]];
    for (const [file, loc] of pages) {
      if (canonicalOf(file) !== loc) fail(`canonical de out/${file} (${canonicalOf(file)}) difere do sitemap (${loc})`);
      if (file !== "index.html" && !loc.endsWith("/")) fail(`URL do sitemap sem barra final no export: ${loc}`);
    }
  } else {
    if (!robots.includes("Disallow: /") || /Sitemap:/i.test(robots)) fail("robots.txt de demo deveria bloquear tudo e não ter Sitemap");
    if (locs.length !== 0) fail("sitemap de demo deveria ser vazio");
    for (const file of ["index.html", "cardapio/index.html"]) {
      if (canonicalOf(file)) fail(`demo não pode ter canonical (out/${file})`);
      if (!/<meta name="robots" content="noindex, nofollow"/.test(readFileSync(path.join(out, file), "utf8"))) fail(`out/${file} sem noindex`);
    }
  }
  // 404: noindex único, sem canonical, sem og:url/og:image herdados (vale para demo e para site indexável)
  {
    const h404 = readFileSync(path.join(out, "404.html"), "utf8");
    const robotsMetas = h404.match(new RegExp('<meta name="robots"[^>]*>', "g")) ?? [];
    if (robotsMetas.length !== 1 || !robotsMetas[0].includes("noindex")) fail("out/404.html deveria ter uma única meta robots com noindex");
    if (h404.includes('rel="canonical"')) fail("out/404.html não pode ter canonical");
    if (h404.includes('property="og:url"') || h404.includes('property="og:image"')) fail("out/404.html não pode herdar og:url/og:image da home");
  }
  console.log("robots.txt e sitemap.xml do export coerentes (" + (process.env.EXPECT_INDEXABLE === "1" ? "indexável" : "demo") + ").");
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
