using Catalog.Domain.Hosting;

namespace Catalog.UnitTests;

/// <summary>S2, aceite de unidade (T3): tabela de entradas -> host canônico ou rejeição (HOST_INVALID).</summary>
public class HostNormalizerTests
{
    private static string Labels(params int[] sizes) => string.Join('.', sizes.Select(n => new string('a', n)));

    public static TheoryData<string, string> Accepted => new()
    {
        { "Loja.Exemplo.com.", "loja.exemplo.com" },
        { "a.com:443", "a.com" },
        { "A.COM:8443", "a.com" },
        { "xn--bcher-kva.example", "xn--bcher-kva.example" },
        { "XN--BCHER-KVA.Example", "xn--bcher-kva.example" },
        { "bücher.example", "xn--bcher-kva.example" },
        { "BÜCHER.Example:443", "xn--bcher-kva.example" },
        { "loja-a.example.test", "loja-a.example.test" },
        { "localhost", "localhost" },
        { "padaria-do-ze.com.br.", "padaria-do-ze.com.br" },
        { "empadas.açaí.com.br", "empadas.xn--aa-4iaz.com.br" },
    };

    public static TheoryData<string?> Rejected => new()
    {
        { "a.com, b.com" },
        { "a.com,b.com" },
        { "a.com b.com" },
        { " a.com" },
        { "a.com@evil.test" },
        { "user@a.com" },
        { "a.com#x" },
        { "a.com/x" },
        { "a.com\\x" },
        { "a.com?x=1" },
        { "a\u0001.com" },
        { "a.com\n" },
        { "a.com\r\nX-Evil: 1" },
        { "a\u0000.com" },
        { "a.com\t" },
        { string.Empty },
        { "   " },
        { null },
        { "." },
        { ":443" },
        { "a.com:" },
        { "a.com:0" },
        { "a.com:99999" },
        { "a.com:44x" },
        { "a:b:c" },
        { "[::1]" },
        { "127.0.0.1" },
        { "127.0.0.1:8080" },
        { "a..com" },
        { ".a.com" },
        { "a.com.." },
        { "-a.com" },
        { "a-.com" },
        { "a_b.com" },
        { "*.a.com" },
        { "a%2e.com" },
        { "xn--" },
        { "xn--ab--" },
        { "xn----eha.example" },
        { "xn----dha.example" },
        { "xn--a.com" },
        { "bücher.example" }, // acento decomposto: só pré-composto passa (uma grafia por host)
        { "a.com​" },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void Entradas_validas_viram_o_host_canonico(string raw, string expected)
    {
        var result = HostNormalizer.Normalize(raw);

        Assert.True(result.IsValid, result.Reason);
        Assert.Equal(expected, result.Host);
        // idempotente: o canônico normaliza para si mesmo (mesma função no cadastro e na chave de cache).
        Assert.Equal(expected, HostNormalizer.Normalize(result.Host).Host);
    }

    [Theory]
    [MemberData(nameof(Rejected))]
    public void Entradas_invalidas_sao_rejeitadas(string? raw)
    {
        var result = HostNormalizer.Normalize(raw);

        Assert.False(result.IsValid);
        Assert.Equal(string.Empty, result.Host);
        Assert.False(string.IsNullOrEmpty(result.Reason));
    }

    [Fact]
    public void Limite_de_253_caracteres_aceita_253_e_rejeita_254()
    {
        var ok = Labels(63, 63, 63, 61); // 63+1+63+1+63+1+61 = 253
        var tooLong = Labels(63, 63, 63, 62); // 254

        Assert.Equal(253, ok.Length);
        Assert.Equal(254, tooLong.Length);
        Assert.True(HostNormalizer.Normalize(ok).IsValid);
        Assert.False(HostNormalizer.Normalize(tooLong).IsValid);
        // 253 + ponto final = 254 crus, mas o host canônico tem 253: vale.
        Assert.True(HostNormalizer.Normalize(ok + ".").IsValid);
        Assert.False(HostNormalizer.Normalize(new string('a', 5000)).IsValid);
    }

    [Fact]
    public void Rotulo_com_64_caracteres_e_rejeitado()
    {
        Assert.False(HostNormalizer.Normalize(new string('a', 64) + ".com").IsValid);
        Assert.True(HostNormalizer.Normalize(new string('a', 63) + ".com").IsValid);
    }

    [Fact]
    public void Maiusculas_e_minusculas_dao_o_mesmo_host_e_o_mesmo_resultado_em_qualquer_ordem()
    {
        var inputs = new[] { "LOJA.com", "loja.COM.", "Loja.Com:443", "loja.com" };

        Assert.All(inputs, i => Assert.Equal("loja.com", HostNormalizer.Normalize(i).Host));
    }
}
