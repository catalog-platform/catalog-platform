using Catalog.Application.Tenants;
using Catalog.Infrastructure.PublicSite;
using Microsoft.Extensions.Time.Testing;

namespace Catalog.UnitTests;

public class TenantRulesTests
{
    private static readonly Guid Tenant = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
    private static readonly Guid User = Guid.Parse("a1000000-0000-0000-0000-000000000001");

    // ---- permissões: papel -> permissão (única fonte)
    [Fact]
    public void Owner_tem_todas_as_permissoes_de_tenant_e_editor_nao_gerencia_nem_convida()
    {
        foreach (var permission in Permissions.All)
        {
            Assert.True(RolePermissions.Has(TenantRoles.Owner, permission), permission);
        }

        Assert.True(RolePermissions.Has(TenantRoles.Editor, Permissions.MembersRead));
        Assert.True(RolePermissions.Has(TenantRoles.Editor, Permissions.CatalogWrite));
        Assert.False(RolePermissions.Has(TenantRoles.Editor, Permissions.MembersManage)); // editor não vira owner nem remove ninguém
        Assert.False(RolePermissions.Has(TenantRoles.Editor, Permissions.MembersInvite)); // editor não cria convite (owner nem editor): rota na S6
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("operator")]
    [InlineData("platform_operator")]
    [InlineData("PlatformOperator")]
    [InlineData("OWNER")]
    [InlineData("admin")]
    public void Papel_desconhecido_ou_de_plataforma_nao_tem_nenhuma_permissao_de_tenant(string? role)
    {
        Assert.False(TenantRoles.IsValid(role));
        Assert.Empty(RolePermissions.For(role));
        foreach (var permission in Permissions.All)
        {
            Assert.False(RolePermissions.Has(role, permission), $"{role}/{permission}");
        }
    }

    [Fact]
    public void Nenhuma_permissao_de_plataforma_existe_na_tabela_de_papeis_de_tenant()
    {
        Assert.All(Permissions.All, p => Assert.DoesNotContain("platform", p, StringComparison.OrdinalIgnoreCase));
        foreach (var role in new[] { TenantRoles.Owner, TenantRoles.Editor })
        {
            Assert.All(RolePermissions.For(role), p => Assert.DoesNotContain("platform", p, StringComparison.OrdinalIgnoreCase));
        }

        Assert.False(new AuthenticatedTenant(Tenant, User, TenantRoles.Editor).Can(Permissions.MembersManage));
        Assert.True(new AuthenticatedTenant(Tenant, User, TenantRoles.Owner).Can(Permissions.MembersManage));
    }

    [Fact]
    public void Contexto_de_tenant_da_requisicao_so_pode_ser_definido_uma_vez()
    {
        var accessor = new TenantContextAccessor();
        Assert.Null(accessor.Current);
        accessor.Assign(new AuthenticatedTenant(Tenant, User, TenantRoles.Owner));
        Assert.Throws<InvalidOperationException>(() => accessor.Assign(new AuthenticatedTenant(Guid.NewGuid(), User, TenantRoles.Owner)));
        Assert.Equal(Tenant, accessor.Current!.TenantId);
    }

    // ---- cache de membership: TTL e purga
    private sealed class FakeSource : IMembershipSource
    {
        public int Loads;
        public MembershipDecision Next = new(true, TenantRoles.Owner);
        public Action? DuringLoad;

