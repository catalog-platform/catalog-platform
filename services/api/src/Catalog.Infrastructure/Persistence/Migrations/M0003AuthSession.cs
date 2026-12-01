using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>0003: janela de contagem do <c>auth_lockout</c> e CHECKs de <c>identifier_hash</c> (F2-01 S3).</summary>
[DbContext(typeof(CatalogMigrationsContext))]
[Migration(Id)]
public sealed class M0003AuthSession : Migration
{
    public const string Id = "20261123000003_AuthSession";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0003_up.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0003_down.sql"));
    }
}
