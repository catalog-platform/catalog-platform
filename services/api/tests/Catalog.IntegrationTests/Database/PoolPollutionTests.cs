using System.Diagnostics;
using Catalog.Application.Persistence;
using Npgsql;
using Xunit.Abstractions;

namespace Catalog.IntegrationTests.Database;

/// <summary>
/// S1 item 2 (I9): 200 requisições alternando A/B/sem contexto com Maximum Pool Size=1, em sequência e em 8 paralelas,
/// direto e via PgBouncer (transaction mode). O reset do Npgsql fica DESLIGADO também no direto: só is_local protege.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class PoolPollutionTests(DatabaseFixture db, ITestOutputHelper output)
{
    private const int Requests = 200;

    public static TheoryData<Route, int> Cases => new()
    {
        { Route.Direct, 1 },
        { Route.Direct, 8 },
        { Route.PgBouncer, 1 },
        { Route.PgBouncer, 8 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Item2_200_requisicoes_alternadas_nao_vazam_contexto_nem_linhas(Route route, int workers)
    {
        var seed = db.Seed;
        await using var source = db.AppSource(route, maxPool: 1, noResetOnClose: true);
        var foreignRows = 0;
        var leakedSettings = 0;
        var wrongCounts = 0;
        var counts = new int[3];

        async Task RunAsync(int index)
        {
            // 0 = A, 1 = B, 2 = sem contexto (sem NENHUM set_config).
            var kind = index % 3;
            Interlocked.Increment(ref counts[kind]);
            await using var connection = await source.OpenConnectionAsync().ConfigureAwait(false);

            // Sonda: uma conexão que acabou de voltar do pool não pode trazer contexto da requisição anterior.
            // Sonda dos TRES GUCs do contexto (tenant, usuario e modo de acesso).
            var probe = await Db.ColumnAsync<string>(connection, null,
                "SELECT unnest(ARRAY[coalesce(current_setting('app.tenant_id', true), ''), coalesce(current_setting('app.user_id', true), ''), coalesce(current_setting('app.access_mode', true), '')])").ConfigureAwait(false);
            Assert.Equal(3, probe.Count);
            if (probe.Any(v => !string.IsNullOrEmpty(v)))
            {
                Interlocked.Increment(ref leakedSettings);
            }

            await using var transaction = await connection.BeginTransactionAsync().ConfigureAwait(false);
            Guid? expected = null;
            if (kind != 2)
            {
                expected = kind == 0 ? seed.TenantA : seed.TenantB;
                var context = new TenantContext(expected, kind == 0 ? seed.OwnerA : seed.OwnerB);
                await Catalog.Infrastructure.Persistence.TenantSession.ApplyAsync(connection, transaction, context, CancellationToken.None).ConfigureAwait(false);
            }

            var tenants = await Db.ColumnAsync<Guid>(connection, transaction, "SELECT tenant_id FROM audit_log UNION ALL SELECT tenant_id FROM tenant_membership").ConfigureAwait(false);
            Interlocked.Add(ref foreignRows, tenants.Count(t => t != expected));
            if ((expected is null && tenants.Count != 0) || (expected is not null && tenants.Count == 0))
            {
                Interlocked.Increment(ref wrongCounts);
            }

            await transaction.CommitAsync().ConfigureAwait(false);
        }

        var next = -1;
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            int i;
            while ((i = Interlocked.Increment(ref next)) < Requests)
            {
                await RunAsync(i).ConfigureAwait(false);
            }
        }))).ConfigureAwait(false);
        clock.Stop();

        output.WriteLine($"ITEM2 route={route} pool=1 workers={workers} requests={Requests} (A={counts[0]} B={counts[1]} semContexto={counts[2]}) " +
            $"linhasDeOutroTenant={foreignRows} contextoVazadoNaSonda={leakedSettings} contagensErradas={wrongCounts} tempoMs={clock.ElapsedMilliseconds}");

        Assert.Equal(Requests, counts.Sum());
        Assert.Equal(0, foreignRows);
        Assert.Equal(0, leakedSettings);
        Assert.Equal(0, wrongCounts);
    }
}
