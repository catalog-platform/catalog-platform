using Catalog.Application.Errors;
using Catalog.Application.PublicSite;
using Microsoft.Extensions.Time.Testing;

namespace Catalog.UnitTests;

public class PublicSiteTests
{
    private static readonly Guid TenantA = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
    private static readonly Guid TenantB = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    private static DirectoryData Data(string key, params TenantDomainRow[] rows) =>
        new(rows, [new ServiceClientRow(Guid.NewGuid(), ServiceKeys.Hash(key), null)]);

    private (TenantSnapshotStore Store, PublicSiteService Service) Build(DirectoryData data, PublicSiteOptions? options = null)
    {
        var store = new TenantSnapshotStore(_time, TimeSpan.FromSeconds(120));
        store.Replace(data);
        var service = new PublicSiteService(store, new FixedWindowRateLimiter(_time), new FixedWindowRateLimiter(_time), options ?? new PublicSiteOptions());
        return (store, service);
    }

    [Fact]
    public void T6_dois_tenants_com_mesmo_slug_e_versao_nao_se_misturam_e_as_chaves_de_cache_diferem()
    {
        // O banco proíbe slug repetido; aqui o snapshot é testado como função pura contra a hipótese de colisão.
        var (store, _) = Build(Data(
            "k",
            new TenantDomainRow("a.example.test", TenantA, "loja", 1),
            new TenantDomainRow("b.example.test", TenantB, "loja", 1)));

        var a = store.Current!.Find("a.example.test")!;
        var b = store.Current!.Find("b.example.test")!;

        Assert.Equal(TenantA, a.TenantId);
        Assert.Equal(TenantB, b.TenantId);
        Assert.NotEqual(a.CacheKey, b.CacheKey);
        Assert.Contains(TenantA.ToString("N"), a.CacheKey, StringComparison.Ordinal);
        Assert.Contains("a.example.test", a.CacheKey, StringComparison.Ordinal);
        Assert.NotEqual(SiteCacheKey.For(TenantA, "x.test", 1), SiteCacheKey.For(TenantA, "x.test", 2));
        Assert.NotEqual(SiteCacheKey.For(TenantA, "x.test", 1), SiteCacheKey.For(TenantB, "x.test", 1));
    }

    [Fact]
    public void Host_repetido_em_dois_tenants_e_ambiguo_e_nenhum_dos_dois_resolve()
    {
        var (store, _) = Build(Data(
            "k",
            new TenantDomainRow("dup.example.test", TenantA, "a", 1),
            new TenantDomainRow("dup.example.test", TenantB, "b", 1),
            new TenantDomainRow("ok.example.test", TenantA, "a", 1)));

        Assert.Null(store.Current!.Find("dup.example.test"));
        Assert.NotNull(store.Current.Find("ok.example.test"));
    }

    [Fact]
    public void Linhas_com_host_invalido_sao_ignoradas_e_hosts_sao_normalizados_na_carga()
    {
        var store = new TenantSnapshotStore(_time, TimeSpan.FromSeconds(120));

        var skipped = store.Replace(Data("k", new TenantDomainRow("A,B", TenantA, "a", 1), new TenantDomainRow("bücher.example", TenantB, "b", 1)));

        Assert.Equal(1, skipped);
        Assert.NotNull(store.Current!.Find("xn--bcher-kva.example"));
    }

    [Fact]
    public void Snapshot_vencido_ou_limpo_nao_e_servido_falha_fechada()
    {
        var (store, service) = Build(Data("k", new TenantDomainRow("a.example.test", TenantA, "a", 1)));

        _time.Advance(TimeSpan.FromSeconds(121));
        Assert.Null(store.Current);
        var (result, _) = service.Resolve("k", "a.example.test", "1.1.1.1");
        Assert.Equal(ErrorCodes.ServiceUnavailable, result.Error!.Code);

        store.Replace(Data("k", new TenantDomainRow("a.example.test", TenantA, "a", 1)));
        Assert.True(service.Resolve("k", "a.example.test", "1.1.1.1").Result.IsSuccess);
        store.Clear();
        Assert.Equal(ErrorCodes.ServiceUnavailable, service.Resolve("k", "a.example.test", "1.1.1.1").Result.Error!.Code);
    }

