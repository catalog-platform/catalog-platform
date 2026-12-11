// Arquivos de public/ que pertencem a UM tenant. O export estático de um tenant nunca leva os arquivos dos outros
// (isolamento de cliente: o preview público de um não pode servir selo, fotos ou nome do outro).
export const OWNED_PUBLIC = {
  empadas: ["brand"],
  nicoleli: ["fotos/nicoleli"],
};
/** Caminhos de public/ de TODOS os outros tenants (a excluir do export de `tenant`). */
export function foreignPaths(tenant) {
  return Object.entries(OWNED_PUBLIC)
    .filter(([name]) => name !== tenant)
    .flatMap(([, paths]) => paths);
}
