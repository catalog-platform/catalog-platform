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
}
