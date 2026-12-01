using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Catalog.IntegrationTests;

public sealed class HardeningTests
{
    private sealed class ChunkedContent(int size) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var chunk = new byte[1024];
            for (var written = 0; written < size; written += chunk.Length)
            {
                await stream.WriteAsync(chunk.AsMemory(0, Math.Min(chunk.Length, size - written)));
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false; // força Transfer-Encoding: chunked
        }
    }

    private static CatalogApiFactory RealKestrel()
    {
        var factory = new CatalogApiFactory();
        factory.UseKestrel(0);
        factory.StartServer();
        return factory;
    }

    [Fact]
    public void Kestrel_recebe_os_limites_configurados()
    {
        using var factory = new CatalogApiFactory();
        _ = factory.Server; // sobe o host
        var limits = factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits;

        Assert.Equal(64 * 1024, limits.MaxRequestBodySize);
        Assert.Equal(16 * 1024, limits.MaxRequestHeadersTotalSize);
    }

    [Fact]
    public async Task Kestrel_real_corpo_chunked_acima_do_limite_vira_413_ProblemDetails()
    {
        using var factory = RealKestrel();
        using var client = factory.CreateDefaultClient();

        var response = await client.PostAsync("/__test/read", new ChunkedContent((64 * 1024) + 1));
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", (string?)problem["errorCode"]);
    }

    [Fact]
    public async Task Kestrel_real_corpo_chunked_abaixo_do_limite_passa()
    {
        using var factory = RealKestrel();
        using var client = factory.CreateDefaultClient();

        var response = await client.PostAsync("/__test/read", new ChunkedContent(60 * 1024));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Kestrel_real_cabecalhos_acima_do_limite_sao_recusados_com_431()
    {
        using var factory = RealKestrel();
        using var client = factory.CreateDefaultClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("X-Grande", new string('a', 20 * 1024));

        var response = await client.SendAsync(request);

        Assert.Equal((HttpStatusCode)431, response.StatusCode);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("")]
    [InlineData(";")]
    public void AllowedHosts_invalido_impede_a_subida(string value)
    {
        using var factory = new CatalogApiFactory().WithWebHostBuilder(b => b.UseSetting("AllowedHosts", value));

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task TraceId_com_corridas_de_10_digitos_nao_e_corrompido_e_o_log_bate_com_a_resposta()
    {
        using var factory = new CatalogApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/__test/boom");
        request.Headers.Add("traceparent", "00-1234567890abcdef1234567890abcdef-1234567890123456-01");

        var response = await client.SendAsync(request);
        var traceId = (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["traceId"];

        Assert.StartsWith("00-1234567890abcdef1234567890abcdef-", traceId, StringComparison.Ordinal);
        var lines = factory.Logs.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.Contains("respondeu 500", StringComparison.Ordinal) || l.Contains("Exceção não tratada", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            Assert.Equal(traceId, (string?)JsonNode.Parse(line)!["traceId"]);
        }
    }

    [Fact]
    public async Task Log_usa_rota_templada_e_nao_o_valor_do_parametro()
    {
        using var factory = new CatalogApiFactory();
        using var client = factory.CreateClient();

        await client.GetAsync("/__test/items/SENTINEL_ID_123");

        var logs = factory.Logs.Output;
        Assert.Contains("/__test/items/{id}", logs, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL_ID_123", logs, StringComparison.Ordinal);
    }
}
