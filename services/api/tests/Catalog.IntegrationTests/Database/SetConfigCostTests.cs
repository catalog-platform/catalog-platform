using System.Diagnostics;
using Catalog.Application.Persistence;
using Catalog.Infrastructure.Persistence;
using Xunit.Abstractions;

namespace Catalog.IntegrationTests.Database;

/// <summary>
/// S1 item 11: custo do set_config por transação (ADR d, critério de reversão: p50 &gt; +5 ms em 1.000 transações locais).
/// Mede transações idênticas (BEGIN; SELECT count(*) FROM audit_log; COMMIT) com e sem o contexto, intercaladas.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SetConfigCostTests(DatabaseFixture db, ITestOutputHelper output)
{
    private const int Transactions = 1000;
    private const int Warmup = 100;
    private const double ReversalThresholdMs = 5.0;

    public static TheoryData<Route> Routes => new() { Route.Direct, Route.PgBouncer };

    private static double Percentile(List<double> sorted, double p) => sorted[(int)Math.Floor((sorted.Count - 1) * p)];

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item11_set_config_adiciona_menos_de_5ms_no_p50_em_1000_transacoes(Route route)
    {
        await using var source = db.AppSource(route, maxPool: 4);
        var context = new TenantContext(db.Seed.TenantA, db.Seed.OwnerA);
        var baseline = new List<double>(Transactions);
        var withContext = new List<double>(Transactions);

        async Task<double> OneAsync(bool apply)
        {
            var started = Stopwatch.GetTimestamp();
            await using var connection = await source.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            if (apply)
            {
                await TenantSession.ApplyAsync(connection, transaction, context, CancellationToken.None);
            }

            await Db.ScalarAsync<long>(connection, transaction, "SELECT count(*) FROM audit_log");
            await transaction.CommitAsync();
            return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }

        for (var i = 0; i < Warmup; i++)
        {
            await OneAsync(false);
            await OneAsync(true);
        }

        for (var i = 0; i < Transactions; i++)
        {
            baseline.Add(await OneAsync(false));
            withContext.Add(await OneAsync(true));
        }

        baseline.Sort();
        withContext.Sort();
        var p50Delta = Percentile(withContext, 0.5) - Percentile(baseline, 0.5);
        output.WriteLine($"ITEM11 route={route} transacoes={Transactions} " +
            $"sem_contexto p50={Percentile(baseline, 0.5):F3}ms p95={Percentile(baseline, 0.95):F3}ms | " +
            $"com_set_config(x3) p50={Percentile(withContext, 0.5):F3}ms p95={Percentile(withContext, 0.95):F3}ms | " +
            $"acrescimo_p50={p50Delta:F3}ms (limite {ReversalThresholdMs}ms)");

        Assert.True(p50Delta <= ReversalThresholdMs, $"set_config acrescentou {p50Delta:F3} ms no p50 (limite {ReversalThresholdMs} ms): reverter a decisão do ADR (d).");
    }
}
