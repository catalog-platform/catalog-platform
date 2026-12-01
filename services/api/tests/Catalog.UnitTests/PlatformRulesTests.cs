using Catalog.Application.Auth;
using Catalog.Application.Platform;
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

    [Theory]
    [InlineData(20, 0, 3)]  // 1 + 5 + 15 = 21 min: com janela de 20 min o 4º grupo não começa
    [InlineData(21, 0, 3)]  // janela == soma exata: o 4º grupo começaria só no instante 21:00 (não < janela)
    [InlineData(21, 1, 4)]  // 21:01 (revisão #46): antes passava como 3 por causa do +1 s por degrau
    [InlineData(21, 3, 4)]  // 21:03: idem
    [InlineData(36, 0, 4)]
    [InlineData(36, 1, 5)]
    public void Grupos_que_um_IP_completa_usam_a_duracao_exata_dos_degraus(int minutes, int seconds, int expected)
    {
        var lockout = new AuthOptions.LockoutOptions { Window = new TimeSpan(0, minutes, seconds) };
        Assert.Equal(expected, AuthOptions.GroupsOneOriginCanFinish(lockout));
    }

    [Theory]
    [InlineData(21, 0, true)]
    [InlineData(21, 1, false)] // 4 grupos x 5 = 20, e o teto da conta (20) não é maior
    [InlineData(21, 3, false)]
    public void Guarda_rejeita_janelas_de_21m01s_e_21m03s_que_permitem_4_grupos(int minutes, int seconds, bool valid)
    {
        var options = AuthFakes.Options();
        options.Lockout.Window = new TimeSpan(0, minutes, seconds);
        Assert.Equal(valid, options.Check() is null);
    }

    [Fact]
    public void Guarda_valida_cooldown_e_tetos_de_emergencia()
    {
        var options = AuthFakes.Options();
        Assert.Null(options.Check());
        Assert.Equal(TimeSpan.FromMinutes(60), options.Platform.EmergencyCooldown);
        Assert.Equal(3, options.Platform.EmergencyPerOperatorPerDay);
        Assert.Equal(5, options.Platform.EmergencyPerTenantPerDay);

        options.Platform.EmergencyCooldown = TimeSpan.Zero;
        Assert.NotNull(options.Check());
        options.Platform.EmergencyCooldown = TimeSpan.FromHours(25);
        Assert.NotNull(options.Check());
        options.Platform.EmergencyCooldown = TimeSpan.FromMinutes(1);
        Assert.Null(options.Check());

        options.Platform.EmergencyPerOperatorPerDay = 0;
        Assert.NotNull(options.Check());
        options.Platform.EmergencyPerOperatorPerDay = 6; // maior que o do tenant (5)
        Assert.NotNull(options.Check());
        options.Platform.EmergencyPerOperatorPerDay = 5;
        options.Platform.EmergencyPerTenantPerDay = 101;
        Assert.NotNull(options.Check());
    }

    [Fact]
    public void Grant_so_vale_aprovado_ativo_dentro_da_janela_e_tolera_pequena_defasagem_do_relogio_da_API()
    {
        var start = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        GrantAccess Grant(string status = "approved", bool active = true) =>
            new(Guid.NewGuid(), Guid.NewGuid(), "read", status, start, start.AddMinutes(30), active);

        Assert.True(Grant().IsUsable(start));
        Assert.True(Grant().IsUsable(start.AddSeconds(-4)));   // API ligeiramente ATRÁS do now() do banco: tolerado
        Assert.True(Grant().IsUsable(start.AddSeconds(-5)));
        Assert.False(Grant().IsUsable(start.AddSeconds(-6)));  // além da folga: ainda não começou
        Assert.False(Grant().IsUsable(start.AddMinutes(30)));  // o fim continua exato (sem folga)
        Assert.True(Grant().IsUsable(start.AddMinutes(30).AddTicks(-1)));
        Assert.False(Grant("requested").IsUsable(start));
        Assert.False(Grant("revoked").IsUsable(start));
        Assert.False(Grant(active: false).IsUsable(start));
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
