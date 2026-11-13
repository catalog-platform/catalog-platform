// Falha se o build normal (.next) tiver sido contaminado por basePath/export (ex.: depois de build:static).
// O E2E sobe `next start` a partir de .next; com basePath os links do demo quebram.
import { existsSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const dist = process.env.NEXT_DIST_DIR ?? ".next";
const problems = [];
const routes = path.join(root, dist, "routes-manifest.json");
if (!existsSync(routes)) problems.push(`${dist}/routes-manifest.json não existe: rode o build normal antes`);
else {
  const m = JSON.parse(readFileSync(routes, "utf8"));
  if (m.basePath) problems.push(`basePath "${m.basePath}" no build normal`);
}
if (existsSync(path.join(root, dist, "export-detail.json"))) problems.push("export-detail.json presente: o build normal foi sobrescrito por um export");
const home = path.join(root, dist, "server", "app", "index.html");
if (existsSync(home)) {
  const html = readFileSync(home, "utf8");
  if (/empadas-previews/.test(html)) problems.push("index.html do build normal contém /empadas-previews");
}
if (problems.length) {
  console.error("Build normal contaminado:\n- " + problems.join("\n- "));
  process.exit(1);
}
console.log(`Build normal (${dist}) sem basePath e sem export.`);
