namespace Catalog.Application.Tenants;

/// <summary>
/// Contexto de tenant da requisição, montado SÓ pelo <c>TenantContextMiddleware</c>: tenant do claim <c>active_tenant</c> do ticket
/// (gravado pelo servidor), usuário do ticket e papel da MEMBERSHIP no banco (nunca de claim, corpo, query, rota ou cabeçalho).
/// </summary>
public sealed record AuthenticatedTenant(Guid TenantId, Guid UserId, string Role, Guid? GrantId = null, string? PlatformScope = null)
{
    /// <summary>Acesso de OPERADOR por grant (PlatformContext): o papel é sintético e o modo de banco segue o escopo do grant (read = transação READ ONLY).</summary>
    public bool IsPlatform => GrantId is not null;

    public bool Can(string permission) => RolePermissions.Has(Role, permission);
}

/// <summary>Guarda o contexto da requisição (escopo = requisição). Escrito uma vez pelo middleware.</summary>
public interface ITenantContextAccessor
{
    AuthenticatedTenant? Current { get; }

    void Assign(AuthenticatedTenant context);
}

public sealed class TenantContextAccessor : ITenantContextAccessor
{
    public AuthenticatedTenant? Current { get; private set; }

    public void Assign(AuthenticatedTenant context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Current is not null)
        {
            throw new InvalidOperationException("O contexto de tenant da requisição já foi definido.");
        }

        Current = context;
    }
}

/// <summary>Resposta da fonte de membership: ativa só se a membership E o tenant estão ativos.</summary>
public sealed record MembershipDecision(bool Active, string? Role)
{
    public static readonly MembershipDecision Denied = new(false, null);
}

/// <summary>Fonte da decisão (banco, papel <c>catalog_app</c>, contexto do próprio usuário + tenant, transação somente leitura).</summary>
public interface IMembershipSource
{
    Task<MembershipDecision> LoadAsync(Guid tenantId, Guid userId, CancellationToken cancellationToken);
}

/// <summary>Tenant do qual o usuário é membro ativo (dado do PRÓPRIO usuário).</summary>
public sealed record UserTenant(Guid TenantId, string Slug, string DisplayName, string Role);

/// <summary>Memberships ativas do usuário autenticado (política <c>m_own</c>: contexto sem tenant). Nunca lista de outro usuário.</summary>
public interface IUserTenantDirectory
{
    Task<IReadOnlyList<UserTenant>> ListActiveAsync(Guid userId, CancellationToken cancellationToken);

    Task<UserTenant?> FindActiveAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken);
}

public sealed class MembershipCacheOptions
{
    public const string SectionName = "TenantContext";

    /// <summary>Teto de vida da decisão em cache (ADR b: ≤ 60 s). A purga por NOTIFY derruba antes.</summary>
    public TimeSpan CacheTtl { get; set; } = TimeSpan.FromSeconds(60);

    public static bool IsValid(MembershipCacheOptions o) => o.CacheTtl > TimeSpan.Zero && o.CacheTtl <= TimeSpan.FromSeconds(60);
}
