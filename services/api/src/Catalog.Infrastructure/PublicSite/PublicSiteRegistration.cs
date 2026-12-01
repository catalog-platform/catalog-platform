using Catalog.Application.PublicSite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.PublicSite;

public static class PublicSiteRegistration
{
    /// <summary>Snapshot de resolução de tenant, serviço de caso de uso e limitadores (todos em memória, por instância).</summary>
    public static IServiceCollection AddTenantResolution(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<TenantResolutionOptions>()
            .BindConfiguration(TenantResolutionOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(TenantResolutionOptions.IsValid, "TenantResolution: RefreshInterval entre 5 s e 60 s e MaxStaleness >= RefreshInterval.")
            .ValidateOnStart();
        services.AddOptions<PublicSiteOptions>().BindConfiguration(PublicSiteOptions.SectionName)
            .Validate(
                o => o.InvalidKeyPerOriginPerMinute > 0 && o.PerClientPerMinute > 0 && o.PerClientHostPerMinute > 0 && o.UnknownHostPerClientPerMinute > 0,
                "PublicSite: limites devem ser positivos.")
            .ValidateOnStart();

        services.AddSingleton(sp => new TenantSnapshotStore(sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IOptions<TenantResolutionOptions>>().Value.MaxStaleness));
        services.AddSingleton<ITenantDirectorySource>(sp => new NpgsqlTenantDirectorySource(sp));
        services.AddSingleton<TenantSnapshotService>();
        services.AddHostedService(sp => sp.GetRequiredService<TenantSnapshotService>());
        services.AddSingleton(sp => new PublicSiteService(
            sp.GetRequiredService<TenantSnapshotStore>(),
            new FixedWindowRateLimiter(sp.GetRequiredService<TimeProvider>(), 50_000),
            new FixedWindowRateLimiter(sp.GetRequiredService<TimeProvider>(), 100_000),
            sp.GetRequiredService<IOptions<PublicSiteOptions>>().Value));
        return services;
    }
}
