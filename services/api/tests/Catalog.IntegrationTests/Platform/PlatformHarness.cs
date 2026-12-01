using System.Net;
using System.Text.Json.Nodes;
using Catalog.Application.Platform;
using Catalog.Domain.Authentication;
using Catalog.Infrastructure.Identity;
using Catalog.IntegrationTests.Auth;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.Tenants;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Catalog.IntegrationTests.Platform;

public sealed record GrantBody(string? TenantSlug, string? Scope, string? Reason, int? Minutes, bool? Emergency);

public sealed record OperatorLogin(Guid Id, string Email, string Secret);

/// <summary>Fixtures da S5b. O relógio do teste parte do RELÓGIO REAL: o grant nasce com <c>now()</c> do banco, que o TimeProvider falso precisa alcançar.</summary>
internal static class PlatformHarness
{
    public static AuthApiFactory NewFactory(DatabaseFixture db, AuthApiOptions? options = null) =>
        new(db, new FakeTimeProvider(TimeProvider.System.GetUtcNow()), options);

    public static async Task<OperatorLogin> CreateOperatorAsync(AuthApiFactory factory)
    {
        var email = AuthHarness.NewEmail();
        var id = await AuthHarness.CreateUserAsync(factory, email, isOperator: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        var mfa = scope.ServiceProvider.GetRequiredService<MfaService>();
        var user = (await users.FindByIdAsync(id.ToString()))!;
        mfa.NewSecretForCli(user, out var secret);
        var secretText = Base32.Encode(secret);
        var codes = await mfa.ActivateFromCliAsync(user, secret, Totp.Compute(secret, Totp.StepOf(factory.Time.GetUtcNow())), "test", CancellationToken.None);
        Assert.NotNull(codes);
        return new OperatorLogin(id, email, secretText);
    }

    /// <summary>Senha, depois o 2º fator (código do PRÓXIMO passo): sessão de operador com mfa_at_utc = agora.</summary>
    public static async Task<Browser> LoginOperatorAsync(AuthApiFactory factory, OperatorLogin op)
    {
        IdentityHarness.NextStep(factory);
        var (response, browser) = await IdentityHarness.LoginWithSecondFactorAsync(factory, op.Email, IdentityHarness.CodeNow(factory, op.Secret));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    public static async Task<string> SlugAsync(DatabaseFixture db, Guid tenantId) =>
        (await AuthHarness.ScalarAsync<string>(db, "SELECT slug FROM tenant WHERE id = @t", ("t", tenantId)))!;

    public static Task<HttpResponseMessage> RequestAsync(Browser op, string slug, string scope = "read", int minutes = 30, bool emergency = false, string reason = "suporte ao cliente") =>
        op.SendAsync(HttpMethod.Post, "/api/v1/platform/grants", new GrantBody(slug, scope, reason, minutes, emergency));

    public static async Task<Guid> GrantIdAsync(HttpResponseMessage response) => Guid.Parse((string)(await Browser.Json(response))["id"]!);

    /// <summary>Folga do relógio entre o <c>now()</c> do banco (início do grant) e o relógio falso.</summary>
    public static void SettleClock(AuthApiFactory factory) => factory.Time.Advance(TimeSpan.FromSeconds(3));

    public static Task<long> AuditCountAsync(DatabaseFixture db, Guid tenantId, string kind) =>
        AuthHarness.ScalarAsync<long>(db, "SELECT count(*) FROM audit_log WHERE tenant_id = @t AND actor_kind = @k", ("t", tenantId), ("k", kind));
}
