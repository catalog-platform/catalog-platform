using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>0001: tenancy, identidade, auditoria, RLS e funções SECURITY DEFINER (ADR-0003 b, d).</summary>
[DbContext(typeof(CatalogMigrationsContext))]
[Migration(Id)]
public sealed class M0001Tenancy : Migration
{
    public const string Id = "20261123000001_Tenancy";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0001_up.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0001_down.sql"));
    }
}