        public Task<MembershipDecision> LoadAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Loads);
            var answer = Next;
            DuringLoad?.Invoke();
            return Task.FromResult(answer);
        }
    }

    private static (MembershipCache Cache, FakeSource Source, FakeTimeProvider Time, TenantChangeBroadcaster Broadcaster) Build(TimeSpan? ttl = null)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        var source = new FakeSource();
        var broadcaster = new TenantChangeBroadcaster();
        return (new MembershipCache(source, time, new MembershipCacheOptions { CacheTtl = ttl ?? TimeSpan.FromSeconds(60) }, broadcaster), source, time, broadcaster);
    }

    [Fact]
    public async Task Cache_guarda_a_decisao_por_no_maximo_60s_com_FakeTimeProvider()
    {
        var (cache, source, time, _) = Build();
        Assert.True((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active);
        Assert.True((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active);
        Assert.Equal(1, source.Loads);

        source.Next = MembershipDecision.Denied;
        time.Advance(TimeSpan.FromSeconds(59));
        Assert.True((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active); // ainda dentro do TTL
        time.Advance(TimeSpan.FromSeconds(1)); // 60 s: vencido
        Assert.False((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active);
        Assert.Equal(2, source.Loads);
    }

    [Fact]
    public async Task Cache_e_por_tenant_e_usuario_e_a_negativa_tambem_fica_em_cache()
    {
        var (cache, source, _, _) = Build();
        source.Next = MembershipDecision.Denied;
        Assert.False((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active);
        Assert.False((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active);
        Assert.Equal(1, source.Loads); // negativa em cache: ticket antigo não vira consulta por requisição

        source.Next = new MembershipDecision(true, TenantRoles.Editor);
        Assert.True((await cache.GetAsync(Guid.NewGuid(), User, CancellationToken.None)).Active); // outra chave
        Assert.True((await cache.GetAsync(Tenant, Guid.NewGuid(), CancellationToken.None)).Active);
        Assert.Equal(3, source.Loads);
    }

    [Fact]
    public async Task Publicar_mudanca_purga_o_cache_na_hora()
    {
        var (cache, source, _, broadcaster) = Build();
        Assert.True((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active);
        source.Next = MembershipDecision.Denied;

        broadcaster.Publish();

        Assert.Equal(0, cache.Count);
        Assert.False((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active); // sem esperar o TTL
    }

    [Fact]
    public async Task Purga_durante_uma_carga_descarta_o_resultado_dessa_carga()
    {
        var (cache, source, _, broadcaster) = Build();
        source.DuringLoad = broadcaster.Publish; // a mudança chega ENQUANTO a carga lê (resultado possivelmente anterior ao commit)
        Assert.True((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active);
        Assert.Equal(0, cache.Count); // não ficou em cache

        source.DuringLoad = null;
        source.Next = MembershipDecision.Denied;
        Assert.False((await cache.GetAsync(Tenant, User, CancellationToken.None)).Active);
    }

    [Fact]
    public void Cache_descartado_deixa_de_ouvir_o_broadcaster()
    {
        var (cache, _, _, broadcaster) = Build();
        cache.Dispose();
        broadcaster.Publish(); // sem exceção e sem efeito
        Assert.Equal(0, cache.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public void Opcao_de_TTL_fora_de_0_a_60s_e_invalida(int seconds) =>
        Assert.False(MembershipCacheOptions.IsValid(new MembershipCacheOptions { CacheTtl = TimeSpan.FromSeconds(seconds) }));

    [Fact]
    public void Opcao_de_TTL_padrao_e_60s_e_valida()
    {
        var options = new MembershipCacheOptions();
        Assert.Equal(TimeSpan.FromSeconds(60), options.CacheTtl);
        Assert.True(MembershipCacheOptions.IsValid(options));
    }

    // ---- payload do NOTIFY
    [Theory]
    [InlineData("{\"tenantId\" : \"x\", \"hosts\" : [], \"kind\" : \"membership\"}", true)]
    [InlineData("{\"kind\":\"membership\"}", true)]
    [InlineData("{\"tenantId\":\"x\",\"hosts\":[\"a.com\"]}", false)]
    [InlineData("{\"all\":true}", false)]
    [InlineData("{\"kind\":1}", false)]
    [InlineData("[]", false)]
    [InlineData("nao e json", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Payload_so_de_membership_nao_recarrega_o_snapshot_e_qualquer_outro_recarrega(string? payload, bool membershipOnly) =>
        Assert.Equal(membershipOnly, TenantSnapshotService.IsMembershipOnly(payload));
}
