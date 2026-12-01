using System.Data;
using Catalog.Application.PublicSite;
using Catalog.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Catalog.Infrastructure.PublicSite;

/// <summary>
/// Lê o snapshot como catalog_app (GRANT SELECT em tenant, tenant_domain e service_client da 0001), SEM contexto de
/// tenant: são tabelas sem RLS. Uma transação REPEATABLE READ somente leitura dá um corte consistente das duas leituras.
/// </summary>
public sealed class NpgsqlTenantDirectorySource(IServiceProvider services) : ITenantDirectorySource
{
    private const string DomainsSql = """
        SELECT d.hostname, t.id, t.slug, t.publication_version
          FROM tenant_domain d
          JOIN tenant t ON t.id = d.tenant_id
         WHERE d.status = 'verified' AND t.status = 'active'
        """;

    private const string ClientsSql = "SELECT id, key_hash_1, key_hash_2 FROM service_client WHERE status = 'active'";

    public async Task<DirectoryData> LoadAsync(CancellationToken cancellationToken)
    {
        // Resolução preguiçosa: sem connection string a API sobe (503 no endpoint) em vez de falhar na construção.
        var dataSource = services.GetRequiredKeyedService<NpgsqlDataSource>(DatabaseConnectionNames.App);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var domains = new List<TenantDomainRow>();
        await using (var command = new NpgsqlCommand(DomainsSql, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                domains.Add(new TenantDomainRow(reader.GetString(0), reader.GetGuid(1), reader.GetString(2), reader.GetInt64(3)));
            }
        }

        var clients = new List<ServiceClientRow>();
        await using (var command = new NpgsqlCommand(ClientsSql, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                clients.Add(new ServiceClientRow(
                    reader.GetGuid(0),
                    reader.GetFieldValue<byte[]>(1),
                    reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2)));
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new DirectoryData(domains, clients);
    }
}
