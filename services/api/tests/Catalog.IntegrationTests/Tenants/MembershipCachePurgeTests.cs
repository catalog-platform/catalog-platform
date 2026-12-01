using System.Diagnostics;
using System.Net;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Catalog.IntegrationTests.Tenants.TenantHarness;

namespace Catalog.IntegrationTests.Tenants;

/// <summary>
/// Membership desativada ou tenant suspenso: acesso negado em ≤ 1 s na instância que recebe o NOTIFY (listener em conexão direta,
/// escrita pelo banco) e em ≤ 60 s sem NOTIFY (TTL do cache, FakeTimeProvider).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class MembershipCachePurgeTests(DatabaseFixture db)
{
    private static async Task<(HttpStatusCode Status, TimeSpan Elapsed)> UntilDeniedAsync(Browser browser, TimeSpan limit)
    {
        var watch = Stopwatch.StartNew();
        HttpStatusCode last;
        do
        {
            last = (await browser.MembersAsync()).StatusCode;
            if (last != HttpStatusCode.OK)
            {
                break;
            }

            await Task.Delay(20);
        }
        while (watch.Elapsed < limit);
        return (last, watch.Elapsed);
    }

    /// <summary>Duas instâncias, cache quente nas duas, mudança feita DIRETO no banco (NOTIFY do trigger): quem recebe é a instância 2.</summary>
    private async Task<(AuthApiFactory One, AuthApiFactory Two, World World, Browser OnTwo, Person Editor)> ArrangeAsync()
    {
        var one = WithListener(db);
        var two = WithListener(db);
        var w = await CreateWorldAsync(one, db);
        var editor = await CreateMemberAsync(one, db, w.TenantA, "editor");
        var onOne = await LoginAsync(one, editor);
        var onTwo = onOne.CloneWithCookies(two.CreateClient(NoCookies));
        Assert.Equal(HttpStatusCode.OK, (await onOne.MembersAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await onTwo.MembersAsync()).StatusCode); // cache quente na instância 2
        await Task.Delay(500); // listener da instância 2 já escutando
        return (one, two, w, onTwo, editor);
    }

    [Fact]
    public async Task Membership_desativada_nega_em_ate_1s_na_instancia_que_recebe_o_NOTIFY()
    {
        var (one, two, w, onTwo, editor) = await ArrangeAsync();
        await using (one)
        await using (two)
        {
            await AuthHarness.ExecAsync(db, "UPDATE tenant_membership SET status = 'disabled' WHERE tenant_id = @t AND user_id = @u", ("t", w.TenantA), ("u", editor.Id));

            var (status, elapsed) = await UntilDeniedAsync(onTwo, TimeSpan.FromSeconds(1));
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.True(elapsed <= TimeSpan.FromSeconds(1), $"negou em {elapsed.TotalMilliseconds:F0} ms");
            Assert.Equal("TENANT_NOT_FOUND", await Browser.ErrorCodeAsync(await onTwo.MembersAsync()));
        }
    }

    [Fact]
    public async Task Tenant_suspenso_nega_em_ate_1s_e_reativado_volta_pelo_mesmo_NOTIFY()
    {
        var (one, two, w, onTwo, _) = await ArrangeAsync();
        await using (one)
        await using (two)
        {
            await AuthHarness.ExecAsync(db, "UPDATE tenant SET status = 'suspended' WHERE id = @t", ("t", w.TenantA));
            var (status, elapsed) = await UntilDeniedAsync(onTwo, TimeSpan.FromSeconds(1));
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.True(elapsed <= TimeSpan.FromSeconds(1), $"negou em {elapsed.TotalMilliseconds:F0} ms");

            await AuthHarness.ExecAsync(db, "UPDATE tenant SET status = 'active' WHERE id = @t", ("t", w.TenantA));
            Assert.True(await Http.UntilAsync(async () => (await onTwo.MembersAsync()).StatusCode == HttpStatusCode.OK, TimeSpan.FromSeconds(1)));
        }
    }

    [Fact]
    public async Task Mudanca_feita_pela_propria_API_purga_na_hora_mesmo_sem_listener()
    {
        await using var factory = new AuthApiFactory(db); // listener desligado: vale a purga local
        var w = await CreateWorldAsync(factory, db);
        var editor = await CreateMemberAsync(factory, db, w.TenantA, "editor");
        var ownerA = await LoginAsync(factory, w.OwnerA);
        var editorBrowser = await LoginAsync(factory, editor);
        Assert.Equal(HttpStatusCode.OK, (await editorBrowser.MembersAsync()).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ownerA.SendAsync(HttpMethod.Delete, $"/api/v1/tenant/members/{editor.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await editorBrowser.MembersAsync()).StatusCode); // sem esperar, sem avançar o relógio
    }

    [Fact]
    public async Task Sem_NOTIFY_a_negacao_vale_em_ate_60s_com_FakeTimeProvider()
    {
        await using var factory = new AuthApiFactory(db); // sem listener: só o TTL
        var w = await CreateWorldAsync(factory, db);
        var editor = await CreateMemberAsync(factory, db, w.TenantA, "editor");
        var browser = await LoginAsync(factory, editor);
        Assert.Equal(HttpStatusCode.OK, (await browser.MembersAsync()).StatusCode);

        await AuthHarness.ExecAsync(db, "UPDATE tenant_membership SET status = 'disabled' WHERE tenant_id = @t AND user_id = @u", ("t", w.TenantA), ("u", editor.Id));

        Assert.Equal(HttpStatusCode.OK, (await browser.MembersAsync()).StatusCode); // dentro do TTL o cache ainda vale (é o teto aceito)
        factory.Time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(HttpStatusCode.OK, (await browser.MembersAsync()).StatusCode);
        factory.Time.Advance(TimeSpan.FromSeconds(2)); // 61 s
        Assert.Equal(HttpStatusCode.NotFound, (await browser.MembersAsync()).StatusCode);

        // o mesmo vale para tenant suspenso
        var editor2 = await CreateMemberAsync(factory, db, w.TenantB, "editor");
        var browser2 = await LoginAsync(factory, editor2);
        Assert.Equal(HttpStatusCode.OK, (await browser2.MembersAsync()).StatusCode);
        await AuthHarness.ExecAsync(db, "UPDATE tenant SET status = 'suspended' WHERE id = @t", ("t", w.TenantB));
        factory.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(HttpStatusCode.NotFound, (await browser2.MembersAsync()).StatusCode);
    }

    [Fact]
    public async Task Mudanca_de_membership_nao_recarrega_o_snapshot_de_hosts_mas_a_de_tenant_recarrega()
    {
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();
        var tenant = await PublicDb.CreateTenantAsync(db);
        var key = await PublicDb.CreateServiceClientAsync(db);
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host));
        var loads = -1;
        while (loads != factory.Source!.Loads) // espera as cargas de partida/listener assentarem
        {
            loads = factory.Source.Loads;
            await Task.Delay(600);
        }

        var person = Guid.NewGuid();
        await AuthHarness.ExecAsync(db, "INSERT INTO app_user (id, user_name, normalized_user_name, email, email_normalized) VALUES (@i, @e, @e, @e, @e)", ("i", person), ("e", $"{person:N}@example.test"));
        await AuthHarness.ExecAsync(db, "INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'editor')", ("t", tenant.Id), ("u", person));
        await Task.Delay(700);
        Assert.Equal(loads, factory.Source.Loads); // membership: nenhuma recarga do snapshot

        await PublicDb.SetTenantStatusAsync(db, tenant.Id, "suspended");
        Assert.True(await Http.UntilAsync(() => Task.FromResult(factory.Source.Loads > loads), TimeSpan.FromSeconds(2)));
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, tenant.Host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Trigger_de_membership_emite_NOTIFY_com_kind_membership_na_mesma_transacao()
    {
        var w = Guid.NewGuid();
        await AuthHarness.ExecAsync(db, "INSERT INTO tenant (id, slug, display_name) VALUES (@i, @s, 'Loja')", ("i", w), ("s", PublicDb.Unique("n")));
        var person = Guid.NewGuid();
        await AuthHarness.ExecAsync(db, "INSERT INTO app_user (id, user_name, normalized_user_name, email, email_normalized) VALUES (@i, @e, @e, @e, @e)", ("i", person), ("e", $"{person:N}@example.test"));

        await using var listener = new NpgsqlConnection(db.ConnectionString("catalog_app", Route.Direct));
        await listener.OpenAsync();
        var payloads = new System.Collections.Concurrent.ConcurrentQueue<string>();
        // o banco é compartilhado com outros testes: só interessam os avisos DESTE tenant
        listener.Notification += (_, e) =>
        {
            if (e.Payload.Contains(w.ToString(), StringComparison.Ordinal))
            {
                payloads.Enqueue(e.Payload);
            }
        };
        await using (var listen = new NpgsqlCommand("LISTEN tenant_changed", listener))
        {
            await listen.ExecuteNonQueryAsync();
        }

        static bool IsMembershipPayload(string payload) => payload.Contains("membership", StringComparison.Ordinal);

        await using var admin = db.AdminSource();
        await using (var connection = await admin.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using var insert = new NpgsqlCommand("INSERT INTO tenant_membership (tenant_id, user_id, role) VALUES (@t, @u, 'editor')", connection, transaction);
            insert.Parameters.AddWithValue("t", w);
            insert.Parameters.AddWithValue("u", person);
            await insert.ExecuteNonQueryAsync();
            await listener.WaitAsync(TimeSpan.FromMilliseconds(400)); // dá tempo de um aviso (indevido) chegar antes do COMMIT
            Assert.DoesNotContain(payloads, IsMembershipPayload); // NOTIFY só sai no COMMIT
            await transaction.CommitAsync();
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!payloads.Any(IsMembershipPayload) && watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            await listener.WaitAsync(TimeSpan.FromMilliseconds(250));
        }

        var payload = Assert.Single(payloads, IsMembershipPayload);
        var json = System.Text.Json.Nodes.JsonNode.Parse(payload)!;
        Assert.Equal(w.ToString(), (string?)json["tenantId"]);
        Assert.Equal("membership", (string?)json["kind"]);
        Assert.True(Catalog.Infrastructure.PublicSite.TenantSnapshotService.IsMembershipOnly(payload));
    }
}
