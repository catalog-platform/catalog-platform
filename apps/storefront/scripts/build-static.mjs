// Gera apps/storefront/out (HTML estático) para publicar em subcaminho, ex.: GitHub Pages.
// Variáveis: NEXT_PUBLIC_BASE_PATH (padrão /empadas-previews/lena), CATALOG_ENV (padrão preview),
// SITE_CONFIG_PATH (padrão: config demo). Funciona em Windows, macOS e Linux.
// CATALOG_ENV=production continua exigindo config publicável: com a demo, o build falha.
import { spawnSync } from "node:child_process";
import { copyFileSync, cpSync, existsSync, readdirSync, renameSync, rmSync } from "node:fs";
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

// Em modo export o Next compila em .next e usa NEXT_DIST_DIR só como pasta da exportação. Sem cuidado, este build
// (com basePath e trailingSlash) sobrescreveria o build normal e o E2E serviria links com /empadas-previews/lena.
// Por isso o .next normal é guardado antes e restaurado depois, sucesso ou falha.
const normal = path.join(root, ".next");
const parked = path.join(root, ".next-normal-guardado");
rmSync(parked, { recursive: true, force: true });
const hadNormal = existsSync(normal);
if (hadNormal) renameSync(normal, parked);
let status = 1;
try {
  status = buildAndExport();
} finally {
  rmSync(normal, { recursive: true, force: true });
  if (hadNormal) renameSync(parked, normal);
}
process.exit(status);

function buildAndExport() {
  const r = spawnSync("npx", ["next", "build"], { cwd: root, env, stdio: "inherit", shell: true });
  if (r.status !== 0) return r.status ?? 1;

  // Com distDir customizado o Next exporta para dentro dele; publicamos sempre de apps/storefront/out.
  const exported = path.join(root, env.NEXT_DIST_DIR);
  if (!existsSync(path.join(exported, "index.html"))) {
    console.error("Exportação não encontrada em " + exported);
    return 1;
  }
  cpSync(exported, path.join(root, "out"), {
    recursive: true,
    filter: (src) => !/[\\/](cache|diagnostics)([\\/]|$)/.test(src),
  });
  console.log("Arquivos de prefetch duplicados com o nome esperado: " + aliasPrefetchFiles(path.join(root, "out")));
  console.log("Exportação estática pronta em apps/storefront/out (basePath " + (env.NEXT_PUBLIC_BASE_PATH || "/") + ").");
  return 0;
}

// O Next 16 pede, no prefetch, "__next.<rota>.__PAGE__.txt", mas o export grava "__next.<rota>/__PAGE__.txt".
// Copiamos cada arquivo para o nome pedido (mesmo conteúdo) e o prefetch deixa de dar 404 em hospedagem estática.
function aliasPrefetchFiles(dir) {
  let count = 0;
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (!entry.isDirectory()) continue;
    const full = path.join(dir, entry.name);
    if (entry.name.startsWith("__next.")) {
      for (const file of readdirSync(full, { withFileTypes: true })) {
        if (file.isFile() && file.name.endsWith(".txt")) {
          copyFileSync(path.join(full, file.name), path.join(dir, entry.name + "." + file.name));
          count++;
        }
      }
    } else if (entry.name !== "_next") {
      count += aliasPrefetchFiles(full);
    }
  }
  return count;
}
