export type CatalogEnv = "production" | "preview";

/**
 * Falha fechado: em build/execução de produção do Next, CATALOG_ENV precisa ser
 * declarado como "production" ou "preview". Valor ausente ou desconhecido lança erro,
 * para nunca publicar demonstração por engano. Em `next dev`/testes assume "preview".
 */
export function resolveCatalogEnv(env: Record<string, string | undefined>): CatalogEnv {
  const value = env.CATALOG_ENV;
  if (value === "production" || value === "preview") return value;
  if (value === undefined && env.NODE_ENV !== "production") return "preview";
  throw new Error(
    `CATALOG_ENV inválido (${value ?? "ausente"}). Defina CATALOG_ENV=production ou CATALOG_ENV=preview explicitamente.`,
  );
}
