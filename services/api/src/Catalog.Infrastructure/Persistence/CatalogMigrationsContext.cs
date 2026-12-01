using Microsoft.EntityFrameworkCore;

namespace Catalog.Infrastructure.Persistence;

/// <summary>
/// Contexto só de migrations (executado como catalog_migrator, conexão direta). Sem entidades: o esquema é
/// definido em SQL versionado (RLS, funções e GRANTs não cabem no modelo do EF).
/// </summary>
public sealed class CatalogMigrationsContext(DbContextOptions<CatalogMigrationsContext> options) : DbContext(options);
