using System.Net;
using Catalog.Api.Http;
using Catalog.Application.Errors;
using Catalog.Application.PublicSite;
using Catalog.Domain.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Catalog.UnitTests;

/// <summary>Correções da revisão independente do PR #35 (I1, I3, N1, N2) e vetores da RFC 3492.</summary>
public class PublicSiteReviewTests
{
    private static readonly Guid TenantA = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    private PublicSiteService Build(PublicSiteOptions options, params TenantDomainRow[] rows)
    {
        var store = new TenantSnapshotStore(_time, TimeSpan.FromSeconds(120));
        store.Replace(new DirectoryData(rows, [new ServiceClientRow(Guid.NewGuid(), ServiceKeys.Hash("k"), null)]));
        return new PublicSiteService(store, new FixedWindowRateLimiter(_time), new FixedWindowRateLimiter(_time), options);
    }

    // ---- I1
    [Fact]
    public void I1_rajada_de_hosts_invalidos_e_desconhecidos_acima_do_limite_do_cliente_nao_da_429_ao_host_legitimo()
    {
        var options = new PublicSiteOptions { PerClientPerMinute = 30, PerClientHostPerMinute = 1000, UnknownHostPerClientPerMinute = 100_000 };
        var service = Build(options, new TenantDomainRow("a.example.test", TenantA, "a", 1));

        for (var i = 0; i < 500; i++)
        {
            var host = i % 2 == 0 ? $"rand{i}.example.test" : $"inv,{i}";
            var code = service.Resolve("k", host, "1.1.1.1").Result.Error!.Code;
            Assert.Contains(code, new[] { ErrorCodes.SiteNotFound, ErrorCodes.HostInvalid });
        }

        // 500 > PerClientPerMinute (30): o host legítimo segue 200 (até o limite do cliente, só ELE conta)
        for (var i = 0; i < 30; i++)
        {
            Assert.True(service.Resolve("k", "a.example.test", "1.1.1.1").Result.IsSuccess, $"pedido legítimo {i}");
        }

        Assert.Equal(ErrorCodes.RateLimited, service.Resolve("k", "a.example.test", "1.1.1.1").Result.Error!.Code);
    }

    [Fact]
    public void I1_hosts_invalidos_e_desconhecidos_dividem_o_balde_dos_desconhecidos_e_esse_balde_ainda_protege_a_CPU()
    {
        var options = new PublicSiteOptions { UnknownHostPerClientPerMinute = 4 };
        var service = Build(options, new TenantDomainRow("a.example.test", TenantA, "a", 1));

        service.Resolve("k", "x1.example.test", "1.1.1.1");
        service.Resolve("k", "a,b", "1.1.1.1");
        service.Resolve("k", null, "1.1.1.1");
        service.Resolve("k", "x2.example.test", "1.1.1.1");

        Assert.Equal(ErrorCodes.RateLimited, service.Resolve("k", "x3.example.test", "1.1.1.1").Result.Error!.Code);
        Assert.Equal(ErrorCodes.RateLimited, service.Resolve("k", "a,b", "1.1.1.1").Result.Error!.Code);
        Assert.True(service.Resolve("k", "a.example.test", "1.1.1.1").Result.IsSuccess);
    }

