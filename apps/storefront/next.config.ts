import type { NextConfig } from "next";

// Exportação estática (GitHub Pages): `npm run build:static` liga STATIC_EXPORT e define o subcaminho.
const isExport = process.env.STATIC_EXPORT === "1";
const basePath = process.env.NEXT_PUBLIC_BASE_PATH || "";
if (basePath && !/^\/[A-Za-z0-9._~/-]*[A-Za-z0-9._~-]$/.test(basePath)) {
  throw new Error(`NEXT_PUBLIC_BASE_PATH inválido (${basePath}): use /subcaminho, sem barra final.`);
}

const nextConfig: NextConfig = {
  poweredByHeader: false,
  // Evita que `next dev` gere/atualize um AGENTS.md próprio; as regras do projeto ficam no AGENTS.md da raiz.
  agentRules: false,
  // E2E builda uma segunda config (fixture com produtos) em outro diretório, sem pisar no build principal.
  distDir: process.env.NEXT_DIST_DIR ?? ".next",
  ...(basePath ? { basePath, assetPrefix: basePath } : {}),
  env: { NEXT_PUBLIC_STATIC_EXPORT: isExport ? "1" : "" },
  ...(isExport ? { output: "export" as const, trailingSlash: true, images: { unoptimized: true } } : {}),
};

export default nextConfig;
