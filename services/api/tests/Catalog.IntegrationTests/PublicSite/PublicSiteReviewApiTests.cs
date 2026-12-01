using System.Net;
using Catalog.IntegrationTests.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Catalog.IntegrationTests.PublicSite;

/// <summary>Correções da revisão independente do PR #35: I1, I2, N5, N6, N7.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PublicSiteReviewApiTests(DatabaseFixture db)
{
    private sealed class ProductionFactory(string? clientIpHeader) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.UseEnvironment("Production");
            if (clientIpHeader is not null)
            {
                builder.UseSetting("Network:ClientIpHeader", clientIpHeader);
            }
        }
    }

    private static string? NoStore(HttpResponseMessage response) => response.Headers.CacheControl?.ToString();

    // ---- I1
    [Fact]
    public async Task I1_rajada_de_hosts_invalidos_e_desconhecidos_acima_de_PerClientPerMinute_nao_da_429_ao_host_legitimo()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var tenant = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db, new PublicApiOptions
        {
            Extra = { ["PublicSite:PerClientPerMinute"] = "30", ["PublicSite:UnknownHostPerClientPerMinute"] = "100000" },
        });
        using var client = factory.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 150; i++)
        {
            statuses.Add(await Http.StatusAsync(client, key, i % 2 == 0 ? $"aleatorio-{i}.example.test" : $"invalido,{i}"));
        }

        Assert.DoesNotContain((HttpStatusCode)429, statuses); // 150 > 30 e nenhum 429
        for (var i = 0; i < 30; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host));
        }

        Assert.Equal((HttpStatusCode)429, await Http.StatusAsync(client, key, tenant.Host)); // o limite do cliente continua valendo para hosts reais
    }

    // ---- R1
    [Fact]
    public async Task R1_terceiro_martelando_um_host_valido_nao_derruba_a_resolucao_de_outro_tenant()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var a = await PublicDb.CreateTenantAsync(db);
        var b = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db, new PublicApiOptions
        {
            Extra = { ["PublicSite:PerClientHostPerMinute"] = "5", ["PublicSite:PerClientPerMinute"] = "20" },
        });
        using var client = factory.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 60; i++)
        {
            statuses.Add(await Http.StatusAsync(client, key, a.Host));
        }

        Assert.Equal(5, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(55, statuses.Count(s => s == (HttpStatusCode)429));
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, b.Host));
        }
    }

    // ---- I2
    [Fact]
    public async Task I2_no_store_em_todos_os_status_do_prefixo_publico_inclusive_405_e_rota_inexistente()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var tenant = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db, new PublicApiOptions { Extra = { ["PublicSite:UnknownHostPerClientPerMinute"] = "2" } });
        using var client = factory.CreateClient();

        var ok = await Http.SiteAsync(client, key, tenant.Host);
        var invalidHost = await Http.SiteAsync(client, key, "a, b");
        var noKey = await Http.SiteAsync(client, null, tenant.Host);
        var notFound = await Http.SiteAsync(client, key, "nao-existe.example.test");
        var limited = await Http.SiteAsync(client, key, "nao-existe-2.example.test"); // 3º que não resolve: balde de 2
        using var post = new HttpRequestMessage(HttpMethod.Post, "/api/v1/public/site");
        var methodNotAllowed = await client.SendAsync(post);
        var missingRoute = await client.GetAsync("/api/v1/public/nao-existe");
        var otherCase = await client.GetAsync("/API/V1/PUBLIC/site");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidHost.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Equal((HttpStatusCode)429, limited.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, methodNotAllowed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingRoute.StatusCode);

        foreach (var response in new[] { ok, invalidHost, noKey, notFound, limited, methodNotAllowed, missingRoute, otherCase })
        {
            Assert.Equal("no-store", NoStore(response));
        }

        // fora do prefixo o middleware não interfere
        Assert.Null(NoStore(await client.GetAsync("/api/v1/ping")));
    }

    [Fact]
    public async Task I2_no_store_tambem_no_503_sem_snapshot()
    {
        await using var factory = new CatalogApiFactory(); // sem banco: snapshot nunca carrega
        using var client = factory.CreateClient();

        var response = await Http.SiteAsync(client, "qualquer", "a.example.test");

        Assert.Equal((HttpStatusCode)503, response.StatusCode);
        Assert.Equal("no-store", NoStore(response));
    }

    // ---- N5
    [Fact]
    public async Task N5_rajada_de_NOTIFY_vira_uma_recarga_por_intervalo_minimo_e_o_dado_final_chega()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var tenant = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db, new PublicApiOptions { Extra = { ["TenantResolution:MinReloadInterval"] = "00:00:00.300" } });
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host));

        // assenta as recargas de partida (a do listener espera o intervalo mínimo no relógio falso)
        factory.Time.Advance(TimeSpan.FromMilliseconds(400));
        await SettleAsync(factory);
        factory.Time.Advance(TimeSpan.FromMilliseconds(400));
        var baseline = factory.Source!.Loads;

        await BumpAsync(tenant.Id);
        Assert.True(await Http.UntilAsync(() => Task.FromResult(factory.Source.Loads == baseline + 1), TimeSpan.FromSeconds(2)), "a 1ª mudança após período quieto recarrega na hora");

        for (var i = 0; i < 4; i++)
        {
            await BumpAsync(tenant.Id);
        }

        await Task.Delay(700); // tempo real; o relógio falso não andou
        Assert.Equal(baseline + 1, factory.Source.Loads); // as 4 seguintes estão coalescidas, esperando o intervalo mínimo

        factory.Time.Advance(TimeSpan.FromMilliseconds(300));
        Assert.True(await Http.UntilAsync(() => Task.FromResult(factory.Source.Loads == baseline + 2), TimeSpan.FromSeconds(2)));
        await Task.Delay(500);
        Assert.Equal(baseline + 2, factory.Source.Loads); // uma recarga para as 4 mudanças, não quatro
        Assert.Equal(6L, (long?)(await Http.JsonAsync(await Http.SiteAsync(client, key, tenant.Host)))["publicationVersion"]);
    }

    private static async Task SettleAsync(PublicApiFactory factory)
    {
        var last = -1;
        for (var i = 0; i < 20 && factory.Source!.Loads != last; i++)
        {
            last = factory.Source.Loads;
            await Task.Delay(300);
        }
    }

    private async Task BumpAsync(Guid tenantId)
    {
        await using var source = db.Source("catalog_migrator", Route.PgBouncer);
        await using var command = source.CreateCommand("UPDATE tenant SET publication_version = publication_version + 1 WHERE id = @id");
        command.Parameters.AddWithValue("id", tenantId);
        await command.ExecuteNonQueryAsync();
    }

    // ---- N6
    [Fact]
    public async Task N6_carga_inicial_pendurada_nao_trava_a_partida_responde_503_e_recupera()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var tenant = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db, new PublicApiOptions
        {
            HangInitialLoad = true,
            Extra = { ["TenantResolution:LoadTimeout"] = "00:00:00.300" },
        });

        var started = Task.Run(factory.CreateClient);
        Assert.True(await Task.WhenAny(started, Task.Delay(TimeSpan.FromSeconds(15))) == started, "a partida travou na carga inicial");
        using var client = await started;
        Assert.Equal((HttpStatusCode)503, await Http.StatusAsync(client, key, tenant.Host));

        factory.Source!.Hang = false;
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, tenant.Host) == HttpStatusCode.OK, TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("TenantResolution:MaxStaleness", "01:00:00")]
    [InlineData("TenantResolution:MinReloadInterval", "00:00:05")]
    [InlineData("TenantResolution:LoadTimeout", "00:10:00")]
    public async Task N6_valores_fora_do_teto_impedem_a_partida(string key, string value)
    {
        await using var factory = new PublicApiFactory(db, new PublicApiOptions { Extra = { [key] = value } });

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        await Task.CompletedTask;
    }

    // ---- N7
    [Fact]
    public async Task N7_em_producao_sem_ClientIpHeader_a_partida_falha_e_com_ele_sobe()
    {
        using var without = new ProductionFactory(null);
        Assert.ThrowsAny<Exception>(() => without.CreateClient());

        using var with = new ProductionFactory("Fly-Client-IP");
        using var client = with.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }
}
