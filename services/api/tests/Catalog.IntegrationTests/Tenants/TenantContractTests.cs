using System.Reflection;
using System.Text.Json.Nodes;
using Catalog.Api.Http;
using Catalog.Application.Tenants;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.IntegrationTests.Tenants;

/// <summary>Contrato estrutural (T5): o tenant e o papel nunca entram por request; todo endpoint de tenant exige permissão.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TenantContractTests(DatabaseFixture db)
{
    private static bool IsTenantish(string name)
    {
        var n = name.Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
        return n.Equals("tenantid", StringComparison.OrdinalIgnoreCase) || n.Equals("tenant", StringComparison.OrdinalIgnoreCase)
            || n.Equals("xtenantid", StringComparison.OrdinalIgnoreCase) || n.Equals("role", StringComparison.OrdinalIgnoreCase) || n.Equals("roles", StringComparison.OrdinalIgnoreCase);
    }

    // Única exceção por tipo de request (nome do tipo -> propriedade permitida), com o motivo no próprio contrato:
    //  SelectTenantRequest.TenantId: id enviado SÓ para ser validado contra as memberships do usuário (ADR b);
    //  ChangeRoleRequest.Role: entrada legítima da rota de mudança de papel, que exige a permissão members.manage (só owner).
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["SelectTenantRequest"] = "TenantId",
        ["ChangeRoleRequest"] = "Role",
    };

    [Fact]
    public void Reflexao_nenhum_DTO_de_request_tem_tenantId_ou_role_fora_das_duas_excecoes_justificadas()
    {
        var requests = typeof(TenantContextMiddleware).Assembly.GetTypes()
            .Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal))
            .ToList();
        foreach (var expected in new[] { "LoginRequest", "SelectTenantRequest", "ChangeRoleRequest" })
        {
            Assert.Contains(requests, t => t.Name == expected); // não vacuoso
        }

        foreach (var type in requests)
        {
            foreach (var property in type.GetProperties())
            {
                if (IsTenantish(property.Name))
                {
                    Assert.True(Allowed.TryGetValue(type.Name, out var allowed) && allowed == property.Name, $"{type.Name}.{property.Name}: tenantId/role de entrada não permitido");
                }
            }
        }

        Assert.Single(typeof(Catalog.Api.Endpoints.SessionEndpoints.SelectTenantRequest).GetProperties()); // só o id, nada de papel
        Assert.Single(typeof(Catalog.Api.Endpoints.TenantMemberEndpoints.ChangeRoleRequest).GetProperties());
    }

    // Único parâmetro "role" fora de corpo: FILTRO de leitura da listagem (não concede nem altera papel).
    private static bool IsReadFilter(string path, string method, string name) =>
        name == "role" && method.Equals("GET", StringComparison.OrdinalIgnoreCase) && path.TrimEnd('/') == "/api/v1/tenant/members";

    [Fact]
    public async Task Nenhum_endpoint_tem_parametro_de_rota_query_ou_cabecalho_tenantId_e_o_OpenAPI_confirma()
    {
        await using var factory = new AuthApiFactory(db);
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1", StringComparison.Ordinal) && !e.RoutePattern.RawText.Contains("__probe", StringComparison.Ordinal))
            .ToList();
        Assert.True(endpoints.Count >= 10);

        foreach (var endpoint in endpoints)
        {
            foreach (var segment in endpoint.RoutePattern.PathSegments.SelectMany(s => s.Parts).OfType<Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart>())
            {
                Assert.False(IsTenantish(segment.Name), $"{endpoint.RoutePattern.RawText}: segmento de rota {segment.Name}");
            }

            foreach (var parameter in endpoint.Metadata.GetMetadata<MethodInfo>()?.GetParameters() ?? [])
            {
                var verbs = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods;
                var verb = verbs is { Count: > 0 } ? verbs[0] : "";
                Assert.False(IsTenantish(parameter.Name!) && !IsReadFilter(endpoint.RoutePattern.RawText!, verb, parameter.Name!), $"{endpoint.DisplayName}: parâmetro {parameter.Name}");
                Assert.NotEqual("X-Tenant-Id", parameter.GetCustomAttribute<Microsoft.AspNetCore.Mvc.FromHeaderAttribute>()?.Name);
            }
        }

        // OpenAPI: nenhum parâmetro (rota, query, cabeçalho) de tenant/papel; corpo de request só nas duas exceções
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var schemas = document["components"]!["schemas"]!.AsObject();
        var requestSchemas = new List<string>();
        foreach (var (path, item) in document["paths"]!.AsObject())
        {
            foreach (var (method, operation) in item!.AsObject())
            {
                foreach (var parameter in operation!["parameters"]?.AsArray() ?? [])
                {
                    var parameterName = (string)parameter!["name"]!;
                    Assert.False(IsTenantish(parameterName) && !IsReadFilter(path, method, parameterName), $"{method} {path}: parâmetro {parameterName}");
                }

                var bodySchema = operation["requestBody"]?["content"]?["application/json"]?["schema"];
                var references = new List<string>();
                if (bodySchema?["$ref"] is { } direct)
                {
                    references.Add((string)direct!);
                }

                foreach (var alternative in bodySchema?["oneOf"]?.AsArray() ?? [])
                {
                    if (alternative?["$ref"] is { } nested)
                    {
                        references.Add((string)nested!);
                    }
                }

                foreach (var reference in references)
                {
                    var name = reference.Split('/')[^1];
                    requestSchemas.Add(name);
                    foreach (var property in schemas[name]!["properties"]!.AsObject().Select(p => p.Key))
                    {
                        if (IsTenantish(property))
                        {
                            Assert.True(
                                (name.EndsWith("SelectTenantRequest", StringComparison.Ordinal) && property == "tenantId" && path == "/api/v1/session/tenant")
                                || (name.EndsWith("ChangeRoleRequest", StringComparison.Ordinal) && property == "role" && path == "/api/v1/tenant/members/{userId}/role"),
                                $"{method} {path}: {name}.{property}");
                        }
                    }
                }
            }
        }

        Assert.Contains(requestSchemas, n => n.EndsWith("SelectTenantRequest", StringComparison.Ordinal));
        Assert.Contains(requestSchemas, n => n.EndsWith("ChangeRoleRequest", StringComparison.Ordinal));
        Assert.Contains(requestSchemas, n => n.EndsWith("LoginRequest", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Todo_endpoint_sob_api_v1_tenant_exige_contexto_de_tenant_e_uma_politica_de_PERMISSAO_nunca_papel()
    {
        await using var factory = new AuthApiFactory(db);
        using var client = factory.CreateClient();
        var tenantEndpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1/tenant", StringComparison.Ordinal) && !e.RoutePattern.RawText.Contains("__probe", StringComparison.Ordinal))
            .ToList();
        Assert.True(tenantEndpoints.Count >= 4);

        foreach (var endpoint in tenantEndpoints)
        {
            Assert.NotNull(endpoint.Metadata.GetMetadata<TenantScopedMetadata>());
            var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.NotEmpty(authorize);
            Assert.All(authorize, a =>
            {
                Assert.True(string.IsNullOrEmpty(a.Roles), $"{endpoint.DisplayName}: autorização por papel ({a.Roles})");
                Assert.Contains(a.Policy, Permissions.All);
            });
        }

        // e o conjunto de políticas registradas é exatamente o de permissões (nenhuma política por nome de papel)
        var options = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthorizationOptions>>().Value;
        foreach (var permission in Permissions.All)
        {
            Assert.NotNull(options.GetPolicy(permission));
        }

        Assert.Null(options.GetPolicy(TenantRoles.Owner));
        Assert.Null(options.GetPolicy(TenantRoles.Editor));
    }
}
