using Catalog.Application.Errors;

namespace Catalog.Application.Platform;

/// <summary>Tenant como o operador o enxerga (sem membros, sem dado de loja).</summary>
public sealed record TenantView(Guid Id, string Slug, string DisplayName, string Status, DateTimeOffset CreatedAt);

/// <summary>Domínio cadastrado. <c>ExpiresAt</c> só existe enquanto <c>pending</c> (7 dias); o token NUNCA volta nesta forma.</summary>
public sealed record DomainView(Guid Id, Guid TenantId, string Hostname, string Status, bool IsPrimary, DateTimeOffset? ExpiresAt, DateTimeOffset? VerifiedAt);

/// <summary>Resultado da verificação: <c>Verified</c>, <c>Mismatch</c> (token diferente) ou <c>Expired</c> (passou dos 7 dias; o hostname foi liberado).</summary>
public enum DomainVerificationOutcome
{
    Verified,
    Mismatch,
    Expired,
}

/// <summary>Lado do OPERADOR (contexto de plataforma, sem tenant): ciclo de vida do tenant e domínios, só por funções definer (dona <c>catalog_definer</c>).</summary>
public interface IPlatformTenantStore
{
    Task<IReadOnlyList<TenantView>> ListAsync(Guid operatorId, CancellationToken cancellationToken);

    Task<Result<TenantView>> CreateAsync(Guid operatorId, string slug, string displayName, CancellationToken cancellationToken);

    /// <summary>Suspende (<c>true</c>) ou reativa (<c>false</c>). Transição inválida = <c>STATE_INVALID</c>.</summary>
    Task<Result<TenantView>> SetSuspendedAsync(Guid operatorId, Guid tenantId, bool suspend, CancellationToken cancellationToken);

    Task<Result<Guid>> InviteFirstOwnerAsync(Guid operatorId, Guid tenantId, string emailNormalized, byte[] tokenHash, CancellationToken cancellationToken);

    Task<IReadOnlyList<DomainView>> ListDomainsAsync(Guid operatorId, Guid tenantId, CancellationToken cancellationToken);

    Task<Result<DomainView>> RegisterDomainAsync(Guid operatorId, Guid tenantId, string hostname, byte[] tokenHash, CancellationToken cancellationToken);

    Task<Result<DomainVerificationOutcome>> VerifyDomainAsync(Guid operatorId, Guid domainId, byte[] tokenHash, bool primary, CancellationToken cancellationToken);

    Task<Result<DomainView>> GetDomainAsync(Guid operatorId, Guid domainId, CancellationToken cancellationToken);

    Task<Result> RemoveDomainAsync(Guid operatorId, Guid domainId, CancellationToken cancellationToken);
}

/// <summary>Lado do OWNER (contexto do tenant autenticado): pedir, listar e cancelar domínios do PRÓPRIO tenant. Não verifica (T8).</summary>
public interface ITenantDomainStore
{
    Task<IReadOnlyList<DomainView>> ListAsync(CancellationToken cancellationToken);

    Task<Result<DomainView>> RequestAsync(string hostname, byte[] tokenHash, CancellationToken cancellationToken);

    Task<Result> CancelAsync(Guid domainId, CancellationToken cancellationToken);
}