    [Fact]
    public void Resolve_devolve_slug_e_versao_e_nunca_o_tenantId()
    {
        var (_, service) = Build(Data("k", new TenantDomainRow("a.example.test", TenantA, "loja-a", 7)));

        var site = service.Resolve("k", "A.Example.Test.:443", "1.1.1.1").Result.Value;

        Assert.Equal(new PublicSite("loja-a", 7), site);
        Assert.DoesNotContain(typeof(PublicSite).GetProperties(), p => p.Name.Contains("tenantid", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Chave_ausente_vazia_errada_ou_gigante_vira_SERVICE_KEY_INVALID()
    {
        var (_, service) = Build(Data("segredo-valido", new TenantDomainRow("a.example.test", TenantA, "a", 1)));

        foreach (var key in new string?[] { null, string.Empty, "errada", "segredo-valido ", new string('x', 5000) })
        {
            Assert.Equal(ErrorCodes.ServiceKeyInvalid, service.Resolve(key, "a.example.test", "9.9.9.9").Result.Error!.Code);
        }
    }

    [Fact]
    public void Duas_chaves_ativas_ambas_autorizam_e_a_chave_do_outro_cliente_nao_se_mistura()
    {
        var store = new TenantSnapshotStore(_time, TimeSpan.FromSeconds(120));
        store.Replace(new DirectoryData(
            [new TenantDomainRow("a.example.test", TenantA, "a", 1)],
            [new ServiceClientRow(Guid.NewGuid(), ServiceKeys.Hash("antiga"), ServiceKeys.Hash("nova"))]));
        var service = new PublicSiteService(store, new FixedWindowRateLimiter(_time), new FixedWindowRateLimiter(_time), new PublicSiteOptions());

        Assert.True(service.Resolve("antiga", "a.example.test", "1.1.1.1").Result.IsSuccess);
        Assert.True(service.Resolve("nova", "a.example.test", "1.1.1.1").Result.IsSuccess);
        Assert.False(service.Resolve("terceira", "a.example.test", "1.1.1.1").Result.IsSuccess);
    }

    [Fact]
    public void Falhas_de_chave_por_origem_10_por_minuto_depois_429_com_RetryAfter_e_chave_valida_nao_e_bloqueada()
    {
        var (_, service) = Build(Data("k", new TenantDomainRow("a.example.test", TenantA, "a", 1)));

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(ErrorCodes.ServiceKeyInvalid, service.Resolve("x", "a.example.test", "6.6.6.6").Result.Error!.Code);
        }

        var (blocked, wait) = service.Resolve("x", "a.example.test", "6.6.6.6");
        Assert.Equal(ErrorCodes.RateLimited, blocked.Error!.Code);
        Assert.NotNull(wait);
        Assert.True(wait > TimeSpan.Zero && wait <= TimeSpan.FromMinutes(1));
        // IP compartilhado (egresso da Vercel): quem tem a chave certa segue passando.
        Assert.True(service.Resolve("k", "a.example.test", "6.6.6.6").Result.IsSuccess);
        // outra origem não é afetada
        Assert.Equal(ErrorCodes.ServiceKeyInvalid, service.Resolve("x", "a.example.test", "7.7.7.7").Result.Error!.Code);

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(ErrorCodes.ServiceKeyInvalid, service.Resolve("x", "a.example.test", "6.6.6.6").Result.Error!.Code);
    }

    [Fact]
    public void Limite_por_cliente_e_host_e_por_cliente_devolvem_RATE_LIMITED_e_o_balde_de_desconhecidos_nao_afeta_host_legitimo()
    {
        var options = new PublicSiteOptions { PerClientHostPerMinute = 3, UnknownHostPerClientPerMinute = 5, PerClientPerMinute = 1000 };
        var (_, service) = Build(Data("k", new TenantDomainRow("a.example.test", TenantA, "a", 1)), options);

        for (var i = 0; i < 20; i++)
        {
            service.Resolve("k", $"rand{i}.example.test", "1.1.1.1");
        }

        // 5 desconhecidos deram 404; depois 429.
        Assert.Equal(ErrorCodes.RateLimited, service.Resolve("k", "rand99.example.test", "1.1.1.1").Result.Error!.Code);
        // host legítimo: balde próprio, intacto.
        for (var i = 0; i < 3; i++)
        {
            Assert.True(service.Resolve("k", "a.example.test", "1.1.1.1").Result.IsSuccess);
        }

        Assert.Equal(ErrorCodes.RateLimited, service.Resolve("k", "a.example.test", "1.1.1.1").Result.Error!.Code);
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(service.Resolve("k", "a.example.test", "1.1.1.1").Result.IsSuccess);
    }

    [Fact]
    public void Limite_por_service_client_vale_para_qualquer_host_conhecido()
    {
        var options = new PublicSiteOptions { PerClientPerMinute = 4 };
        var (_, service) = Build(Data("k", new TenantDomainRow("a.example.test", TenantA, "a", 1), new TenantDomainRow("b.example.test", TenantB, "b", 1)), options);

        for (var i = 0; i < 2; i++)
        {
            Assert.True(service.Resolve("k", "a.example.test", "1.1.1.1").Result.IsSuccess);
            Assert.True(service.Resolve("k", "b.example.test", "1.1.1.1").Result.IsSuccess);
        }

        Assert.Equal(ErrorCodes.RateLimited, service.Resolve("k", "a.example.test", "1.1.1.1").Result.Error!.Code);
        Assert.Equal(ErrorCodes.RateLimited, service.Resolve("k", "b.example.test", "1.1.1.1").Result.Error!.Code);
    }

    [Fact]
    public void Host_invalido_vira_HOST_INVALID_depois_da_autenticacao()
    {
        var (_, service) = Build(Data("k"));

        Assert.Equal(ErrorCodes.HostInvalid, service.Resolve("k", "a.com, b.com", "1.1.1.1").Result.Error!.Code);
        Assert.Equal(ErrorCodes.HostInvalid, service.Resolve("k", null, "1.1.1.1").Result.Error!.Code);
        Assert.Equal(ErrorCodes.ServiceKeyInvalid, service.Resolve("errada", "a.com, b.com", "1.1.1.1").Result.Error!.Code);
    }

    [Fact]
    public void Limitador_tem_memoria_limitada_e_nega_chave_nova_quando_cheio()
    {
        var limiter = new FixedWindowRateLimiter(_time, 3);

        Assert.True(limiter.TryAcquire("a", 5, TimeSpan.FromMinutes(1), out _));
        Assert.True(limiter.TryAcquire("b", 5, TimeSpan.FromMinutes(1), out _));
        Assert.True(limiter.TryAcquire("c", 5, TimeSpan.FromMinutes(1), out _));
        Assert.False(limiter.TryAcquire("d", 5, TimeSpan.FromMinutes(1), out _));
        Assert.Equal(3, limiter.KeyCount);

        _time.Advance(TimeSpan.FromMinutes(2)); // janelas vencidas são varridas
        Assert.True(limiter.TryAcquire("d", 5, TimeSpan.FromMinutes(1), out _));
    }

    [Fact]
    public void Comparacao_da_chave_usa_tempo_constante_guarda_textual()
    {
        // Timing não é testável de forma confiável em CI: este guarda só impede trocar por comparação com saída antecipada.
        var source = File.ReadAllText(Path.Combine(RepoPaths.ApiRoot(), "src", "Catalog.Application", "PublicSite", "ServiceKeys.cs"));

        Assert.Contains("CryptographicOperations.FixedTimeEquals", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SequenceEqual", source, StringComparison.Ordinal);
        Assert.DoesNotContain("break;", source, StringComparison.Ordinal);
        Assert.DoesNotContain("return client", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Gerador_de_chave_produz_chaves_distintas_com_hash_de_32_bytes()
    {
        var a = ServiceKeys.Generate();
        var b = ServiceKeys.Generate();

        Assert.NotEqual(a, b);
        Assert.StartsWith("ck_", a, StringComparison.Ordinal);
        Assert.Equal(ServiceKeys.HashLength, ServiceKeys.Hash(a).Length);
    }
}
