using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Catalog.Infrastructure.Persistence;

/// <summary>
/// Recusa subir se alguma das conexões (app, auth) for de papel que ignora RLS (ADR-0003 d, N1a).
/// Sem connection string configurada não há o que checar aqui: o /health/ready fica vermelho.
/// </summary>
public sealed class DatabaseStartupGuard(IServiceProvider services, IConfiguration configuration, ILogger<DatabaseStartupGuard> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!DatabaseRegistration.IsConfigured(configuration))
        {
            logger.LogWarning("Banco não configurado: checagem de papel adiada; /health/ready ficará indisponível.");
            return;
        }

        foreach (var name in new[] { DatabaseConnectionNames.App, DatabaseConnectionNames.Auth })
        {
            var info = await DatabaseRoleChecker.CheckAsync(services.GetRequiredKeyedService<NpgsqlDataSource>(name), cancellationToken).ConfigureAwait(false);
            if (!info.IsSafe)
            {
                throw new InvalidOperationException($"Conexão '{name}' recusada: {info.Describe()}. O runtime não pode usar papel que ignore RLS.");
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
