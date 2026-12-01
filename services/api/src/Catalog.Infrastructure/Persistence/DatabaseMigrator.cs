using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Catalog.Infrastructure.Persistence;

/// <summary>Aplica migrations como catalog_migrator (conexão DIRETA, nunca pooler; ADR-0003 d).</summary>
public static class DatabaseMigrator
{
    public static async Task MigrateAsync(string migratorConnectionString, string? targetMigration, CancellationToken cancellationToken)
    {
        await using var context = CreateContext(migratorConnectionString);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(targetMigration, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ids de migration que o código espera ver aplicados.</summary>
    public static IReadOnlyList<string> ExpectedMigrationIds()
    {
        using var context = CreateContext("Host=unused");
        return [.. context.GetService<IMigrationsAssembly>().Migrations.Keys.Order(StringComparer.Ordinal)];
    }

    private static CatalogMigrationsContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<CatalogMigrationsContext>()
            .UseNpgsql(new NpgsqlConnectionStringBuilder(connectionString).ConnectionString)
            .Options;
        return new CatalogMigrationsContext(options);
    }
}
