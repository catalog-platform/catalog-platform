using Catalog.Application.Errors;

namespace Catalog.Application.Tenants;

/// <summary>Membro como a API devolve: sem e-mail, sem hash, sem dado de outro tenant (só id opaco do usuário, papel, estado, data).</summary>
public sealed record MemberView(Guid UserId, string Role, string Status, DateTimeOffset JoinedAt);

public sealed record MemberPage(IReadOnlyList<MemberView> Items, Guid? NextCursor);

public sealed record MemberQuery(string? Role, string? Status, Guid? After, int Limit);

/// <summary>
/// Membros do tenant do contexto autenticado (<see cref="ITenantContextAccessor"/>): o tenant NUNCA é parâmetro.
/// Recurso de outro tenant e recurso inexistente devolvem o MESMO resultado (<c>TENANT_NOT_FOUND</c>), pelo mesmo caminho e com o mesmo número de consultas.
/// </summary>
public interface IMemberStore
{
    Task<MemberPage> ListAsync(MemberQuery query, CancellationToken cancellationToken);

    Task<Result<MemberView>> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Desativa a membership (<c>status='disabled'</c>). Invariante: o último owner ativo não sai (<c>LAST_OWNER_REQUIRED</c>).</summary>
    Task<Result> DeactivateAsync(Guid userId, string? traceId, CancellationToken cancellationToken);

    /// <summary>Muda o papel. Invariante: o último owner ativo não é rebaixado (<c>LAST_OWNER_REQUIRED</c>).</summary>
    Task<Result<MemberView>> ChangeRoleAsync(Guid userId, string newRole, string? traceId, CancellationToken cancellationToken);
}
