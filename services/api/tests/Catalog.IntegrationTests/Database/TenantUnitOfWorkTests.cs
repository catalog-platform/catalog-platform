using Catalog.Application.Persistence;
using Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>S1 item 9 e ITenantUnitOfWork: o DbContext de tenant só roda dentro de transação com contexto.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TenantUnitOfWorkTests(DatabaseFixture db)
{
    private TestSeed Seed => db.Seed;

    public static TheoryData<Route> Routes => new() { Route.Direct, Route.PgBouncer };

    private ServiceProvider Provider(Route route)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{DatabaseConnectionNames.App}"] = db.AppConnectionString(route),
            [$"ConnectionStrings:{DatabaseConnectionNames.Auth}"] = db.ConnectionString("catalog_auth", route),
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddCatalogPersistence();
        return services.BuildServiceProvider();
    }

    // ---- Item 9
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Item9_comando_de_DbContext_de_tenant_fora_de_transacao_com_contexto_falha(Route route)
    {
        await using var provider = Provider(route);
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantDbContext>();

        // Sem transação alguma.
        await Assert.ThrowsAsync<TenantContextRequiredException>(() => context.AuditLog.CountAsync());
        // Com transação própria, mas SEM o contexto gravado: também falha (o banco devolveria 0 linhas; aqui falha antes).
        await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var manual = await context.Database.BeginTransactionAsync();
            await Assert.ThrowsAsync<TenantContextRequiredException>(() => context.Memberships.ToListAsync());
            await Assert.ThrowsAsync<TenantContextRequiredException>(() => context.Database.ExecuteSqlRawAsync("DELETE FROM audit_log"));
        });
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Unit_of_work_grava_o_contexto_e_o_DbContext_ve_so_o_proprio_tenant(Route route)
    {
        await using var provider = Provider(route);
        await using var scope = provider.CreateAsyncScope();
        var uow = scope.ServiceProvider.GetRequiredService<ITenantUnitOfWork>();
        var context = scope.ServiceProvider.GetRequiredService<TenantDbContext>();

        var tenantsA = await uow.ExecuteAsync(new TenantContext(Seed.TenantA, Seed.OwnerA),
            async ct => await context.AuditLog.Select(a => a.TenantId).Distinct().ToListAsync(ct), CancellationToken.None);
        var tenantsB = await uow.ExecuteAsync(new TenantContext(Seed.TenantB, Seed.OwnerB),
            async ct => await context.Memberships.Select(m => m.TenantId).Distinct().ToListAsync(ct), CancellationToken.None);

        Assert.Equal([Seed.TenantA], tenantsA);
        Assert.Equal([Seed.TenantB], tenantsB);

        // Terminado o ExecuteAsync, o escopo se fecha: novo comando sem contexto falha.
        await Assert.ThrowsAsync<TenantContextRequiredException>(() => context.AuditLog.CountAsync());
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Unit_of_work_em_modo_leitura_vira_transacao_READ_ONLY(Route route)
    {
        await using var provider = Provider(route);
        await using var scope = provider.CreateAsyncScope();
        var uow = scope.ServiceProvider.GetRequiredService<ITenantUnitOfWork>();
        var context = scope.ServiceProvider.GetRequiredService<TenantDbContext>();

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => uow.ExecuteAsync(new TenantContext(Seed.TenantA, Seed.OwnerA, AccessMode.Read), async ct =>
        {
            context.AuditLog.Add(new AuditLogRow { TenantId = Seed.TenantA, ActorKind = "operator", Action = "x", EntityType = "x" });
            await context.SaveChangesAsync(ct);
            return 0;
        }, CancellationToken.None));

        var postgres = Assert.IsType<PostgresException>(ex is DbUpdateException ? ex.InnerException : ex);
        Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, postgres.SqlState);
    }

    [Fact]
    public async Task Unit_of_work_escreve_dentro_do_tenant_e_a_RLS_barra_o_tenant_errado()
    {
        await using var provider = Provider(Route.Direct);
        await using var scope = provider.CreateAsyncScope();
        var uow = scope.ServiceProvider.GetRequiredService<ITenantUnitOfWork>();
        var context = scope.ServiceProvider.GetRequiredService<TenantDbContext>();

        await uow.ExecuteAsync(new TenantContext(Seed.TenantA, Seed.OwnerA), async ct =>
        {
            context.AuditLog.Add(new AuditLogRow { TenantId = Seed.TenantA, ActorUserId = Seed.OwnerA, Action = "uow.ok", EntityType = "x" });
            return await context.SaveChangesAsync(ct);
        }, CancellationToken.None);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => uow.ExecuteAsync(new TenantContext(Seed.TenantA, Seed.OwnerA), async ct =>
        {
            context.AuditLog.Add(new AuditLogRow { TenantId = Seed.TenantB, Action = "uow.cross", EntityType = "x" });
            return await context.SaveChangesAsync(ct);
        }, CancellationToken.None));
        var postgres = Assert.IsType<PostgresException>(ex is DbUpdateException ? ex.InnerException : ex);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, postgres.SqlState);
    }
}
