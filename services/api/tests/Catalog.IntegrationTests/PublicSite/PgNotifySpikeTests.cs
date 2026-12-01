using System.Text.Json.Nodes;
using Catalog.Application.PublicSite;
using Catalog.IntegrationTests.Database;
using Npgsql;

namespace Catalog.IntegrationTests.PublicSite;

/// <summary>
/// SPIKE R15 (ADR-0003 c): um pg_notify emitido por conexão POOLED (PgBouncer em modo transação) é entregue a listeners
/// em conexão direta? Cada teste registra o resultado real. Limite: PgBouncer 1.24.1 do Testcontainers; o pooler real do
/// Neon NÃO foi exercitado (staging não existe).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class PgNotifySpikeTests(DatabaseFixture db)
{
    private sealed class Listener : IAsyncDisposable
    {
        private readonly NpgsqlConnection _connection;
        private readonly List<string> _payloads = [];
        private readonly Lock _gate = new();
        private readonly CancellationTokenSource _stop = new();
        private Task? _pump;

        public Listener(string connectionString) => _connection = new NpgsqlConnection(connectionString);

        public IReadOnlyList<string> Payloads
        {
            get
            {
                lock (_gate)
                {
                    return [.. _payloads];
                }
            }
        }

        public async Task StartAsync()
        {
            await _connection.OpenAsync();
            _connection.Notification += (_, e) =>
            {
                lock (_gate)
                {
                    _payloads.Add(e.Payload);
                }
            };
            await using var listen = new NpgsqlCommand("LISTEN tenant_changed", _connection);
            await listen.ExecuteNonQueryAsync();
            _pump = Task.Run(async () =>
            {
                try
                {
                    while (!_stop.IsCancellationRequested)
                    {
                        await _connection.WaitAsync(_stop.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                    // fim
                }
            });
        }

        public async Task<bool> WaitForAsync(Func<string, bool> match, TimeSpan timeout) =>
            await Http.UntilAsync(() => Task.FromResult(Payloads.Any(match)), timeout, 10);

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            if (_pump is not null)
            {
                await _pump;
            }

            await _connection.DisposeAsync();
            _stop.Dispose();
        }
    }

    private Task<Listener> StartListenerAsync() => StartAsync(db.AppConnectionString(Route.Direct));

    private static async Task<Listener> StartAsync(string connectionString)
    {
        var listener = new Listener(connectionString);
        await listener.StartAsync();
        return listener;
    }

    [Fact]
    public async Task Spike_pg_notify_emitido_por_conexao_pooled_em_autocommit_e_entregue_ao_listener_direto()
    {
        await using var listener = await StartListenerAsync();
        var marker = $"spike-autocommit-{Guid.NewGuid():N}";

        await using (var pooled = db.AppSource(Route.PgBouncer))
        await using (var command = pooled.CreateCommand("SELECT pg_notify('tenant_changed', @p)"))
        {
            command.Parameters.AddWithValue("p", marker);
            await command.ExecuteScalarAsync();
        }

        Assert.True(await listener.WaitForAsync(p => p == marker, TimeSpan.FromSeconds(2)), "NOTIFY pooled (autocommit) NÃO entregue");
    }

    [Fact]
    public async Task Spike_pg_notify_dentro_de_transacao_pooled_so_e_entregue_no_commit_e_nunca_no_rollback()
    {
        await using var listener = await StartListenerAsync();
        var committed = $"spike-commit-{Guid.NewGuid():N}";
        var rolled = $"spike-rollback-{Guid.NewGuid():N}";

        await using var pooled = db.AppSource(Route.PgBouncer, maxPool: 1);
        await using (var connection = await pooled.OpenConnectionAsync())
        {
            await using var tx = await connection.BeginTransactionAsync();
            await using (var command = new NpgsqlCommand("SELECT pg_notify('tenant_changed', @p)", connection, tx))
            {
                command.Parameters.AddWithValue("p", rolled);
                await command.ExecuteScalarAsync();
            }

            await tx.RollbackAsync();
        }

        await using (var connection = await pooled.OpenConnectionAsync())
        {
            await using var tx = await connection.BeginTransactionAsync();
            await using (var command = new NpgsqlCommand("SELECT pg_notify('tenant_changed', @p)", connection, tx))
            {
                command.Parameters.AddWithValue("p", committed);
                await command.ExecuteScalarAsync();
            }

            Assert.DoesNotContain(committed, listener.Payloads); // antes do commit: nada
            await tx.CommitAsync();
        }

        Assert.True(await listener.WaitForAsync(p => p == committed, TimeSpan.FromSeconds(2)), "NOTIFY pooled (commit) NÃO entregue");
        await Task.Delay(300);
        Assert.DoesNotContain(rolled, listener.Payloads);
    }

    [Fact]
    public async Task Spike_notify_disparado_por_trigger_em_escrita_pooled_chega_com_payload_esperado_e_dentro_de_8KB()
    {
        await using var listener = await StartListenerAsync();
        var tenant = await PublicDb.CreateTenantAsync(db, domainStatus: "pending", route: Route.PgBouncer);

        // criação do tenant e do domínio já notificou; agora a verificação do domínio
        await PublicDb.SetDomainStatusAsync(db, tenant.Host, "verified", Route.PgBouncer);
        await PublicDb.SetTenantStatusAsync(db, tenant.Id, "suspended", Route.PgBouncer);

        Assert.True(await listener.WaitForAsync(p => p.Contains(tenant.Host, StringComparison.Ordinal), TimeSpan.FromSeconds(2)));
        Assert.True(await listener.WaitForAsync(
            p => p.Contains(tenant.Id.ToString(), StringComparison.Ordinal) && JsonNode.Parse(p)!["hosts"] is JsonArray { Count: 0 },
            TimeSpan.FromSeconds(2)));
        var domainPayload = JsonNode.Parse(listener.Payloads.First(p => p.Contains(tenant.Host, StringComparison.Ordinal)))!;
        Assert.Equal(tenant.Id.ToString(), (string?)domainPayload["tenantId"]);
        Assert.Equal(tenant.Host, (string?)domainPayload["hosts"]![0]);
        Assert.All(listener.Payloads, p => Assert.True(System.Text.Encoding.UTF8.GetByteCount(p) <= 8000));
    }

    [Fact]
    public async Task Spike_mudanca_de_service_client_notifica_all_true()
    {
        await using var listener = await StartListenerAsync();

        await PublicDb.CreateServiceClientAsync(db);

        Assert.True(await listener.WaitForAsync(p => p == "{\"all\":true}", TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Spike_transacao_revertida_nao_emite_notify()
    {
        await using var listener = await StartListenerAsync();
        var slug = PublicDb.Unique("rb");
        var rolledBack = Guid.NewGuid();
        await using (var source = db.Source("catalog_migrator", Route.PgBouncer))
        await using (var connection = await source.OpenConnectionAsync())
        {
            await using var tx = await connection.BeginTransactionAsync();
            await using (var insert = new NpgsqlCommand("INSERT INTO tenant (id, slug, display_name) VALUES (@id, @s, 'x')", connection, tx))
            {
                insert.Parameters.AddWithValue("id", rolledBack);
                insert.Parameters.AddWithValue("s", slug);
                await insert.ExecuteNonQueryAsync();
            }

            await tx.RollbackAsync();
        }

        await Task.Delay(500);
        Assert.DoesNotContain(listener.Payloads, p => p.Contains(rolledBack.ToString(), StringComparison.Ordinal)); // nada vazou do rollback
    }

    [Fact]
    public async Task Spike_listener_via_PgBouncer_transaction_mode_NAO_e_suportado_registro_do_comportamento()
    {
        // Registro (não é aceite): LISTEN no endpoint pooled liga a sessão a um backend que o pooler devolve a outros
        // clientes; por isso o listener usa conexão DIRETA (CatalogAppDirect). Aqui só medimos, sem afirmar entrega.
        await using var listener = await StartAsync(db.AppConnectionString(Route.PgBouncer));
        var marker = $"via-bouncer-{Guid.NewGuid():N}";
        await using (var direct = db.AppSource(Route.Direct))
        await using (var command = direct.CreateCommand("SELECT pg_notify('tenant_changed', @p)"))
        {
            command.Parameters.AddWithValue("p", marker);
            await command.ExecuteScalarAsync();
        }

        var delivered = await listener.WaitForAsync(p => p == marker, TimeSpan.FromSeconds(2));
        Console.WriteLine($"SPIKE: listener atras do PgBouncer (transaction) recebeu o NOTIFY direto: {delivered}");
        Assert.True(true);
    }

    [Fact]
    public async Task Migration_0002_service_client_exige_hash_de_32_bytes_nome_ambiente_unicos_e_catalog_app_segue_so_leitura()
    {
        await using var migrator = db.Source("catalog_migrator", Route.Direct);
        var sha = ServiceKeys.Hash("x");

        async Task<string?> StateAsync(string sql, params (string, object)[] parameters)
        {
            try
            {
                await using var command = migrator.CreateCommand(sql);
                foreach (var (name, value) in parameters)
                {
                    command.Parameters.AddWithValue(name, value);
                }

                await command.ExecuteNonQueryAsync();
                return null;
            }
            catch (PostgresException ex)
            {
                return ex.SqlState;
            }
        }

        var name = PublicDb.Unique("c");
        Assert.Equal("23514", await StateAsync("INSERT INTO service_client (name, environment, key_hash_1) VALUES (@n, 'e', @h)", ("n", name), ("h", new byte[31])));
        Assert.Equal("23514", await StateAsync("INSERT INTO service_client (name, environment, key_hash_1, key_hash_2) VALUES (@n, 'e', @h, @h)", ("n", name), ("h", sha)));
        Assert.Null(await StateAsync("INSERT INTO service_client (name, environment, key_hash_1) VALUES (@n, 'e', @h)", ("n", name), ("h", sha)));
        Assert.Equal("23505", await StateAsync("INSERT INTO service_client (name, environment, key_hash_1) VALUES (@n, 'e', @h)", ("n", name), ("h", ServiceKeys.Hash("y"))));
        Assert.Equal("23514", await StateAsync("INSERT INTO tenant (slug, display_name, publication_version) VALUES (@n, 'x', 0)", ("n", PublicDb.Unique("p"))));

        // catalog_app segue sem escrita em tenant/tenant_domain/service_client (nada da S1 foi enfraquecido pela 0002)
        await using var app = db.AppSource(Route.Direct);
        foreach (var sql in new[]
        {
            "UPDATE tenant SET publication_version = 99",
            "INSERT INTO tenant_domain (tenant_id, hostname) VALUES (gen_random_uuid(), 'x.test')",
            "UPDATE service_client SET status = 'disabled'",
            "DELETE FROM service_client",
        })
        {
            await using var command = app.CreateCommand(sql);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal("42501", ex.SqlState);
        }
    }
}
