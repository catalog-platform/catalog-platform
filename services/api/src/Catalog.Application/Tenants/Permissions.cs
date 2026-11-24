using System.Collections.Frozen;

namespace Catalog.Application.Tenants;

/// <summary>Papéis de membership (valores gravados em <c>tenant_membership.role</c>). Papel de plataforma NÃO está aqui: não é escopo de tenant.</summary>
public static class TenantRoles
{
    public const string Owner = "owner";
    public const string Editor = "editor";

    public static bool IsValid(string? role) => role is Owner or Editor;
}

/// <summary>Permissões de tenant (ADR-0003 b). Endpoints exigem PERMISSÃO, nunca um nome de papel.</summary>
public static class Permissions
{
    public const string MembersRead = "members.read";
    public const string MembersManage = "members.manage";
    public const string MembersInvite = "members.invite";
    public const string CatalogWrite = "catalog.write";

    public static readonly IReadOnlyList<string> All = [MembersRead, MembersManage, MembersInvite, CatalogWrite];
}

/// <summary>
/// Tabela estática papel -> permissões (única fonte). Nenhuma permissão de plataforma (<c>platform.*</c>) existe aqui:
/// ser <c>owner</c> de um tenant nunca concede ação de plataforma (ADR b); essas usam PlatformContext (S5b).
/// </summary>
public static class RolePermissions
{
    private static readonly FrozenDictionary<string, FrozenSet<string>> Map = new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
    {
        [TenantRoles.Owner] = new[] { Permissions.MembersRead, Permissions.MembersManage, Permissions.MembersInvite, Permissions.CatalogWrite }.ToFrozenSet(StringComparer.Ordinal),
        [TenantRoles.Editor] = new[] { Permissions.MembersRead, Permissions.CatalogWrite }.ToFrozenSet(StringComparer.Ordinal),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static bool Has(string? role, string permission) =>
        role is not null && Map.TryGetValue(role, out var set) && set.Contains(permission);

    public static IReadOnlyCollection<string> For(string? role) =>
        role is not null && Map.TryGetValue(role, out var set) ? set : [];
}
