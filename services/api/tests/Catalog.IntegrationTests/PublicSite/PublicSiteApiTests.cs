using System.Diagnostics;
using System.Net;
using System.Reflection;
using Catalog.Application.PublicSite;
using Catalog.IntegrationTests.Database;
using EndpointDataSource = Microsoft.AspNetCore.Routing.EndpointDataSource;
using RouteEndpoint = Microsoft.AspNetCore.Routing.RouteEndpoint;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.IntegrationTests.PublicSite;

/// <summary>S2: GET /api/v1/public/site contra PostgreSQL real, runtime via PgBouncer, listener em conexão direta.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PublicSiteApiTests(DatabaseFixture db)
{
    private async Task<(string Key, PublicDb.Tenant Tenant)> ArrangeAsync()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var tenant = await PublicDb.CreateTenantAsync(db);
        return (key, tenant);
    }

    [Fact]
    public async Task Host_verificado_de_tenant_ativo_devolve_slug_e_versao_sem_tenantId_e_com_no_store()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();

        var response = await Http.SiteAsync(client, key, tenant.Host.ToUpperInvariant() + ":443.".TrimEnd('.'));
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"{{\"tenantSlug\":\"{tenant.Slug}\",\"publicationVersion\":1}}", raw);
        Assert.DoesNotContain(tenant.Id.ToString(), raw, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    // ---- T1: desconhecido / pending / removed / suspended / offboarding
    [Fact]
    public async Task T1_cinco_motivos_de_nao_servir_dao_resposta_identica_mesmo_balde_e_zero_consultas()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var live = await PublicDb.CreateTenantAsync(db);
        var pending = await PublicDb.CreateTenantAsync(db, domainStatus: "pending");
        var removed = await PublicDb.CreateTenantAsync(db, domainStatus: "removed");
        var suspended = await PublicDb.CreateTenantAsync(db, tenantStatus: "suspended");
        var offboarding = await PublicDb.CreateTenantAsync(db, tenantStatus: "offboarding");
        var hosts = new[] { "nunca-existiu.example.test", pending.Host, removed.Host, suspended.Host, offboarding.Host };

        // Limite do balde de desconhecidos = 5: se QUALQUER dos cinco seguisse outro caminho/balde, o 6º não daria 429.
        await using var factory = new PublicApiFactory(db, new PublicApiOptions { Extra = { ["PublicSite:UnknownHostPerClientPerMinute"] = "5" } });
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, live.Host));
        await DbWait.QuiesceAsync(db);

        var fingerprints = new List<string>();
        var queries = new List<long>();
        foreach (var host in hosts)
        {
            var before = await db.AppStatementCountAsync();
            var response = await Http.SiteAsync(client, key, host);
            queries.Add(await db.AppStatementCountAsync() - before);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            fingerprints.Add(await Http.FingerprintAsync(response));
        }

        Assert.Single(fingerprints.Distinct());
        Assert.Contains("SITE_NOT_FOUND", fingerprints[0], StringComparison.Ordinal);
        Assert.All(queries, q => Assert.Equal(0L, q)); // mesmo número de consultas, e o número é zero: resolve no snapshot
        Assert.Single(queries.Distinct());

        var sixth = await Http.SiteAsync(client, key, "sexto.example.test");
        Assert.Equal((HttpStatusCode)429, sixth.StatusCode);
        Assert.True(sixth.Headers.Contains("Retry-After"));
        Assert.Equal("RATE_LIMITED", (string?)(await Http.JsonAsync(sixth))["errorCode"]);
        // o host legítimo tem balde próprio e segue servido
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, live.Host));
    }

    [Fact]
    public async Task Host_malformado_devolve_400_HOST_INVALID_e_sem_o_cabecalho_tambem()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();

        foreach (var bad in new[] { $"{tenant.Host}, outro.test", $"{tenant.Host}@evil.test", $"{tenant.Host}#x", $"{tenant.Host}/x", new string('a', 300) + ".com" })
        {
            var response = await Http.SiteAsync(client, key, bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("HOST_INVALID", (string?)(await Http.JsonAsync(response))["errorCode"]);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await Http.SiteAsync(client, key, null)).StatusCode);

        // duas linhas do mesmo cabeçalho também são lista
        var twice = await Http.SiteAsync(client, key, tenant.Host, r => r.Headers.TryAddWithoutValidation("X-Catalog-Host", "outro.test"));
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
    }

    // ---- T2
    [Fact]
    public async Task T2_XForwardedHost_Forwarded_e_Host_forjados_nao_mudam_o_tenant()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var a = await PublicDb.CreateTenantAsync(db);
        var b = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();

        var forged = await Http.SiteAsync(client, key, b.Host, r =>
        {
            r.Headers.TryAddWithoutValidation("X-Forwarded-Host", a.Host);
            r.Headers.TryAddWithoutValidation("Forwarded", $"host={a.Host};proto=https");
            r.Headers.TryAddWithoutValidation("X-Original-Host", a.Host);
            r.Headers.TryAddWithoutValidation("X-Host", a.Host);
        });
        Assert.Equal(b.Slug, (string?)(await Http.JsonAsync(forged))["tenantSlug"]);

        // sem X-Catalog-Host, os cabeçalhos forjados sozinhos NÃO resolvem nada
        var onlyForged = await Http.SiteAsync(client, key, null, r =>
        {
            r.Headers.TryAddWithoutValidation("X-Forwarded-Host", a.Host);
            r.Headers.TryAddWithoutValidation("Forwarded", $"host={a.Host}");
        });
        Assert.Equal(HttpStatusCode.BadRequest, onlyForged.StatusCode);

        // e o Host da requisição (aqui o da própria API) não define tenant: host de A em X-Catalog-Host com Host de B
        var hostHeader = await Http.SiteAsync(client, key, a.Host, r => r.Headers.Host = "localhost:5000");
        Assert.Equal(a.Slug, (string?)(await Http.JsonAsync(hostHeader))["tenantSlug"]);
    }

    // ---- chave de serviço
    [Fact]
    public async Task Sem_chave_ou_chave_errada_devolve_401_SERVICE_KEY_INVALID_com_o_mesmo_corpo()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();

        var none = await Http.SiteAsync(client, null, tenant.Host);
        var wrong = await Http.SiteAsync(client, key + "x", tenant.Host);
        var empty = await Http.SiteAsync(client, string.Empty, tenant.Host);

        foreach (var response in new[] { none, wrong, empty })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("SERVICE_KEY_INVALID", (string?)(await Http.JsonAsync(response))["errorCode"]);
        }

        Assert.Equal(await Http.FingerprintAsync(none), await Http.FingerprintAsync(wrong));
    }

    [Fact]
    public async Task Duas_chaves_ativas_funcionam_e_chave_de_cliente_desativado_deixa_de_valer_por_NOTIFY()
    {
        var (oldKey, newKey) = (ServiceKeysGen(), ServiceKeysGen());
        await PublicDb.CreateServiceClientAsync(db, oldKey, newKey);
        var tenant = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, oldKey, tenant.Host));
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, newKey, tenant.Host));

        await using (var source = db.Source("catalog_migrator", Route.PgBouncer))
        await using (var disable = source.CreateCommand("UPDATE service_client SET status = 'disabled' WHERE key_hash_1 = @h"))
        {
            disable.Parameters.AddWithValue("h", ServiceKeys.Hash(oldKey));
            await disable.ExecuteNonQueryAsync();
        }

        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, newKey, tenant.Host) == HttpStatusCode.Unauthorized, TimeSpan.FromSeconds(1)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Http.StatusAsync(client, oldKey, tenant.Host));
    }

    private static string ServiceKeysGen() => ServiceKeys.Generate();

    [Fact]
    public async Task Cookie_de_sessao_e_Authorization_nao_autorizam_e_chave_com_cookie_continua_valida()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();

        var session = await Http.SiteAsync(client, null, tenant.Host, r =>
        {
            r.Headers.TryAddWithoutValidation("Cookie", "__Host-cat.sid=ticket-valido; __Host-cat.csrf=x");
            r.Headers.TryAddWithoutValidation("Authorization", "Bearer token-valido");
            r.Headers.TryAddWithoutValidation("X-Test-Session", "valid");
        });
        Assert.Equal(HttpStatusCode.Unauthorized, session.StatusCode);
        Assert.Equal("SERVICE_KEY_INVALID", (string?)(await Http.JsonAsync(session))["errorCode"]);

        var withBoth = await Http.SiteAsync(client, key, tenant.Host, r => r.Headers.TryAddWithoutValidation("Cookie", "__Host-cat.sid=qualquer"));
        Assert.Equal(HttpStatusCode.OK, withBoth.StatusCode);
    }

    [Fact]
    public async Task Chave_de_servico_nao_autoriza_rota_de_tenant_rota_de_teste_pois_S4_ainda_nao_existe()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();

        var withKey = await Http.SiteAsync(client, key, tenant.Host, path: "/api/v1/tenant/__probe");
        Assert.Equal(HttpStatusCode.Unauthorized, withKey.StatusCode);
        Assert.Equal("AUTH_SESSION_EXPIRED", (string?)(await Http.JsonAsync(withKey))["errorCode"]);

        var withSession = await Http.SiteAsync(client, null, null, r => r.Headers.TryAddWithoutValidation("X-Test-Session", "valid"), "/api/v1/tenant/__probe");
        Assert.Equal(HttpStatusCode.OK, withSession.StatusCode);

        // estrutural: só rotas /api/v1/public/* leem X-Service-Key
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var readers = endpoints.Where(e => Parameters(e).Any(p => p.GetCustomAttributes().Any(a => a.ToString()!.Contains("FromHeader", StringComparison.Ordinal)
            && p.GetCustomAttribute<Microsoft.AspNetCore.Mvc.FromHeaderAttribute>()?.Name == "X-Service-Key"))).ToList();
        Assert.NotEmpty(readers);
        Assert.All(readers, e => Assert.StartsWith("/api/v1/public/", e.RoutePattern.RawText, StringComparison.Ordinal));
    }

    private static ParameterInfo[] Parameters(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<MethodInfo>()?.GetParameters() ?? [];

    // ---- tenantId ignorado e reflexão
    [Fact]
    public async Task TenantId_em_query_cabecalho_ou_corpo_e_ignorado()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var a = await PublicDb.CreateTenantAsync(db);
        var b = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();

        var response = await Http.SiteAsync(client, key, a.Host, r =>
        {
            r.Headers.TryAddWithoutValidation("X-Tenant-Id", b.Id.ToString());
            r.Content = new StringContent($"{{\"tenantId\":\"{b.Id}\"}}", System.Text.Encoding.UTF8, "application/json");
        }, $"/api/v1/public/site?tenantId={b.Id}&tenant_id={b.Id}&slug={b.Slug}");

        Assert.Equal(a.Slug, (string?)(await Http.JsonAsync(response))["tenantSlug"]);
    }

    [Fact]
    public async Task Reflexao_nenhum_endpoint_publico_tem_parametro_ou_propriedade_tenantId_e_o_OpenAPI_tambem_nao()
    {
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1/public", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(endpoints);

        static bool IsTenantish(string name) => name.Replace("_", string.Empty, StringComparison.Ordinal).Equals("tenantid", StringComparison.OrdinalIgnoreCase)
            || name.Equals("role", StringComparison.OrdinalIgnoreCase);

        foreach (var endpoint in endpoints)
        {
            Assert.DoesNotContain("tenant", endpoint.RoutePattern.RawText!.Replace("/api/v1/tenant", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
            foreach (var parameter in Parameters(endpoint))
            {
                Assert.False(IsTenantish(parameter.Name!), $"{endpoint.DisplayName}: parâmetro {parameter.Name}");
                if (parameter.ParameterType.Assembly == typeof(Catalog.Api.Endpoints.PublicSiteEndpoints).Assembly)
                {
                    Assert.DoesNotContain(parameter.ParameterType.GetProperties(), p => IsTenantish(p.Name));
                }
            }

            var returned = endpoint.Metadata.GetMetadata<MethodInfo>()!.ReturnType;
            Assert.DoesNotContain(typeof(Catalog.Api.Endpoints.PublicSiteEndpoints.PublicSiteResponse).GetProperties(), p => IsTenantish(p.Name));
            _ = returned;
        }

        // S4: rotas de sessao/tenant tem tenantId legitimo (selecao de tenant); aqui vale so para /api/v1/public e seus schemas.
        var document = System.Text.Json.Nodes.JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var publicPaths = document["paths"]!.AsObject().Where(p => p.Key.StartsWith("/api/v1/public", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(publicPaths);
        Assert.All(publicPaths, p => Assert.DoesNotContain("tenantId", p.Value!.ToJsonString(), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("tenantId", document["components"]!["schemas"]!["PublicSiteResponse"]!.ToJsonString(), StringComparison.OrdinalIgnoreCase);
    }

    // ---- purge por NOTIFY via PgBouncer, instância 2
    [Fact]
    public async Task Suspender_com_snapshot_quente_derruba_a_instancia_2_em_ate_1s_com_escrita_via_PgBouncer()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var instance1 = new PublicApiFactory(db);
        await using var instance2 = new PublicApiFactory(db);
        using var client1 = instance1.CreateClient();
        using var client2 = instance2.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client1, key, tenant.Host));
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client2, key, tenant.Host)); // quente
        var loadsBefore = instance2.Source!.Loads;

        await PublicDb.SetTenantStatusAsync(db, tenant.Id, "suspended", Route.PgBouncer);
        var watch = Stopwatch.StartNew();
        var gone = await Http.UntilAsync(async () => await Http.StatusAsync(client2, key, tenant.Host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(1), pollMs: 10);

        Assert.True(gone, $"instância 2 ainda servia após {watch.ElapsedMilliseconds} ms");
        Assert.True(instance2.Source.Loads > loadsBefore, "a queda veio de uma recarga disparada pelo NOTIFY (o relógio falso não avançou)");

        // reativar também propaga
        await PublicDb.SetTenantStatusAsync(db, tenant.Id, "active", Route.PgBouncer);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client2, key, tenant.Host) == HttpStatusCode.OK, TimeSpan.FromSeconds(1), pollMs: 10));
        await PublicDb.SetTenantStatusAsync(db, tenant.Id, "offboarding", Route.PgBouncer);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client2, key, tenant.Host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(1), pollMs: 10));
    }

    [Fact]
    public async Task Dominio_marcado_verified_e_servido_em_ate_1s_na_instancia_2_e_removed_deixa_de_ser()
    {
        var key = await PublicDb.CreateServiceClientAsync(db);
        var tenant = await PublicDb.CreateTenantAsync(db, domainStatus: "pending");
        await using var instance2 = new PublicApiFactory(db);
        using var client2 = instance2.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, await Http.StatusAsync(client2, key, tenant.Host));

        await PublicDb.SetDomainStatusAsync(db, tenant.Host, "verified", Route.PgBouncer);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client2, key, tenant.Host) == HttpStatusCode.OK, TimeSpan.FromSeconds(1), pollMs: 10));

        await PublicDb.SetDomainStatusAsync(db, tenant.Host, "removed", Route.PgBouncer);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client2, key, tenant.Host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(1), pollMs: 10));
    }

    [Fact]
    public async Task Nova_versao_de_publicacao_chega_na_instancia_2_sem_derrubar_o_site_no_meio()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var instance2 = new PublicApiFactory(db);
        using var client2 = instance2.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client2, key, tenant.Host));

        var statuses = new List<HttpStatusCode>();
        await using (var source = db.Source("catalog_migrator", Route.PgBouncer))
        await using (var bump = source.CreateCommand("UPDATE tenant SET publication_version = publication_version + 1 WHERE id = @id"))
        {
            bump.Parameters.AddWithValue("id", tenant.Id);
            await bump.ExecuteNonQueryAsync();
        }

        var seen = await Http.UntilAsync(async () =>
        {
            var response = await Http.SiteAsync(client2, key, tenant.Host);
            statuses.Add(response.StatusCode);
            return (long?)(await Http.JsonAsync(response))["publicationVersion"] == 2;
        }, TimeSpan.FromSeconds(1), pollMs: 5);

        Assert.True(seen);
        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.OK, s)); // nenhum 404 "de transição"
    }

    // ---- sem NOTIFY: recarga periódica ≤ 60 s com relógio falso
    [Fact]
    public async Task Sem_NOTIFY_a_suspensao_vale_em_ate_60s_de_relogio_falso()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db, new PublicApiOptions { ListenerEnabled = false, RefreshSeconds = 60, MaxStalenessSeconds = 120 });
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host));

        await PublicDb.SetTenantStatusAsync(db, tenant.Id, "suspended", Route.PgBouncer);
        await Task.Delay(500);
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host)); // sem NOTIFY e sem tempo: ainda quente

        factory.Time.Advance(TimeSpan.FromSeconds(59));
        await Task.Delay(300);
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host)); // antes do 60º segundo ainda não recarregou

        factory.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, tenant.Host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Recargas_falhando_alem_de_MaxStaleness_derrubam_para_503_e_recuperam_depois()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db, new PublicApiOptions { ListenerEnabled = false, RefreshSeconds = 30, MaxStalenessSeconds = 120 });
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host));

        factory.Source!.Fail = true;
        factory.Time.Advance(TimeSpan.FromSeconds(121));
        Assert.Equal((HttpStatusCode)503, await Http.StatusAsync(client, key, tenant.Host));
        var body = await Http.JsonAsync(await Http.SiteAsync(client, key, tenant.Host));
        Assert.Equal("SERVICE_UNAVAILABLE", (string?)body["errorCode"]);

        factory.Source.Fail = false;
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, tenant.Host) == HttpStatusCode.OK, TimeSpan.FromSeconds(10)));
    }

    // ---- rajada de hosts e reinício
    [Fact]
    public async Task Rajada_de_1000_hosts_distintos_em_10s_gera_zero_consultas_por_host_e_apos_reiniciar_o_primeiro_legitimo_passa()
    {
        var (key, tenant) = await ArrangeAsync();
        await using (var factory = new PublicApiFactory(db))
        {
            using var client = factory.CreateClient();
            Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host));
            await DbWait.QuiesceAsync(db);
            var before = await db.AppStatementCountAsync();
            var loadsBefore = factory.Source!.Loads;

            var watch = Stopwatch.StartNew();
            var statuses = new System.Collections.Concurrent.ConcurrentBag<HttpStatusCode>();
            await Parallel.ForEachAsync(Enumerable.Range(0, 1000), new ParallelOptions { MaxDegreeOfParallelism = 16 }, async (i, _) =>
                statuses.Add(await Http.StatusAsync(client, key, $"burst-{i}.atacante.example.test")));
            watch.Stop();

            Assert.Equal(1000, statuses.Count);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"rajada levou {watch.Elapsed}");
            Assert.Equal(0L, await db.AppStatementCountAsync() - before); // medido NO SERVIDOR: nenhuma consulta por host
            Assert.Equal(loadsBefore, factory.Source.Loads);
            Assert.All(statuses, s => Assert.True(s is HttpStatusCode.NotFound or (HttpStatusCode)429));
            Assert.Contains(HttpStatusCode.NotFound, statuses);
            Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host)); // host legítimo não é afetado pela rajada
        }

        await using var restarted = new PublicApiFactory(db);
        using var after = restarted.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(after, key, tenant.Host)); // primeiro pedido após reiniciar: 200, sem 429
    }

    // ---- listener
    [Fact]
    public async Task Reconexao_do_listener_limpa_o_snapshot_falha_fechada_e_recarrega_quando_a_fonte_volta()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host));

        factory.Source!.Fail = true; // a recarga pós-reconexão falha: só a LIMPEZA impede servir dado possivelmente velho
        await TerminateListenerAsync();

        Assert.True(
            await Http.UntilAsync(async () => await Http.StatusAsync(client, key, tenant.Host) == (HttpStatusCode)503, TimeSpan.FromSeconds(10)),
            "o snapshot deveria ter sido limpo na reconexão (503), não servido velho");

        factory.Source.Fail = false;
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, tenant.Host) == HttpStatusCode.OK, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Mudanca_feita_com_o_listener_fora_do_ar_e_recuperada_ao_reconectar_e_o_listener_volta_a_funcionar()
    {
        var (key, tenant) = await ArrangeAsync();
        var other = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, await Http.StatusAsync(client, key, tenant.Host));

        await TerminateListenerAsync();
        await PublicDb.SetTenantStatusAsync(db, tenant.Id, "suspended", Route.PgBouncer);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, tenant.Host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(10)));

        // listener de volta: nova mudança propaga por NOTIFY em ≤ 1 s (relógio falso parado)
        await Task.Delay(500);
        await PublicDb.SetTenantStatusAsync(db, other.Id, "suspended", Route.PgBouncer);
        Assert.True(await Http.UntilAsync(async () => await Http.StatusAsync(client, key, other.Host) == HttpStatusCode.NotFound, TimeSpan.FromSeconds(2), pollMs: 10));
    }

    private async Task TerminateListenerAsync()
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE application_name = 'catalog-notify-listener'");
        await command.ExecuteScalarAsync();
    }

    // ---- logs (T13)
    [Fact]
    public async Task T13_chave_de_servico_nunca_aparece_nos_logs_em_nenhum_dos_caminhos()
    {
        const string validKey = "SENTINEL_VALID_SERVICE_KEY_8f3a";
        await PublicDb.CreateServiceClientAsync(db, validKey);
        var tenant = await PublicDb.CreateTenantAsync(db);
        await using var factory = new PublicApiFactory(db, new PublicApiOptions { Extra = { ["PublicSite:InvalidKeyPerOriginPerMinute"] = "2" } });
        using var client = factory.CreateClient();

        await Http.SiteAsync(client, validKey, tenant.Host); // 200
        await Http.SiteAsync(client, validKey, "nao-existe.example.test"); // 404
        await Http.SiteAsync(client, validKey, "a.com, b.com"); // 400
        for (var i = 0; i < 4; i++)
        {
            await Http.SiteAsync(client, "SENTINEL_WRONG_KEY_" + i, tenant.Host); // 401 e depois 429
        }

        factory.Source!.Fail = true;
        factory.Time.Advance(TimeSpan.FromSeconds(121));
        await Task.Delay(300);
        await Http.SiteAsync(client, validKey, tenant.Host); // 503

        var logs = factory.Logs.Output;
        Assert.Contains("/api/v1/public/site", logs, StringComparison.Ordinal);
        foreach (var code in new[] { "respondeu 200", "respondeu 404", "respondeu 400", "respondeu 401", "respondeu 429", "respondeu 503" })
        {
            Assert.Contains(code, logs, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("SENTINEL", logs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToHexString(ServiceKeys.Hash(validKey)), logs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(tenant.Host, logs, StringComparison.OrdinalIgnoreCase); // nem o host entra no log
    }

    [Fact]
    public async Task Falhas_de_chave_por_origem_viram_429_com_RetryAfter_e_chave_valida_do_mesmo_IP_passa()
    {
        var (key, tenant) = await ArrangeAsync();
        await using var factory = new PublicApiFactory(db, new PublicApiOptions { Extra = { ["Network:ClientIpHeader"] = "Fly-Client-IP" } });
        using var client = factory.CreateClient();

        for (var i = 0; i < 10; i++)
        {
            var attempt = await Http.SiteAsync(client, "errada", tenant.Host, r => r.Headers.TryAddWithoutValidation("Fly-Client-IP", "203.0.113.9"));
            Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
        }

        var eleventh = await Http.SiteAsync(client, "errada", tenant.Host, r => r.Headers.TryAddWithoutValidation("Fly-Client-IP", "203.0.113.9"));
        Assert.Equal((HttpStatusCode)429, eleventh.StatusCode);
        Assert.True(int.Parse(eleventh.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture) is >= 1 and <= 60);
        Assert.Equal(HttpStatusCode.OK, (await Http.SiteAsync(client, key, tenant.Host, r => r.Headers.TryAddWithoutValidation("Fly-Client-IP", "203.0.113.9"))).StatusCode);
        // outra origem não foi bloqueada
        Assert.Equal(HttpStatusCode.Unauthorized, (await Http.SiteAsync(client, "errada", tenant.Host, r => r.Headers.TryAddWithoutValidation("Fly-Client-IP", "203.0.113.10"))).StatusCode);
    }

    [Fact]
    public async Task Sem_banco_configurado_o_endpoint_responde_503_e_nao_derruba_a_API()
    {
        await using var factory = new CatalogApiFactory();
        using var client = factory.CreateClient();

        var response = await Http.SiteAsync(client, "qualquer", "a.example.test");

        Assert.Equal((HttpStatusCode)503, response.StatusCode);
        Assert.Equal("SERVICE_UNAVAILABLE", (string?)(await Http.JsonAsync(response))["errorCode"]);
    }
}
