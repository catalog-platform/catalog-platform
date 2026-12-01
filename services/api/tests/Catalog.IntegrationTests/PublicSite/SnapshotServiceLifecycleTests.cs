using Catalog.Application.PublicSite;
using Catalog.Infrastructure.PublicSite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Catalog.IntegrationTests.PublicSite;

/// <summary>Regressão do CI do PR #35: o host pode chamar StopAsync em um serviço já descartado pelo contêiner de DI.</summary>
public sealed class SnapshotServiceLifecycleTests
{
    private sealed class EmptySource : ITenantDirectorySource
    {
        public Task<DirectoryData> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(new DirectoryData([], []));
    }

    private static TenantSnapshotService Build(bool withDatabase)
    {
        var time = new FakeTimeProvider();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(withDatabase ? new Dictionary<string, string?> { ["ConnectionStrings:CatalogApp"] = "Host=nao-usado" } : [])
            .Build();
        return new TenantSnapshotService(
            new TenantSnapshotStore(time, TimeSpan.FromSeconds(120)),
            new EmptySource(),
            Options.Create(new TenantResolutionOptions { ListenerEnabled = false }),
            config,
            time,
            NullLogger<TenantSnapshotService>.Instance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopAsync_depois_de_Dispose_nao_lanca_e_Dispose_e_idempotente(bool withDatabase)
    {
        var service = Build(withDatabase);
        await service.StartAsync(CancellationToken.None);

        service.Dispose();
        await service.StopAsync(CancellationToken.None); // antes da correção: ObjectDisposedException
        service.Dispose();
    }

    [Fact]
    public async Task Start_e_Stop_normais_terminam()
    {
        var service = Build(true);
        await service.StartAsync(CancellationToken.None);

        await service.StopAsync(CancellationToken.None);
        service.Dispose();
    }
}
