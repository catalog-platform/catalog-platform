using Catalog.Application.Errors;

namespace Catalog.Application.Platform;

/// <summary>Escopos de grant (<c>platform_access_grant.scope</c>).</summary>
public static class GrantScopes
{
    public const string Read = "read";
    public const string Write = "write";

    public static bool IsValid(string? scope) => scope is Read or Write;
}

/// <summary>Grant como o operador ou o owner o enxerga (sem e-mail, sem dado de outro tenant).</summary>
public sealed record GrantView(
    Guid Id,
    Guid TenantId,
    string TenantSlug,
    string Scope,
    string Status,
    bool Emergency,
    string Reason,
    DateTimeOffset StartsAt,
    DateTimeOffset ExpiresAt);

/// <summary>Dados mínimos para decidir o acesso de operador a um tenant (lidos por chave primária, SEM cache, a cada requisição).</summary>
public sealed record GrantAccess(
    Guid GrantId,
    Guid TenantId,
    string Scope,
    string Status,
    DateTimeOffset StartsAt,
    DateTimeOffset ExpiresAt,
    bool TenantActive)
{
    /// <summary>Defasagem tolerada entre o <c>now()</c> do banco (que grava <c>starts_at</c>) e o relógio da API.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(5);

    /// <summary>Vale agora: aprovado, tenant ativo, já iniciado (com a tolerância de relógio) e não vencido.</summary>
    public bool IsUsable(DateTimeOffset now) => Status == "approved" && TenantActive && now + ClockSkew >= StartsAt && now < ExpiresAt;
}

/// <summary>Cooldown após revogação e tetos diários de emergência, passados a <c>app.request_grant</c> (que também tem padrões próprios).</summary>
public sealed record EmergencyLimits(int CooldownMinutes, int MaxPerOperatorPerDay, int MaxPerTenantPerDay);

/// <summary>Lado do OPERADOR (contexto de plataforma, sem tenant): pedir, listar, cancelar o próprio pedido e ler o grant para o acesso.</summary>
public interface IPlatformGrantStore
{
    /// <summary>Resolve o tenant pelo slug (público) e chama <c>app.request_grant</c>. Só um operador (a função confere no banco).</summary>
    Task<Result<GrantView>> RequestAsync(Guid operatorId, string tenantSlug, string scope, string reason, int minutes, bool emergency, EmergencyLimits limits, CancellationToken cancellationToken);

    /// <summary>Um grant PRÓPRIO por id (sem o teto de listagem). <c>null</c> = não existe ou não é dele.</summary>
    Task<GrantView?> GetOwnAsync(Guid operatorId, Guid grantId, CancellationToken cancellationToken);

    Task<IReadOnlyList<GrantView>> ListOwnAsync(Guid operatorId, CancellationToken cancellationToken);

    /// <summary>Cancela o PRÓPRIO pedido ainda <c>requested</c> (<c>app.cancel_grant</c>). <c>false</c> = não existe, não é dele ou já não está pedido.</summary>
    Task<bool> CancelAsync(Guid operatorId, Guid grantId, CancellationToken cancellationToken);

    /// <summary>Lê o grant POR CHAVE PRIMÁRIA, só se for do operador. Sem cache: revogação/expiração valem na próxima requisição.</summary>
    Task<GrantAccess?> LoadForAccessAsync(Guid operatorId, Guid grantId, CancellationToken cancellationToken);

    /// <summary>Owners ativos do tenant (para avisar do pedido/emergência).</summary>
    Task<IReadOnlyList<Guid>> OwnerIdsAsync(Guid operatorId, Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>Lado do OWNER (contexto do tenant autenticado): ver, aprovar e revogar grants do PRÓPRIO tenant.</summary>
public interface ITenantGrantStore
{
    Task<IReadOnlyList<GrantView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Aprova um pedido <c>requested</c> não vencido (<c>approved_by_owner_id</c> = o owner do contexto). Emergência não se aprova.</summary>
    Task<Result<GrantView>> ApproveAsync(Guid grantId, DateTimeOffset now, string? traceId, CancellationToken cancellationToken);

    Task<Result> RevokeAsync(Guid grantId, string? traceId, CancellationToken cancellationToken);
}

/// <summary>
/// Auditoria do acesso de operador (ADR b, N2d): <c>audit_log</c> com <c>actor_kind='operator'</c>, gravada em transação SEPARADA, já confirmada,
/// ANTES de servir o dado. <c>false</c> (falha) = a requisição é negada.
/// </summary>
public interface IOperatorAccessAuditor
{
    Task<bool> RecordAsync(Guid tenantId, Guid operatorId, Guid grantId, string scope, string route, string? traceId, CancellationToken cancellationToken);
}
