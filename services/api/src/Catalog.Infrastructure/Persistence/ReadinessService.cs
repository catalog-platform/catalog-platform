using Catalog.Application.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Catalog.Infrastructure.Persistence;

/// <summary>/health/ready: banco, migrations e papel (as DUAS conexões). Nunca fica pronto sem banco configurado.</summary>
public sealed class ReadinessService(IServiceProvider services, IConfiguration configuration, ILogger<ReadinessService> logger) : IReadinessService
{
    public async Task<ReadinessReport> CheckAsync(CancellationToken cancellationToken)
    {
        if (!DatabaseRegistration.IsConfigured(configuration))
        {
            logger.LogWarning("Banco não configurado (ConnectionStrings:CatalogApp/CatalogAuth): API não está pronta.");
            return new ReadinessReport(false, false, false);
        }

        var app = services.GetRequiredKeyedService<NpgsqlDataSource>(DatabaseConnectionNames.App);
        var auth = services.GetRequiredKeyedService<NpgsqlDataSource>(DatabaseConnectionNames.Auth);

        var database = false;
        var migrations = false;
        var role = false;
        try
        {
            await using (var ping = app.CreateCommand("SELECT 1"))
            {
                await ping.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }

            database = true;
            migrations = await MigrationsAppliedAsync(app, cancellationToken).ConfigureAwait(false);
            var appRole = await DatabaseRoleChecker.CheckAsync(app, cancellationToken).ConfigureAwait(false);
            var authRole = await DatabaseRoleChecker.CheckAsync(auth, cancellationToken).ConfigureAwait(false);
            role = appRole.IsSafe && authRole.IsSafe;
            if (!role)
            {
                logger.LogError("Papel de banco inseguro: app: {App}; auth: {Auth}", appRole.Describe(), authRole.Describe());
            }
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            logger.LogError(ex, "Falha na checagem de prontidão do banco.");
        }

        return new ReadinessReport(database, migrations, role);
    }

    private static async Task<bool> MigrationsAppliedAsync(NpgsqlDataSource app, CancellationToken cancellationToken)
    {
        var applied = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            await using var command = app.CreateCommand("""SELECT "MigrationId" FROM "__EFMigrationsHistory" """);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applied.Add(reader.GetString(0));
            }
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return false;
        }

        return DatabaseMigrator.ExpectedMigrationIds().All(applied.Contains);
    }
}
