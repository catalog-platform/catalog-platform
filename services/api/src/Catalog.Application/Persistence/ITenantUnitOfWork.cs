namespace Catalog.Application.Persistence;

/// <summary>
/// Executa trabalho de banco dentro de UMA transação com o contexto de tenant gravado (RLS). Falha fechada:
/// qualquer comando de DbContext de tenant fora dela é recusado pelo interceptor.
/// </summary>
public interface ITenantUnitOfWork
{
    /// <summary>
    /// Abre a transação dentro da estratégia de execução (retry), grava o contexto e roda <paramref name="work"/>.
    /// O trabalho pode ser repetido pela estratégia de retry: deve ser idempotente dentro da transação.
    /// </summary>
    Task<T> ExecuteAsync<T>(TenantContext context, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);

    /// <summary>
    /// Igual ao anterior (com <paramref name="mode"/>: <c>Read</c> = transação READ ONLY), mas o contexto vem do tenant AUTENTICADO da requisição (<c>ITenantContextAccessor</c>, montado pelo
    /// <c>TenantContextMiddleware</c>): tenant, usuário e modo nunca vêm de corpo, query, rota ou cabeçalho. Sem contexto autenticado,
    /// falha (fechado).
    /// </summary>
    Task<T> ExecuteAsync<T>(AccessMode mode, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}
