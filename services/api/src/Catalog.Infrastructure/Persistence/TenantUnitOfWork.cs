using Catalog.Application.Persistence;
using Catalog.Application.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Catalog.Infrastructure.Persistence;

public sealed class TenantUnitOfWork(TenantDbContext db, ITenantContextAccessor accessor) : ITenantUnitOfWork
{
    public Task<T> ExecuteAsync<T>(AccessMode mode, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        var current = accessor.Current ?? throw new TenantContextRequiredException();
        // Grant de LEITURA: a transação é READ ONLY seja qual for o modo pedido pelo código (imposto também no banco pela RLS/can_write).
        var effective = current.IsPlatform && current.PlatformScope != Catalog.Application.Platform.GrantScopes.Write ? AccessMode.Read : mode;
        return ExecuteAsync(new TenantContext(current.TenantId, current.UserId, effective), work, cancellationToken);
    }

    public async Task<T> ExecuteAsync<T>(TenantContext context, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(work);

        // I9: a transação manual vive DENTRO da estratégia de execução (retry), nunca fora.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var dbTransaction = (NpgsqlTransaction)transaction.GetDbTransaction();
            await TenantSession.ApplyAsync(dbTransaction.Connection!, dbTransaction, context, cancellationToken).ConfigureAwait(false);
            db.Scope.Enter(dbTransaction);
            try
            {
                var result = await work(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
            finally
            {
                db.Scope.Exit();
            }
        }).ConfigureAwait(false);
    }
}
