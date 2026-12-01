using System.Net;
using System.Security.Cryptography;
using Catalog.Application.Persistence;
using Catalog.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Catalog.IntegrationTests.Database;

/// <summary>Host da API com connection strings injetadas (nunca no git). Sem endpoints de teste.</summary>
public sealed class DbApiFactory(string? app, string? auth) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        if (app is not null)
        {
            builder.UseSetting($"ConnectionStrings:{DatabaseConnectionNames.App}", app);
        }

        if (auth is not null)
        {
            builder.UseSetting($"ConnectionStrings:{DatabaseConnectionNames.Auth}", auth);
        }

        Catalog.IntegrationTests.Auth.AuthHarness.ApplyRequiredSecrets(builder);
    }
}

/// <summary>S1 item 4 (API não sobe com papel ruim) e /health/ready (banco, migrations, papel).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReadinessAndStartupTests(DatabaseFixture db)
{
    public static TheoryData<Route> Routes => new() { Route.Direct, Route.PgBouncer };

    private static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private async Task ExecAdminAsync(string sql)
    {
        await using var admin = db.AdminSource();
        await using var command = admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Ready_responde_200_com_banco_migrations_e_papeis_ok(Route route)
    {
        await using var factory = new DbApiFactory(db.AppConnectionString(route), db.ConnectionString("catalog_auth", route));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{\"status\":\"ready\"}", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ready_fica_503_quando_as_migrations_nao_foram_aplicadas()
    {
        await db.CreateDatabaseAsync("catalog_vazio");
        await using var factory = new DbApiFactory(
            db.ConnectionString("catalog_app", Route.Direct, database: "catalog_vazio"),
            db.ConnectionString("catalog_auth", Route.Direct, database: "catalog_vazio"));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("{\"status\":\"not_ready\"}", await response.Content.ReadAsStringAsync());
        // live segue 200: não depende de banco.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task Ready_fica_503_sem_banco_configurado()
    {
        await using var factory = new DbApiFactory(null, null);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task Item4_a_API_nao_sobe_com_papel_BYPASSRLS_superusuario_ou_membro_de_neon_superuser_e_a_consulta_nao_quebra_sem_o_papel_neon()
    {
        // Pré-condição: o PostgreSQL do Testcontainers NÃO tem neon_superuser; a checagem de papel tem de funcionar assim mesmo.
        await using var admin = db.AdminSource();
        await using (var exists = admin.CreateCommand("SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'neon_superuser')"))
        {
            Assert.False((bool)(await exists.ExecuteScalarAsync())!);
        }

        await using (var factory = new DbApiFactory(db.AppConnectionString(Route.Direct), db.ConnectionString("catalog_auth", Route.Direct)))
        {
            using var client = factory.CreateClient(); // sobe: papéis seguros e sem neon_superuser no servidor
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
        }

        var bypassSecret = Secret();
        var memberSecret = Secret();
        var goodAuth = db.ConnectionString("catalog_auth", Route.Direct);
        try
        {
            await ExecAdminAsync($"CREATE ROLE bad_bypass LOGIN BYPASSRLS PASSWORD '{bypassSecret}'");
            await ExecAdminAsync("CREATE ROLE neon_superuser NOLOGIN");
            await ExecAdminAsync($"CREATE ROLE bad_neon_member LOGIN PASSWORD '{memberSecret}'");
            await ExecAdminAsync("GRANT neon_superuser TO bad_neon_member");
            await ExecAdminAsync("GRANT CONNECT ON DATABASE catalog TO bad_bypass, bad_neon_member");

            // 1) BYPASSRLS na conexão do app.
            await AssertRefusedAsync(db.RawConnectionString("bad_bypass", bypassSecret), goodAuth, "rolbypassrls=True");
            // 2) Membro de neon_superuser na conexão do app (agora o papel existe: a consulta usa pg_has_role).
            await AssertRefusedAsync(db.RawConnectionString("bad_neon_member", memberSecret), goodAuth, "neon_superuser=True");
            // 3) O mesmo vale para a conexão de auth.
            await AssertRefusedAsync(db.AppConnectionString(Route.Direct), db.RawConnectionString("bad_bypass", bypassSecret), "rolbypassrls=True");
            // 4) Superusuário.
            await AssertRefusedAsync(db.ConnectionString(DatabaseFixture.AdminRole, Route.Direct), goodAuth, "rolsuper=True");

            // Com o papel neon_superuser presente, um papel seguro continua subindo.
            await using var ok = new DbApiFactory(db.AppConnectionString(Route.Direct), goodAuth);
            using var client = ok.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
        }
        finally
        {
            await ExecAdminAsync("REVOKE CONNECT ON DATABASE catalog FROM bad_bypass, bad_neon_member");
            await ExecAdminAsync("DROP ROLE IF EXISTS bad_neon_member");
            await ExecAdminAsync("DROP ROLE IF EXISTS bad_bypass");
            await ExecAdminAsync("DROP ROLE IF EXISTS neon_superuser");
        }
    }

    private static async Task AssertRefusedAsync(string app, string auth, string expected)
    {
        await using var factory = new DbApiFactory(app, auth);
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var text = ex.ToString();
        Assert.Contains("recusada", text, StringComparison.Ordinal);
        Assert.Contains(expected, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Readiness_service_reprova_papel_inseguro_mesmo_que_o_banco_responda()
    {
        var secret = Secret();
        try
        {
            await ExecAdminAsync($"CREATE ROLE bad_ready LOGIN BYPASSRLS PASSWORD '{secret}'");
            await ExecAdminAsync("GRANT CONNECT ON DATABASE catalog TO bad_ready");
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{DatabaseConnectionNames.App}"] = db.RawConnectionString("bad_ready", secret),
                [$"ConnectionStrings:{DatabaseConnectionNames.Auth}"] = db.ConnectionString("catalog_auth", Route.Direct),
            }).Build();
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(configuration);
            services.AddLogging();
            services.AddCatalogPersistence();
            await using var provider = services.BuildServiceProvider();

            // O papel bad_ready nao tem SELECT no historico: migrations = false; o papel e reprovado de qualquer modo.
            var report = await provider.GetRequiredService<IReadinessService>().CheckAsync(CancellationToken.None);

            Assert.True(report.Database);
            Assert.False(report.Role);
            Assert.False(report.Ready);
        }
        finally
        {
            await ExecAdminAsync("REVOKE CONNECT ON DATABASE catalog FROM bad_ready");
            await ExecAdminAsync("DROP ROLE IF EXISTS bad_ready");
        }
    }
}
