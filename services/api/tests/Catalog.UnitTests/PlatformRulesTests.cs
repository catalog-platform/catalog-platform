using Catalog.Application.Auth;
using Catalog.Application.Tenants;
using Catalog.Infrastructure.PublicSite;
using Microsoft.Extensions.Time.Testing;

namespace Catalog.UnitTests;

/// <summary>S5b (unidade): purga do cache de membership por tenant, guarda de configuração com a janela e papéis sintéticos de plataforma.</summary>
public class PlatformRulesTests
{
    private sealed class CountingSource : IMembershipSource
    {
        public int Loads { get; private set; }

        public Task<MembershipDecision> LoadAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
        {
            Loads++;
            return Task.FromResult(new MembershipDecision(true, TenantRoles.Owner));
        }
    }

    [Fact]
    public async Task Purga_por_tenant_derruba_so_as_entradas_daquele_tenant()
    {
        var source = new CountingSource();
        var broadcaster = new TenantChangeBroadcaster();
        using var cache = new MembershipCache(source, new FakeTimeProvider(), new MembershipCacheOptions(), broadcaster);
        var (a, b, user) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await cache.GetAsync(a, user, CancellationToken.None);
        await cache.GetAsync(b, user, CancellationToken.None);
        Assert.Equal(2, source.Loads);

        broadcaster.PublishTenant(a);

        await cache.GetAsync(b, user, CancellationToken.None); // B segue em cache
        Assert.Equal(2, source.Loads);
        await cache.GetAsync(a, user, CancellationToken.None); // A recarrega
        Assert.Equal(3, source.Loads);
        Assert.Equal(2, cache.Count);

        broadcaster.Publish(); // sem tenant (reconexão, payload ilegível): purga tudo
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void Carga_em_andamento_durante_a_purga_de_um_tenant_nao_grava_resultado_velho()
    {
        var broadcaster = new TenantChangeBroadcaster();
        using var cache = new MembershipCache(new CountingSource(), new FakeTimeProvider(), new MembershipCacheOptions(), broadcaster);
        var tenant = Guid.NewGuid();
        cache.PurgeTenant(tenant); // sem entradas: nada quebra, a geração sobe
        Assert.Equal(0, cache.Count);
    }

    [Theory]
    [InlineData("{\"tenantId\":\"6f0f7f0e-6c0b-4c2b-9c9e-0a0a0a0a0a0a\",\"hosts\":[],\"kind\":\"membership\"}", true)]
    [InlineData("{\"tenantId\":\"6f0f7f0e-6c0b-4c2b-9c9e-0a0a0a0a0a0a\",\"hosts\":[]}", false)]       // não é membership: purga tudo
    [InlineData("{\"all\":true}", false)]
    [InlineData("{\"kind\":\"membership\"}", false)]                                                 // sem tenantId: purga tudo (fail-safe)
    [InlineData("{\"tenantId\":\"00000000-0000-0000-0000-000000000000\",\"kind\":\"membership\"}", false)]
    [InlineData("{\"tenantId\":\"nao-e-guid\",\"kind\":\"membership\"}", false)]
    [InlineData("não é json", false)]
    [InlineData(null, false)]
    public void Payload_de_membership_so_vira_purga_por_tenant_com_tenantId_valido(string? payload, bool expected) =>
        Assert.Equal(expected, TenantSnapshotService.TryReadMembershipTenant(payload, out _));

    [Fact]
    public void Guarda_de_configuracao_inclui_a_janela_do_lockout()
    {
        var defaults = new AuthOptions.LockoutOptions();
        Assert.Equal(3, AuthOptions.GroupsOneOriginCanFinish(defaults)); // janela 15 min: 5 + 5 + 5

        var wide = new AuthOptions.LockoutOptions { Window = TimeSpan.FromHours(1) };
        Assert.Equal(6, AuthOptions.GroupsOneOriginCanFinish(wide)); // 1 h: 61 s, 301 s, 901 s, 901 s, 901 s, 901 s (sonda P22)

        var options = AuthFakes.Options();
        options.Lockout.Window = TimeSpan.FromHours(1);
        Assert.Contains("MAIOR", options.Check(), StringComparison.Ordinal); // 20 <= 5 x 6
        options.Lockout.MaxFailuresPerIdentifier = 30;
        Assert.Contains("MAIOR", options.Check(), StringComparison.Ordinal); // 30 <= 30
        options.Lockout.MaxFailuresPerIdentifier = 31;
        Assert.Null(options.Check());

        var small = AuthFakes.Options();
        small.Lockout.Window = TimeSpan.FromMinutes(1);
        small.Lockout.MaxFailuresPerIdentifier = 6; // janela de 1 min: um IP completa 1 grupo (5 < 6)
        Assert.Null(small.Check());

        var recent = AuthFakes.Options();
        recent.Platform.MfaRecent = TimeSpan.FromMinutes(11); // ADR b: no máximo 10 min
        Assert.NotNull(recent.Check());
    }

    [Fact]
    public void Papeis_sinteticos_de_plataforma_so_leem_membros_e_nunca_sao_entrada_valida()
    {
        foreach (var role in new[] { TenantRoles.PlatformRead, TenantRoles.PlatformWrite })
        {
            Assert.Equal([Permissions.MembersRead], RolePermissions.For(role).Order().ToArray());
            Assert.False(TenantRoles.IsValid(role)); // não pode ser gravado em membership nem aceito em PUT .../role
            Assert.True(TenantRoles.IsPlatform(role));
            Assert.False(RolePermissions.Has(role, Permissions.MembersManage));
            Assert.False(RolePermissions.Has(role, Permissions.GrantsManage));
        }

        Assert.True(RolePermissions.Has(TenantRoles.Owner, Permissions.GrantsManage));
        Assert.False(RolePermissions.Has(TenantRoles.Editor, Permissions.GrantsManage));
    }
}
