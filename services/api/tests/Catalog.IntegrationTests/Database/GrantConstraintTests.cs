using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>S1 item 10: CHECKs de platform_access_grant. Rodam como administrador (RLS não se aplica; CHECK e FK sim) e sempre dão rollback.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class GrantConstraintTests(DatabaseFixture db)
{
    private TestSeed Seed => db.Seed;

    /// <summary>Insere um grant e devolve o SQLSTATE (null se aceito). A transação sempre é desfeita.</summary>
    private async Task<string?> TryInsertAsync(string scope, string status, bool emergency, string window, Guid? approver, Guid? operatorUser = null)
    {
        await using var admin = db.AdminSource();
        await using var connection = await admin.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        try
        {
            await Db.ExecAsync(connection, transaction,
                $"INSERT INTO platform_access_grant (tenant_id, operator_user_id, reason, scope, status, emergency, approved_by_owner_id, starts_at, expires_at) VALUES (@t, @o, 'teste', @s, @st, @e, @a, now(), now() + interval '{window}')",
                ("t", Seed.TenantA), ("o", operatorUser ?? Seed.Operator), ("s", scope), ("st", status), ("e", emergency), ("a", approver));
            return null;
        }
        catch (PostgresException ex)
        {
            return ex.SqlState;
        }
        finally
        {
            await transaction.RollbackAsync();
        }
    }

    [Fact]
    public async Task Item10_janela_de_4h_passa_e_4h_mais_1s_falha()
    {
        Assert.Null(await TryInsertAsync("read", "requested", false, "4 hours", null));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("read", "requested", false, "4 hours 1 second", null));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("read", "requested", false, "0 seconds", null));
    }

    [Fact]
    public async Task Item10_emergencia_so_read_ate_1h_e_sem_aceite_do_owner()
    {
        Assert.Null(await TryInsertAsync("read", "approved", true, "1 hour", null));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("write", "approved", true, "30 minutes", Seed.OwnerA)); // emergência write
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("write", "requested", true, "30 minutes", null));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("read", "approved", true, "1 hour 1 second", null)); // > 1 h
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("read", "approved", true, "30 minutes", Seed.OwnerA)); // emergência com aceite
    }

    [Fact]
    public async Task Item10_write_aprovado_sem_aceite_do_owner_falha_e_com_aceite_de_owner_passa()
    {
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("write", "approved", false, "1 hour", null));
        Assert.Null(await TryInsertAsync("write", "requested", false, "1 hour", null)); // pedido ainda sem aceite: ok
        Assert.Null(await TryInsertAsync("write", "approved", false, "1 hour", Seed.OwnerA));
        // read aprovado (não emergência) também exige o aceite do owner.
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("read", "approved", false, "1 hour", null));
    }

    [Fact]
    public async Task Item10_aprovador_precisa_ser_owner_do_tenant_e_diferente_do_operador()
    {
        // editor do tenant A não pode aprovar (FK composta exige role = owner).
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await TryInsertAsync("read", "approved", false, "1 hour", Seed.EditorA));
        // owner de B não é membro de A.
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await TryInsertAsync("read", "approved", false, "1 hour", Seed.OwnerB));
        // aprovador == operador é rejeitado pelo CHECK (operador que também é owner não se auto-aprova).
        Assert.Equal(PostgresErrorCodes.CheckViolation, await TryInsertAsync("read", "approved", false, "1 hour", Seed.OwnerA, operatorUser: Seed.OwnerA));
    }
}
