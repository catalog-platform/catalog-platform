using System.Text;
using Catalog.Api.Http;
using Catalog.Api.Observability;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Serilog.Core;
using Serilog.Events;

namespace Catalog.IntegrationTests;

/// <summary>Captura a saída real (JsonLogFormatter) dos logs para os testes de redação.</summary>
public sealed class CapturingSink : ILogEventSink
{
    private readonly JsonLogFormatter _formatter = new();
    private readonly StringBuilder _buffer = new();
    private readonly Lock _gate = new();

    public string Output
    {
        get
        {
            lock (_gate)
            {
                return _buffer.ToString();
            }
        }
    }

    public void Emit(LogEvent logEvent)
    {
        using var writer = new StringWriter();
        _formatter.Format(logEvent, writer);
        lock (_gate)
        {
            _buffer.Append(writer);
        }
    }
}

public sealed class CatalogApiFactory : WebApplicationFactory<Program>
{
    public CapturingSink Logs { get; } = new();

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<ILogEventSink>(Logs);
            // Endpoints de falha forçada existem só neste host de teste, nunca em produção.
            services.AddSingleton<IEndpointContributor, TestEndpoints>();
        });
    }
}
