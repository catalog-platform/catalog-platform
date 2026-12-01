using System.Collections.Frozen;

namespace Catalog.Application.Tenants;

/// <summary>Papéis de membership (valores gravados em <c>tenant_membership.role</c>). Papel de plataforma NÃO está aqui: não é escopo de tenant.</summary>
public static class TenantRoles
{
    public const string Owner = "owner";
    public const string Editor = "editor";

    /// <summary>
    /// Papéis SINTÉTICOS do acesso de operador por grant (S5b): existem só no contexto montado pelo servidor a partir do grant; nunca são
    /// gravados em <c>tenant_membership</c> nem aceitos como entrada (<see cref="IsValid"/> não os reconhece).
    /// </summary>
    public const string PlatformRead = "platform_read";
    public const string PlatformWrite = "platform_write";

    public static bool IsValid(string? role) => role is Owner or Editor;

    public static bool IsPlatform(string? role) => role is PlatformRead or PlatformWrite;
}

/// <summary>Permissões de tenant (ADR-0003 b). Endpoints exigem PERMISSÃO, nunca um nome de papel.</summary>
public static class Permissions
{
    public const string MembersRead = "members.read";
    public const string MembersManage = "members.manage";
    public const string MembersInvite = "members.invite";
    public const string CatalogWrite = "catalog.write";

    /// <summary>Ver, aprovar e revogar grants de operador do PRÓPRIO tenant (só owner; S5b).</summary>
    public const string GrantsManage = "grants.manage";

    /// <summary>Pedir, listar e cancelar o PRÓPRIO pedido de domínio do tenant (só owner; a verificação é do operador; S5c).</summary>
    public const string DomainsManage = "domains.manage";

    public static readonly IReadOnlyList<string> All = [MembersRead, MembersManage, MembersInvite, CatalogWrite, GrantsManage, DomainsManage];
}

/// <summary>
/// Tabela estática papel -> permissões (única fonte). Nenhuma permissão de plataforma (<c>platform.*</c>) existe aqui:
/// ser <c>owner</c> de um tenant nunca concede ação de plataforma (ADR b); essas usam PlatformContext (S5b).
/// </summary>
public static class RolePermissions
{
    private static readonly FrozenDictionary<string, FrozenSet<string>> Map = new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
    {
        [TenantRoles.Owner] = new[] { Permissions.MembersRead, Permissions.MembersManage, Permissions.MembersInvite, Permissions.CatalogWrite, Permissions.GrantsManage, Permissions.DomainsManage }.ToFrozenSet(StringComparer.Ordinal),
        // Operador com grant: SÓ leitura de membros. Nenhuma permissão de escrita nem de gestão de grants (nem com scope write: sem rota que a use ainda).
        [TenantRoles.PlatformRead] = new[] { Permissions.MembersRead }.ToFrozenSet(StringComparer.Ordinal),
        [TenantRoles.PlatformWrite] = new[] { Permissions.MembersRead }.ToFrozenSet(StringComparer.Ordinal),
        [TenantRoles.Editor] = new[] { Permissions.MembersRead, Permissions.CatalogWrite }.ToFrozenSet(StringComparer.Ordinal),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static bool Has(string? role, string permission) =>
        role is not null && Map.TryGetValue(role, out var set) && set.Contains(permission);

    public static IReadOnlyCollection<string> For(string? role) =>
        role is not null && Map.TryGetValue(role, out var set) ? set : [];
}
