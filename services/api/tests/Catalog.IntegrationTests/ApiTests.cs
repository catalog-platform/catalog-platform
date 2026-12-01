using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;

namespace Catalog.IntegrationTests;

public sealed class ApiTests : IClassFixture<CatalogApiFactory>
{
    private readonly CatalogApiFactory _factory;
    private readonly HttpClient _client;

    public ApiTests(CatalogApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Health_live_responde_200_sem_dependencias()
    {
        var response = await _client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Health_ready_nunca_fica_verde_sem_banco_configurado()
    {
        // S1: ready checa banco, migrations e papel. Este host (S0) não tem connection string: 503, sem corpo detalhado.
        var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("{\"status\":\"not_ready\"}", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ping_v1_usa_o_TimeProvider_injetado()
    {
        var body = await _client.GetFromJsonAsync<JsonObject>("/api/v1/ping");

        Assert.Equal("v1", (string?)body!["version"]);
        Assert.Equal(_factory.Time.GetUtcNow(), (DateTimeOffset)body["timeUtc"]!.GetValue<DateTimeOffset>());
    }

    [Fact]
    public async Task Excecao_forcada_vira_500_ProblemDetails_sem_vazamento_e_com_traceId()
    {
        var response = await _client.GetAsync("/__test/boom");
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var json = JsonNode.Parse(text)!;
        Assert.Equal("INTERNAL_ERROR", (string?)json["errorCode"]);
        Assert.Equal("Não foi possível concluir. Tente novamente.", (string?)json["detail"]);
        Assert.Equal(500, (int?)json["status"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)json["traceId"]));
        Assert.Null(json["fieldErrors"]);
        foreach (var leak in new[] { "SENTINEL", "InvalidOperationException", "segredo", "SELECT", "StackTrace", "   at ", ".cs" })
        {
            Assert.DoesNotContain(leak, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Excecao_e_logada_no_servidor_sem_o_conteudo_sensivel()
    {
        await _client.GetAsync("/__test/boom");

        var logs = _factory.Logs.Output;
        Assert.Contains("Exceção não tratada", logs, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", logs, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL_EXC@sentinel.test", logs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logs_nao_contem_nenhuma_ocorrencia_dos_sentinelas_T13()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/__test/echo?email=SENTINEL_QUERY_EMAIL&phone=SENTINEL_QUERY_PHONE")
        {
            Content = new StringContent("""{"email":"SENTINEL_BODY_EMAIL","senha":"SENTINEL_BODY_PWD"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Sentinel", "SENTINEL_AUTHORIZATION");
        request.Headers.Add("Cookie", "sid=SENTINEL_COOKIE");
        request.Headers.Add("X-Service-Key", "SENTINEL_SERVICE_KEY");

        using var isolated = new CatalogApiFactory(); // logs só deste teste
        using var client = isolated.CreateClient();
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("SENTINEL_SETCOOKIE", string.Join(';', response.Headers.GetValues("Set-Cookie")), StringComparison.Ordinal);

        var logs = isolated.Logs.Output;
        // Não vazio: o log da requisição e o do endpoint existem (senão o teste seria vácuo).
        Assert.Contains("/__test/echo", logs, StringComparison.Ordinal);
        Assert.Contains("respondeu 200", logs, StringComparison.Ordinal);
        Assert.Contains("Cabecalhos", logs, StringComparison.Ordinal);
        Assert.Contains("Contato", logs, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", logs, StringComparison.Ordinal);

        Assert.DoesNotContain("SENTINEL", logs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sentinel", logs, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Log_de_requisicao_tem_rota_templada_metodo_status_e_duracao_sem_query()
    {
        await _client.GetAsync("/api/v1/ping?email=maria@exemplo.com&x=SENTINEL_Q");

        var line = _factory.Logs.Output.Split('\n').Last(l => l.Contains("respondeu 200", StringComparison.Ordinal) && l.Contains("ping", StringComparison.Ordinal));
        var json = JsonNode.Parse(line)!;
        Assert.Equal("Information", (string?)json["level"]);
        Assert.Equal("GET /api/v1/ping", (string?)json["operation"]);
        Assert.NotNull(json["durationMs"]);
        Assert.Equal("GET", (string?)json["props"]!["Method"]);
        Assert.Equal("/api/v1/ping", (string?)json["props"]!["Route"]);
        Assert.Equal(200, (int?)json["props"]!["StatusCode"]);
        Assert.DoesNotContain("maria", line, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", line, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace((string?)json["traceId"]));
        Assert.False(string.IsNullOrWhiteSpace((string?)json["releaseVersion"]));
    }

    [Fact]
    public async Task Corpo_de_64KiB_mais_1_retorna_413_e_exatamente_64KiB_passa_pelo_limite()
    {
        const int limit = 64 * 1024;

        using var tooBig = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ping") { Content = new ByteArrayContent(new byte[limit + 1]) };
        var rejected = await _client.SendAsync(tooBig);
        var problem = JsonNode.Parse(await rejected.Content.ReadAsStringAsync())!;

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, rejected.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", (string?)problem["errorCode"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)problem["traceId"]));

        using var atLimit = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ping") { Content = new ByteArrayContent(new byte[limit]) };
        var accepted = await _client.SendAsync(atLimit);
        Assert.NotEqual(HttpStatusCode.RequestEntityTooLarge, accepted.StatusCode);
    }

    [Fact]
    public async Task Host_fora_de_AllowedHosts_retorna_400_HOST_INVALID()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Host = "evil.test";

        var response = await _client.SendAsync(request);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("HOST_INVALID", (string?)problem["errorCode"]);
        Assert.Equal("Endereço do site inválido.", (string?)problem["detail"]);
    }

    [Fact]
    public async Task Host_permitido_passa()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Host = "localhost:5000";

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Estouro_do_timeout_retorna_408_REQUEST_TIMEOUT()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("ApiLimits:RequestTimeout", "00:00:00.300"));
        using var client = factory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);

        var response = await client.GetAsync("/__test/slow");
        var raw = await response.Content.ReadAsStringAsync();
        var problem = JsonNode.Parse(raw)!;

        Assert.Equal(HttpStatusCode.RequestTimeout, response.StatusCode);
        Assert.Equal("REQUEST_TIMEOUT", (string?)problem["errorCode"]);
    }

    [Fact]
    public async Task OpenApi_gerado_em_runtime_e_igual_ao_commitado()
    {
        var generated = JsonNode.Parse(await _client.GetStringAsync("/openapi/v1.json"))!;
        var committed = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(RepoPaths.ApiRoot(), "openapi", "catalog-v1.json")))!;

        // "servers" depende do host da requisição; o resto precisa ser idêntico.
        generated.AsObject().Remove("servers");
        committed.AsObject().Remove("servers");

        Assert.True(
            JsonNode.DeepEquals(generated, committed),
            "openapi/catalog-v1.json desatualizado: rode 'dotnet build services/api/src/Catalog.Api' e commite o arquivo.");
    }

    [Fact]
    public async Task OpenApi_nao_expoe_endpoints_de_teste_nem_health()
    {
        var text = await _client.GetStringAsync("/openapi/v1.json");

        Assert.DoesNotContain("__test", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/health", text, StringComparison.Ordinal);
        Assert.Contains("/api/v1/ping", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Producao_nao_expoe_openapi_nem_endpoints_de_teste()
    {
        using var factory = new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseEnvironment("Production").UseSetting("Network:ClientIpHeader", "Fly-Client-IP")); // N7: obrigatório em produção
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/__test/boom")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public void Json_de_erro_usa_camelCase()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var json = JsonSerializer.Serialize(Catalog.Api.Http.ResultHttpMapper.ToProblem(Catalog.Application.Errors.ErrorCatalog.Get("RATE_LIMITED"), "t"), options);

        Assert.Contains("\"errorCode\":\"RATE_LIMITED\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("fieldErrors", json, StringComparison.Ordinal);
    }
}
