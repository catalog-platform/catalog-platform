import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  poweredByHeader: false,
  // Evita que `next dev` gere/atualize um AGENTS.md próprio; as regras do projeto ficam no AGENTS.md da raiz.
  agentRules: false,
  // E2E builda uma segunda config (fixture com produtos) em outro diretório, sem pisar no build principal.
  distDir: process.env.NEXT_DIST_DIR ?? ".next",
};

export default nextConfig;
