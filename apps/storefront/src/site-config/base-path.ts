/**
 * Exportação estática em subcaminho (GitHub Pages): NEXT_PUBLIC_BASE_PATH é definido no build.
 * Next prefixa sozinho `next/link`, fontes e scripts; arquivos de public/ usados fora de `next/link`
 * (logo sem otimização, ícone nos metadados) precisam do prefixo explícito, feito aqui.
 */
export const BASE_PATH = process.env.NEXT_PUBLIC_BASE_PATH ?? "";
export const IS_STATIC_EXPORT = process.env.NEXT_PUBLIC_STATIC_EXPORT === "1";

/** Caminho interno ("/brand/x.webp") com o prefixo do subcaminho; URLs https:// passam intactas. */
export function publicUrl(path: string): string {
  return path.startsWith("/") && !path.startsWith("//") ? `${BASE_PATH}${path}` : path;
}
