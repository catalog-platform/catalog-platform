namespace Catalog.Infrastructure.Persistence;

/// <summary>Nomes das connection strings. Valores vêm de configuração/ambiente (ConnectionStrings__CatalogApp), nunca do git.</summary>
public static class DatabaseConnectionNames
{
    public const string App = "CatalogApp";
    public const string Auth = "CatalogAuth";

    /// <summary>catalog_app em conexão DIRETA (sem pooler): só o LISTEN usa. Opcional; sem ela o purge por NOTIFY fica desligado e vale a recarga periódica.</summary>
    public const string AppDirect = "CatalogAppDirect";
    public const string Migrator = "CatalogMigrator";
}
