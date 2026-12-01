using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>0008: ciclo de vida do tenant e domínios por funções definer (F2-01 S5c).</summary>
[DbContext(typeof(CatalogMigrationsContext))]
[Migration(Id)]
public sealed class M0008TenantLifecycle : Migration
{
    public const string Id = "20261201000008_TenantLifecycle";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0008_up.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0008_down.sql"));
    }
}