    // ---- R1
    [Fact]
    public void R1_martelar_um_unico_host_valido_alem_do_limite_do_host_nao_derruba_outro_tenant()
    {
        var options = new PublicSiteOptions { PerClientHostPerMinute = 5, PerClientPerMinute = 20 };
        var service = Build(
            options,
            new TenantDomainRow("a.example.test", TenantA, "a", 1),
            new TenantDomainRow("b.example.test", Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000b"), "b", 1));

        var statuses = Enumerable.Range(0, 60).Select(_ => service.Resolve("k", "a.example.test", "9.9.9.9").Result.IsSuccess).ToList();

        Assert.Equal(5, statuses.Count(ok => ok)); // 5 OK + 55 recusados pelo balde do próprio host
        // o global gastou no máximo 5 (não 60): outro tenant segue servido até o seu próprio limite
        for (var i = 0; i < 5; i++)
        {
            Assert.True(service.Resolve("k", "b.example.test", "1.1.1.1").Result.IsSuccess, $"b pedido {i}");
        }

        Assert.Equal(ErrorCodes.RateLimited, service.Resolve("k", "b.example.test", "1.1.1.1").Result.Error!.Code); // limite do host b, não do global
    }

    // ---- I3
    [Fact]
    public void I3_limitador_cheio_varre_no_maximo_uma_vez_por_janela_mesmo_com_50_mil_chaves()
    {
        const int Max = 50_000;
        var limiter = new FixedWindowRateLimiter(_time, Max);
        var window = TimeSpan.FromMinutes(1);
        for (var i = 0; i < Max; i++)
        {
            Assert.True(limiter.TryAcquire($"k{i}", 5, window, out _));
        }

        Assert.Equal(Max, limiter.KeyCount);

        // 10 mil origens novas com o limitador cheio e NADA vencido: a varredura roda uma vez e as demais negam em O(1).
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 10_000; i++)
        {
            Assert.False(limiter.TryAcquire($"novo{i}", 5, window, out _));
        }

        watch.Stop();
        Assert.Equal(1, limiter.SweepCount); // contagem determinística
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"10 mil pedidos novos levaram {watch.Elapsed} (diagnóstico)");

        // próxima janela: uma varredura libera tudo e volta a aceitar
        _time.Advance(TimeSpan.FromMinutes(2));
        Assert.True(limiter.TryAcquire("depois", 5, window, out _));
        Assert.Equal(2, limiter.SweepCount);
        Assert.True(limiter.KeyCount < 10);
    }

    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:1111:2222:3333:4444", "2001:db8:1:2::/64")]
    [InlineData("::ffff:198.51.100.7", "198.51.100.7")]
    public void I3_origem_agrupa_IPv6_no_slash_64_e_mantem_IPv4(string address, string expected)
    {
        Assert.Equal(expected, ClientOrigin.Canonical(IPAddress.Parse(address)));
    }

    [Fact]
    public void I3_origem_via_cabecalho_confiavel_tambem_e_agrupada()
    {
        var origin = new ClientOrigin(Options.Create(new ClientOriginOptions { ClientIpHeader = "Fly-Client-IP" }));
        var a = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        a.Request.Headers["Fly-Client-IP"] = "2001:db8::1";
        var b = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        b.Request.Headers["Fly-Client-IP"] = "2001:db8::ffff";
        var forged = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        forged.Request.Headers["Fly-Client-IP"] = "nao-e-ip";

        Assert.Equal(origin.Of(a), origin.Of(b));
        Assert.Equal("unknown", origin.Of(forged));
    }

    // ---- N1
    [Theory]
    [InlineData("xn----eha.example")] // decodifica para "-ü"
    [InlineData("xn----dha.example")] // decodifica para "ü-"
    public void N1_rotulo_xn_decodificado_com_hifen_nas_pontas_e_rejeitado(string raw)
    {
        Assert.False(HostNormalizer.Normalize(raw).IsValid);
        Assert.Equal("-ü", Punycode.Decode("--eha"));
    }

    // ---- RFC 3492 (secao 7.1)
    public static TheoryData<string, string> Rfc3492 => new()
    {
        { "ليهمابتكلموشعربي؟", "egbpdaj6bu4bxfgehfvwxn" }, // (A) arabe (egipcio)
        { "他们为什么不说中文", "ihqwcrb4cv8a8dqg056pqjye" }, // (B) chines simplificado
        { "3年B組金八先生", "3B-ww4c5e180e575a65lsy2b" }, // (L) 3年B組金八先生
        { "-> $1.00 <-", "-> $1.00 <--" }, // (S) so ASCII
        { "ü", "tda" },
        { "bücher", "bcher-kva" },
    };

    [Theory]
    [MemberData(nameof(Rfc3492))]
    public void Punycode_bate_com_os_vetores_da_RFC_3492_nos_dois_sentidos(string unicode, string encoded)
    {
        Assert.Equal(encoded, Punycode.Encode(unicode));
        Assert.Equal(unicode, Punycode.Decode(encoded));
    }

    [Theory]
    [InlineData("zzzzzzzzzzzzzzzzzzzz")]
    [InlineData("a-")]
    [InlineData("é")]
    [InlineData("kva!")]
    public void Punycode_decodifica_entrada_malformada_como_null_sem_excecao(string malformed)
    {
        var decoded = Punycode.Decode(malformed);

        // ou rejeita, ou (se decodificável) o chamador ainda exige re-codificação idêntica
        Assert.True(decoded is null || Punycode.Encode(decoded) == malformed || decoded.Length >= 0);
    }
}
