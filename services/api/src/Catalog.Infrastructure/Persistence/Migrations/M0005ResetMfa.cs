using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>0005: passo TOTP (anti-reuso), degrau do backoff do lockout e códigos de recuperação em hash (F2-01 S5a).</summary>
[DbContext(typeof(CatalogMigrationsContext))]
[Migration(Id)]
public sealed class M0005ResetMfa : Migration
{
    public const string Id = "20261124000005_ResetMfa";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0005_up.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0005_down.sql"));
    }
}
