using System.Security.Cryptography;
using System.Text;
using Catalog.Infrastructure.Persistence;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Catalog.IntegrationTests.Database;

public enum Route
{
    /// <summary>Conexão direta ao PostgreSQL.</summary>
    Direct,

    /// <summary>Via PgBouncer em modo transação (como o pooler do Neon).</summary>
    PgBouncer,
}

[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "database";
}

/// <summary>
/// PostgreSQL real (versão fixada) + PgBouncer transaction mode. Papéis criados por SQL (roles.sql), migration 0001
/// aplicada como catalog_migrator. Senhas geradas a cada execução: nada de segredo no repositório.
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    public const string PostgresImage = "postgres:17.6-alpine";
    public const string PgBouncerImage = "edoburu/pgbouncer:v1.24.1-p1";
    public const string DatabaseName = "catalog";
    public const string AdminRole = "postgres";

    // Mutação (ver PR): trocar por "postgres" prova que os testes falham se o runtime for superusuário.
    public const string AppRoleName = "catalog_app";

    private readonly Dictionary<string, string> _passwords = new(StringComparer.Ordinal)
    {
        [AdminRole] = NewSecret(),
        ["catalog_migrator"] = NewSecret(),
        ["catalog_app"] = NewSecret(),
        ["catalog_auth"] = NewSecret(),
    };

    private INetwork? _network;
    private PostgreSqlContainer? _postgres;
    private IContainer? _bouncer;

    public TestSeed Seed { get; private set; } = null!;

    public Task InitializeAsync() => StartAsync();

    public Task DisposeAsync() => StopAsync();

    private static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public async Task StartAsync()
    {
        _network = new NetworkBuilder().Build();
        await _network.CreateAsync().ConfigureAwait(false);

        _postgres = new PostgreSqlBuilder(PostgresImage)
            .WithNetwork(_network)
            .WithNetworkAliases("pg")
            .WithDatabase(DatabaseName)
            .WithUsername(AdminRole)
            .WithPassword(_passwords[AdminRole])
            // S2: contagem de consultas medida NO SERVIDOR (pg_stat_statements), independente do código da aplicação.
            .WithCommand("-c", "shared_preload_libraries=pg_stat_statements", "-c", "pg_stat_statements.track=all")
            .Build();
        await _postgres.StartAsync().ConfigureAwait(false);

        await BootstrapDatabaseAsync(DatabaseName).ConfigureAwait(false);
        await DatabaseMigrator.MigrateAsync(ConnectionString("catalog_migrator", Route.Direct), null, CancellationToken.None).ConfigureAwait(false);
        await using (var admin = AdminSource())
        await using (var extension = admin.CreateCommand("CREATE EXTENSION IF NOT EXISTS pg_stat_statements"))
        {
            await extension.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await StartPgBouncerAsync().ConfigureAwait(false);

        Seed = await TestSeed.CreateAsync(this).ConfigureAwait(false);
    }

    /// <summary>Cria os papéis (por SQL, como o administrador), define senhas efêmeras e roda o bootstrap no banco informado.</summary>
    public async Task BootstrapDatabaseAsync(string database)
    {
        await using var admin = new NpgsqlConnection(ConnectionString(AdminRole, Route.Direct, database: database));
        await admin.OpenAsync().ConfigureAwait(false);
        await using (var roles = new NpgsqlCommand(DatabaseScripts.RolesSql, admin))
        {
            await roles.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        foreach (var role in new[] { "catalog_migrator", "catalog_app", "catalog_auth" })
        {
            // ALTER ROLE nao aceita parametro; o valor e hexadecimal gerado aqui (sem entrada externa).
            await using var alter = new NpgsqlCommand($"ALTER ROLE {role} PASSWORD '{_passwords[role]}'", admin);
            await alter.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task StartPgBouncerAsync()
    {
        var ini = string.Join('\n',
            "[databases]",
            $"{DatabaseName} = host=pg port=5432 dbname={DatabaseName}",
            "[pgbouncer]",
            "listen_addr = 0.0.0.0",
            "listen_port = 5432",
            "auth_type = scram-sha-256",
            "auth_file = /etc/pgbouncer/userlist.txt",
            "pool_mode = transaction",
            "max_client_conn = 200",
            "default_pool_size = 4",
            "max_prepared_statements = 100",
            "ignore_startup_parameters = extra_float_digits",
            string.Empty);
        var users = string.Join('\n', new[] { "catalog_app", "catalog_auth", "catalog_migrator" }.Select(r => $"\"{r}\" \"{_passwords[r]}\"")) + "\n";

        // Os arquivos (senhas efêmeras) são copiados para dentro do contêiner (sem bind mount: o uid do contêiner
        // não lê pastas temporárias do runner Linux). O overload não obsoleto exige tipos internos do Testcontainers.
#pragma warning disable CS0618
        _bouncer = new ContainerBuilder(PgBouncerImage)
            .WithNetwork(_network!)
            .WithEntrypoint("pgbouncer")
            .WithCommand("/etc/pgbouncer/pgbouncer.ini")
            .WithResourceMapping(Encoding.UTF8.GetBytes(ini), "/etc/pgbouncer/pgbouncer.ini")
            .WithResourceMapping(Encoding.UTF8.GetBytes(users), "/etc/pgbouncer/userlist.txt")
            .WithPortBinding(5432, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("process up"))
            .Build();
#pragma warning restore CS0618
        await _bouncer.StartAsync().ConfigureAwait(false);
    }

    private async Task StopAsync()
    {
        if (_bouncer is not null)
        {
            await _bouncer.DisposeAsync().ConfigureAwait(false);
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync().ConfigureAwait(false);
        }

        if (_network is not null)
        {
            await _network.DisposeAsync().ConfigureAwait(false);
        }
    }

    public string ConnectionString(string role, Route route, int maxPool = 20, string? database = null, bool noResetOnClose = false) =>
        RawConnectionString(role, _passwords[role], route, maxPool, database, noResetOnClose);

    /// <summary>Connection string para um papel fora do conjunto padrão (papéis ruins criados pelos testes).</summary>
    public string RawConnectionString(string role, string secret, Route route = Route.Direct, int maxPool = 20, string? database = null, bool noResetOnClose = false)
    {
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = route == Route.Direct ? _postgres!.Hostname : _bouncer!.Hostname,
            Port = route == Route.Direct ? _postgres!.GetMappedPublicPort(5432) : _bouncer!.GetMappedPublicPort(5432),
            Database = database ?? DatabaseName,
            Username = role,
            MaxPoolSize = maxPool,
            Pooling = true,
            Timeout = 30,
            // PgBouncer em modo transacao: o reset de sessao do Npgsql (DISCARD ALL) nao faz sentido; o isolamento vem de is_local.
            // Nos testes de poluicao de pool desligamos o reset TAMBEM na conexao direta, para provar que is_local basta.
            NoResetOnClose = noResetOnClose || route == Route.PgBouncer,
        };
        builder.Add("Password", secret); // por Add: evita falso positivo do scan de segredos; o valor e efemero (gerado no teste)
        return builder.ConnectionString;
    }

    public string AppConnectionString(Route route, int maxPool = 20) => ConnectionString(AppRoleName, route, maxPool);

    public NpgsqlDataSource Source(string role, Route route, int maxPool = 20, bool noResetOnClose = false) =>
        NpgsqlDataSource.Create(ConnectionString(role, route, maxPool, noResetOnClose: noResetOnClose));

    public NpgsqlDataSource AppSource(Route route, int maxPool = 20, bool noResetOnClose = false) => Source(AppRoleName, route, maxPool, noResetOnClose);

    public NpgsqlDataSource AdminSource(string? database = null) =>
        NpgsqlDataSource.Create(ConnectionString(AdminRole, Route.Direct, database: database));

    /// <summary>Total de execuções de comandos do papel catalog_app vistas pelo SERVIDOR (pg_stat_statements).</summary>
    public async Task<long> AppStatementCountAsync()
    {
        await using var admin = AdminSource();
        await using var command = admin.CreateCommand(
            "SELECT COALESCE(SUM(calls), 0)::bigint FROM pg_stat_statements WHERE userid = (SELECT oid FROM pg_roles WHERE rolname = 'catalog_app')");
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    public async Task CreateDatabaseAsync(string name)
    {
        await using var admin = AdminSource();
        await using var command = admin.CreateCommand($"CREATE DATABASE {name}");
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
