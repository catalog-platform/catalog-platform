using System.Data.Common;

namespace Catalog.Infrastructure.Persistence;

/// <summary>Transação com contexto de tenant atualmente ativa neste escopo (1 por DbContext). Lida pelo interceptor.</summary>
public sealed class TenantScopeState
{
    public DbTransaction? Current { get; private set; }

    internal void Enter(DbTransaction transaction) => Current = transaction;

    internal void Exit() => Current = null;
}

/// <summary>Comando de DbContext de tenant executado fora de transação com contexto gravado (falha fechada).</summary>
public sealed class TenantContextRequiredException()
    : InvalidOperationException("Comando de banco de tenant recusado: sem transação com contexto de tenant (use ITenantUnitOfWork).");
