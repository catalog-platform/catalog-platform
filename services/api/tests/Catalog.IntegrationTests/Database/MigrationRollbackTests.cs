using Catalog.Infrastructure.Persistence;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>Rollback da S1: o script reverso da 0001 é executado de verdade (banco próprio) e a 0001 reaplica depois.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MigrationRollbackTests(DatabaseFixture db)
{
    private static async Task<(long Tables, long Functions, long Policies)> CountsAsync(NpgsqlDataSource admin)
    {
        await using var command = admin.CreateCommand("""
            SELECT (SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory'),
                   (SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'app'),
                   (SELECT count(*) FROM pg_policies)
            """);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    [Fact]
    public async Task Script_reverso_remove_tudo_da_0001_e_a_migration_reaplica_limpa()
    {
        const string database = "catalog_rollback";
        await db.CreateDatabaseAsync(database);
        await db.BootstrapDatabaseAsync(database);
        var migrator = db.ConnectionString("catalog_migrator", Route.Direct, database: database);
        await using var admin = db.AdminSource(database);

        await DatabaseMigrator.MigrateAsync(migrator, null, CancellationToken.None);
        var up = await CountsAsync(admin);
        Assert.Equal(15L, up.Tables);
        Assert.Equal(7L, up.Functions); // 4 de contexto + accept_invitation + request_grant + grant_status_guard
        Assert.Equal(18L, up.Policies);

        await DatabaseMigrator.MigrateAsync(migrator, "0", CancellationToken.None);
        Assert.Equal((0L, 0L, 0L), await CountsAsync(admin));

        await DatabaseMigrator.MigrateAsync(migrator, null, CancellationToken.None);
        Assert.Equal(up, await CountsAsync(admin));
    }
}
