// Gera apps/storefront/out (HTML estático) para publicar em subcaminho, ex.: GitHub Pages.
// Variáveis: NEXT_PUBLIC_BASE_PATH (padrão /empadas-previews/lena), CATALOG_ENV (padrão preview),
// SITE_CONFIG_PATH (padrão: config demo). Funciona em Windows, macOS e Linux.
// CATALOG_ENV=production continua exigindo config publicável: com a demo, o build falha.
import { spawnSync } from "node:child_process";
import { cpSync, existsSync, rmSync } from "node:fs";
import { fileURLToPath } from "node:url";
import path from "node:path";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const env = {
  ...process.env,
  STATIC_EXPORT: "1",
  NEXT_PUBLIC_BASE_PATH: process.env.NEXT_PUBLIC_BASE_PATH ?? "/empadas-previews/lena",
  CATALOG_ENV: process.env.CATALOG_ENV ?? "preview",
  // Build separado para não pisar no .next do build normal.
  NEXT_DIST_DIR: process.env.NEXT_DIST_DIR ?? ".next-static",
};
rmSync(path.join(root, "out"), { recursive: true, force: true });
rmSync(path.join(root, env.NEXT_DIST_DIR), { recursive: true, force: true });

const r = spawnSync("npx", ["next", "build"], { cwd: root, env, stdio: "inherit", shell: true });
if (r.status !== 0) process.exit(r.status ?? 1);

// Com distDir customizado o Next exporta para dentro dele; publicamos sempre de apps/storefront/out.
const exported = path.join(root, env.NEXT_DIST_DIR);
if (!existsSync(path.join(exported, "index.html"))) {
  console.error("Exportação não encontrada em " + exported);
  process.exit(1);
}
cpSync(exported, path.join(root, "out"), {
  recursive: true,
  filter: (src) => !/[\\/](cache|diagnostics)([\\/]|$)/.test(src),
});
console.log("Exportação estática pronta em apps/storefront/out (basePath " + (env.NEXT_PUBLIC_BASE_PATH || "/") + ").");
