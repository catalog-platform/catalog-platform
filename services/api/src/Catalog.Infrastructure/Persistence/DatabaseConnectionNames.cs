namespace Catalog.Infrastructure.Persistence;

/// <summary>Nomes das connection strings. Valores vêm de configuração/ambiente (ConnectionStrings__CatalogApp), nunca do git.</summary>
public static class DatabaseConnectionNames
{
    public const string App = "CatalogApp";
    public const string Auth = "CatalogAuth";
    public const string Migrator = "CatalogMigrator";
}
