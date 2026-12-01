using Catalog.Application.Persistence;
using Catalog.Application.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Catalog.Infrastructure.Persistence;

public static class DatabaseRegistration
{
    public static bool IsConfigured(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.IsNullOrWhiteSpace(configuration.GetConnectionString(DatabaseConnectionNames.App))
            && !string.IsNullOrWhiteSpace(configuration.GetConnectionString(DatabaseConnectionNames.Auth));
    }

    /// <summary>
    /// Registra o acesso a dados. A configuração é lida de forma preguiçosa (na primeira resolução), para valer também
    /// com configuração injetada por hosts de teste.
    /// </summary>
    public static IServiceCollection AddCatalogPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddKeyedSingleton<NpgsqlDataSource>(DatabaseConnectionNames.App, (sp, _) => Build(sp, DatabaseConnectionNames.App));
        services.AddKeyedSingleton<NpgsqlDataSource>(DatabaseConnectionNames.Auth, (sp, _) => Build(sp, DatabaseConnectionNames.Auth));
        services.AddSingleton<TenantCommandInterceptor>();
        services.AddScoped<TenantScopeState>();
        services.AddDbContext<TenantDbContext>((sp, options) => options
            .UseNpgsql(sp.GetRequiredKeyedService<NpgsqlDataSource>(DatabaseConnectionNames.App), npgsql => npgsql.EnableRetryOnFailure(3))
            .AddInterceptors(sp.GetRequiredService<TenantCommandInterceptor>()));
        services.AddScoped<ITenantContextAccessor, TenantContextAccessor>();
        services.AddScoped<ITenantUnitOfWork, TenantUnitOfWork>();
        services.AddScoped<IMemberStore, MemberStore>();
        services.AddScoped<IUserTenantDirectory, UserTenantDirectory>();
        services.AddScoped<Catalog.Application.Platform.IPlatformGrantStore, Catalog.Infrastructure.Platform.NpgsqlPlatformGrantStore>();
        services.AddScoped<Catalog.Application.Platform.ITenantGrantStore, Catalog.Infrastructure.Platform.NpgsqlTenantGrantStore>();
        services.AddScoped<Catalog.Application.Platform.IPlatformTenantStore, Catalog.Infrastructure.Platform.NpgsqlPlatformTenantStore>();
        services.AddScoped<Catalog.Application.Platform.ITenantDomainStore, Catalog.Infrastructure.Platform.NpgsqlTenantDomainStore>();
        services.AddScoped<Catalog.Application.Platform.IOperatorAccessAuditor, Catalog.Infrastructure.Platform.NpgsqlOperatorAccessAuditor>();
        services.AddOptions<MembershipCacheOptions>()
            .BindConfiguration(MembershipCacheOptions.SectionName)
            .Validate(MembershipCacheOptions.IsValid, "TenantContext:CacheTtl deve ficar entre 0 e 60 s (ADR-0003 b).")
            .ValidateOnStart();
        services.AddSingleton<TenantChangeBroadcaster>();
        services.AddSingleton<IMembershipSource>(sp => new NpgsqlMembershipSource(sp));
        services.AddSingleton(sp => new MembershipCache(
            sp.GetRequiredService<IMembershipSource>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IOptions<MembershipCacheOptions>>().Value,
            sp.GetRequiredService<TenantChangeBroadcaster>()));
        services.AddSingleton<IReadinessService, ReadinessService>();
        services.AddHostedService<DatabaseStartupGuard>();
        return services;
    }

    private static NpgsqlDataSource Build(IServiceProvider services, string name)
    {
        var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString(name)
            ?? throw new InvalidOperationException($"ConnectionStrings:{name} não configurada.");
        return new NpgsqlDataSourceBuilder(connectionString).Build();
    }
}
