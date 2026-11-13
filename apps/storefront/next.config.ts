import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  poweredByHeader: false,
  // Evita que `next dev` gere/atualize um AGENTS.md próprio; as regras do projeto ficam no AGENTS.md da raiz.
  agentRules: false,
};

export default nextConfig;
