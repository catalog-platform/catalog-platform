using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Catalog.Infrastructure.Persistence.Migrations;

/// <summary>0002: versão de publicação, endurecimento de service_client e NOTIFY tenant_changed (F2-01 S2).</summary>
[DbContext(typeof(CatalogMigrationsContext))]
[Migration(Id)]
public sealed class M0002PublicResolution : Migration
{
    public const string Id = "20261123000002_PublicResolution";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0002_up.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(DatabaseScripts.Read("0002_down.sql"));
    }
}
