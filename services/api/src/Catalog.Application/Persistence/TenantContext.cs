namespace Catalog.Application.Persistence;

/// <summary>Modo de acesso do contexto de banco (ADR-0003 d): <c>Read</c> vira transação READ ONLY.</summary>
public enum AccessMode
{
    Write,
    Read,
}

/// <summary>
/// Contexto que a aplicação grava no banco por transação (<c>set_config(..., true)</c>). O tenant NUNCA vem do corpo
/// da requisição: é montado pelo servidor. <c>TenantId</c> e <c>UserId</c> podem ser nulos (caminhos anteriores ao contexto).
/// </summary>
public sealed record TenantContext(Guid? TenantId, Guid? UserId, AccessMode Mode = AccessMode.Write);
