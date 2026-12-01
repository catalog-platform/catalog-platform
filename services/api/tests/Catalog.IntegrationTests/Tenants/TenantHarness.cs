using System.Net;
using System.Text.Json.Nodes;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Catalog.IntegrationTests.Tenants;

public sealed record Person(Guid Id, string Email);

/// <summary>Dois tenants (A e B) novos por teste, cada um com owner e editor; escrita direta como administrador (a RLS não é o objeto aqui).</summary>
public sealed class World
{
    public Guid TenantA { get; init; }

    public Guid TenantB { get; init; }

    public required Person OwnerA { get; init; }

    public required Person EditorA { get; init; }

    public required Person OwnerB { get; init; }

    public required Person EditorB { get; init; }
}

public static class TenantHarness
{
    public static readonly WebApplicationFactoryClientOptions NoCookies = new() { HandleCookies = false, AllowAutoRedirect = false };

    public static Browser NewBrowser(AuthApiFactory factory, string? ip = null) => new(factory.CreateClient(NoCookies), ip);

    /// <summary>Instância da API com listener de NOTIFY ligado (conexão direta), como em produção.</summary>
    public static AuthApiFactory WithListener(DatabaseFixture db, Microsoft.Extensions.Time.Testing.FakeTimeProvider? time = null) =>
        new(db, time, new AuthApiOptions
        {
            Extra = new Dictionary<string, string>
            {
                ["TenantResolution:ListenerEnabled"] = "true",
                ["ConnectionStrings:CatalogAppDirect"] = db.AppConnectionString(Route.Direct),
                ["TenantResolution:MinReloadInterval"] = "00:00:00",
            },
        });

    public static async Task<Guid> CreateTenantAsync(DatabaseFixture db, string status = "active")
    {
        var id = Guid.NewGuid();
        await AuthHarness.ExecAsync(db, "INSERT INTO tenant (id, slug, display_name, status) VALUES (@i, @s, 'Loja', @st)", ("i", id), ("s", PublicDb.Unique("t")), ("st", status));
        return id;
    }

    public static async Task AddMembershipAsync(DatabaseFixture db, Guid tenant, Guid user, string role, string status = "active") =>
        await AuthHarness.ExecAsync(
            db,
            "INSERT INTO tenant_membership (tenant_id, user_id, role, status) VALUES (@t, @u, @r, @s)",
            ("t", tenant), ("u", user), ("r", role), ("s", status));

    public static async Task<Person> CreatePersonAsync(AuthApiFactory factory)
    {
        var email = AuthHarness.NewEmail();
        return new Person(await AuthHarness.CreateUserAsync(factory, email), email);
    }

    public static async Task<Person> CreateMemberAsync(AuthApiFactory factory, DatabaseFixture db, Guid tenant, string role, string status = "active")
    {
        var person = await CreatePersonAsync(factory);
        await AddMembershipAsync(db, tenant, person.Id, role, status);
        return person;
    }

    public static async Task<World> CreateWorldAsync(AuthApiFactory factory, DatabaseFixture db)
    {
        var a = await CreateTenantAsync(db);
        var b = await CreateTenantAsync(db);
        return new World
        {
            TenantA = a,
            TenantB = b,
            OwnerA = await CreateMemberAsync(factory, db, a, "owner"),
            EditorA = await CreateMemberAsync(factory, db, a, "editor"),
            OwnerB = await CreateMemberAsync(factory, db, b, "owner"),
            EditorB = await CreateMemberAsync(factory, db, b, "editor"),
        };
    }

    public static async Task<Browser> LoginAsync(AuthApiFactory factory, Person person)
    {
        var browser = NewBrowser(factory);
        var response = await browser.LoginAsync(person.Email);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // S5a: mudar papel e remover membro exigem reautenticação por senha recente (AUTH_REAUTH_REQUIRED); os testes de S4 reautenticam aqui.
        Assert.Equal(HttpStatusCode.NoContent, (await browser.ReauthAsync()).StatusCode);
        return browser;
    }

    public static Task<HttpResponseMessage> MembersAsync(this Browser browser, string query = "") =>
        browser.SendAsync(HttpMethod.Get, "/api/v1/tenant/members" + query);

    public static Task<HttpResponseMessage> MemberAsync(this Browser browser, Guid userId) =>
        browser.SendAsync(HttpMethod.Get, $"/api/v1/tenant/members/{userId}");

    public static async Task<List<Guid>> IdsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. ((JsonArray)(await Browser.Json(response))["items"]!).Select(i => Guid.Parse((string)i!["userId"]!))];
    }

    public static async Task<string> RoleInDbAsync(DatabaseFixture db, Guid tenant, Guid user) =>
        (await AuthHarness.ScalarAsync<string>(db, "SELECT role FROM tenant_membership WHERE tenant_id = @t AND user_id = @u", ("t", tenant), ("u", user)))!;

    public static async Task<string> StatusInDbAsync(DatabaseFixture db, Guid tenant, Guid user) =>
        (await AuthHarness.ScalarAsync<string>(db, "SELECT status FROM tenant_membership WHERE tenant_id = @t AND user_id = @u", ("t", tenant), ("u", user)))!;

    public static Task<long> ActiveOwnersAsync(DatabaseFixture db, Guid tenant) =>
        AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM tenant_membership WHERE tenant_id = @t AND role = 'owner' AND status = 'active'", ("t", tenant));
}
