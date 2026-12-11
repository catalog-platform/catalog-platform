// Gera apps/storefront/out para a Cloudflare Pages: site da Lena na RAIZ do domínio (sem basePath), em produção.
// Exige SITE_DOMAIN (ex.: https://exemplo.com.br, sem barra final): vira canonical, Open Graph, sitemap e robots.
// Variáveis opcionais: SITE_CONFIG_PATH (padrão: clients/empadas/site-config.production.json).
// Depois do export copia cloudflare/_headers e cloudflare/_redirects para a saída.
import { spawnSync } from "node:child_process";
import { copyFileSync, existsSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

if (!process.env.SITE_DOMAIN || !process.env.SITE_DOMAIN.trim()) {
  console.error(
    "ERRO: SITE_DOMAIN não definido. O build de produção precisa do domínio público do site (ex.: https://exemplo.com.br, " +
      "sem barra final) para gerar canonical, sitemap e robots. Defina SITE_DOMAIN e rode de novo; não há domínio padrão.",
  );
  process.exit(1);
}

const env = {
  ...process.env,
  CATALOG_ENV: "production",
  NEXT_PUBLIC_BASE_PATH: "", // raiz do domínio
  SITE_CONFIG_PATH: process.env.SITE_CONFIG_PATH ?? "../../clients/empadas/site-config.production.json",
};
const r = spawnSync(process.execPath, [path.join(root, "scripts", "build-static.mjs")], { cwd: root, env, stdio: "inherit" });
if (r.status !== 0) process.exit(r.status ?? 1);

for (const f of ["_headers", "_redirects"]) {
  const from = path.join(root, "cloudflare", f);
  if (!existsSync(from)) {
    console.error(`ERRO: cloudflare/${f} não existe.`);
    process.exit(1);
  }
  copyFileSync(from, path.join(root, "out", f));
}
console.log("Saída para a Cloudflare Pages pronta em apps/storefront/out (com _headers e _redirects).");
