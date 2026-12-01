using Catalog.Application.Tenants;
using Catalog.Domain.Hosting;

namespace Catalog.UnitTests;

/// <summary>S5c (unidade): cadastro de domínio (T7/T8, N3) e a permissão nova.</summary>
public class DomainRegistrationPolicyTests
{
    [Theory]
    [InlineData("loja.exemplo.com.br", "loja.exemplo.com.br")]
    [InlineData("LOJA.Exemplo.com.", "loja.exemplo.com")]
    [InlineData("bücher.exemplo.com", "xn--bcher-kva.exemplo.com")]
    [InlineData("xn--bcher-kva.exemplo.com", "xn--bcher-kva.exemplo.com")]       // Unicode e punycode convergem para o MESMO host
    [InlineData("яндекс.рф", "xn--d1acpjx3f.xn--p1ai")]                          // cirílico puro (não confundível: tem letras sem par latino)
    [InlineData("a.b", "a.b")]
    public void Aceita_e_devolve_o_host_canonico_em_punycode(string raw, string expected)
    {
        var result = DomainRegistrationPolicy.Validate(raw);
        Assert.True(result.IsValid, result.Reason);
        Assert.Equal(expected, result.Hostname);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("loja.exemplo.com:8080")]                // porta
    [InlineData("loja")]                                  // rótulo único
    [InlineData("intranet.")]                             // rótulo único com ponto final
    [InlineData("localhost")]
    [InlineData("api.localhost")]
    [InlineData("impressora.local")]
    [InlineData("db.internal")]
    [InlineData("1.0.0.127.in-addr.arpa")]
    [InlineData("loja.invalid")]
    [InlineData("127.0.0.1")]                             // IP decimal
    [InlineData("2130706433")]                            // IP decimal inteiro (também rótulo único)
    [InlineData("0x7f.0x0.0x0.0x1")]                      // IP hexadecimal
    [InlineData("0x7f000001.com.123")]                    // TLD numérico
    [InlineData("010.0.0.1")]                             // octal
    [InlineData("a.com, b.com")]                          // lista
    [InlineData("a.com@evil.com")]
    [InlineData("a.com#x")]
    [InlineData("a b.com")]
    [InlineData("a.com/x")]
    [InlineData("*.exemplo.com")]
    [InlineData("a_b.exemplo.com")]
    public void Rejeita_porta_rotulo_unico_ip_reservado_e_lixo(string? raw)
    {
        var result = DomainRegistrationPolicy.Validate(raw);
        Assert.False(result.IsValid);
        Assert.Equal(string.Empty, result.Hostname);
        Assert.NotNull(result.Reason);
    }

    [Theory]
    [InlineData("аpple.com")]                              // 'а' cirílico + 'pple' latino
    [InlineData("pаypal.com")]                             // 'а' cirílico no meio de latino
    [InlineData("gοogle.com")]                             // 'ο' grego
    [InlineData("exemplo-αβ.com")]                         // latino + grego no mesmo rótulo
    public void Rejeita_rotulo_de_escrita_mista(string raw)
    {
        var result = DomainRegistrationPolicy.Validate(raw);
        Assert.False(result.IsValid);
        Assert.Equal("escrita-mista", result.Reason);
    }

    [Theory]
    [InlineData("аррӏе.com")]                              // todo em letras cirílicas que imitam o latim
    [InlineData("сор.com")]
    public void Rejeita_rotulo_inteiro_confundivel_com_latim(string raw)
    {
        var result = DomainRegistrationPolicy.Validate(raw);
        Assert.False(result.IsValid);
        Assert.Equal("confundivel", result.Reason);
    }

    [Fact]
    public void Punycode_malformado_e_rejeitado_mesmo_na_forma_ASCII()
    {
        Assert.False(DomainRegistrationPolicy.Validate("xn--a.exemplo.com").IsValid);
        Assert.False(DomainRegistrationPolicy.Validate("xn--!!.exemplo.com").IsValid);
    }

    [Fact]
    public void Sufixos_configurados_bloqueiam_o_dominio_da_plataforma_e_seus_subdominios_mas_nao_o_vizinho()
    {
        string[] blocked = ["plataforma.exemplo", ".Admin.Outro.com."];
        Assert.False(DomainRegistrationPolicy.Validate("plataforma.exemplo", blocked).IsValid);
        Assert.False(DomainRegistrationPolicy.Validate("loja.plataforma.exemplo", blocked).IsValid);
        Assert.False(DomainRegistrationPolicy.Validate("admin.outro.com", blocked).IsValid);
        Assert.True(DomainRegistrationPolicy.Validate("outraplataforma.exemplo", blocked).IsValid);
        Assert.True(DomainRegistrationPolicy.Validate("loja.outro.com", blocked).IsValid);
    }

    [Fact]
    public void Permissao_de_dominio_e_so_do_owner_e_o_operador_com_grant_nao_a_tem()
    {
        Assert.True(RolePermissions.Has(TenantRoles.Owner, Permissions.DomainsManage));
        Assert.False(RolePermissions.Has(TenantRoles.Editor, Permissions.DomainsManage));
        Assert.False(RolePermissions.Has(TenantRoles.PlatformRead, Permissions.DomainsManage));
        Assert.False(RolePermissions.Has(TenantRoles.PlatformWrite, Permissions.DomainsManage));
        Assert.Contains(Permissions.DomainsManage, Permissions.All);
    }

    [Fact]
    public void Guarda_de_configuracao_rejeita_sufixo_bloqueado_vazio_ou_com_curinga()
    {
        var options = AuthFakes.Options();
        Assert.Null(options.Check());
        options.Platform.BlockedDomainSuffixes = ["plataforma.exemplo"];
        Assert.Null(options.Check());
        foreach (var bad in new[] { "", "  ", "*.exemplo.com", "a/b.com", "ab" })
        {
            options.Platform.BlockedDomainSuffixes = [bad];
            Assert.NotNull(options.Check());
        }
    }
}
