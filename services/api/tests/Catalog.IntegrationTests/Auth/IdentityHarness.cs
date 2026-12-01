using System.Net;
using System.Text.Json.Nodes;
using Catalog.Application.Email;
using Catalog.Domain.Authentication;
using Catalog.Infrastructure.Email;
using Catalog.IntegrationTests.Database;
using Catalog.IntegrationTests.PublicSite;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Catalog.IntegrationTests.Auth;

/// <summary>Fixtures da S5a: caixa de saída de e-mail, relógio do TOTP e cadastro/login com 2º fator.</summary>
internal static class IdentityHarness
{
    public static readonly WebApplicationFactoryClientOptions NoCookies = new() { HandleCookies = false, AllowAutoRedirect = false };

    public static Browser NewBrowser(AuthApiFactory factory, string? ip = null) => new(factory.CreateClient(NoCookies), ip);

    /// <summary><c>Cache-Control: private, no-store</c> (as diretivas; a ordem de serialização do cabeçalho não importa).</summary>
    public static void AssertPrivateNoStore(HttpResponseMessage response)
    {
        var cache = response.Headers.CacheControl;
        Assert.True(cache is { NoStore: true, Private: true }, "Cache-Control: " + cache);
    }

    public static EmailOutbox Outbox(AuthApiFactory factory) => factory.Services.GetRequiredService<EmailOutbox>();

    /// <summary>
    /// Espera a fila de e-mail ESVAZIAR: a fila é FIFO com um só leitor, então quando a mensagem sentinela (enfileirada agora) chega à caixa de
    /// saída, tudo o que foi enfileirado antes já foi despachado. Permite afirmar AUSÊNCIA de e-mail sem esperas fixas.
    /// </summary>
    public static async Task DrainAsync(AuthApiFactory factory)
    {
        var marker = $"drain-{Guid.NewGuid():N}@drain.test";
        Assert.True(factory.Services.GetRequiredService<IEmailEnqueuer>().TryEnqueue(EmailMessage.Notice(EmailKind.PasswordChanged, marker)));
        Assert.True(await Http.UntilAsync(() => Task.FromResult(Outbox(factory).Messages.Any(m => m.To == marker)), TimeSpan.FromSeconds(10)), "a fila de e-mail não esvaziou");
    }

    public static async Task<IReadOnlyList<EmailMessage>> MailAsync(AuthApiFactory factory, EmailKind kind, string to)
    {
        await DrainAsync(factory);
        return [.. Outbox(factory).Messages.Where(m => m.Kind == kind && string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>Extrai <c>uid</c> e <c>token</c> do fragmento do link de redefinição.</summary>
    public static (Guid UserId, string Token, string BaseUrl) ParseResetLink(string link)
    {
        var uri = new Uri(link);
        var fragment = uri.Fragment.TrimStart('#').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);
        return (Guid.ParseExact(fragment["uid"], "N"), Uri.UnescapeDataString(fragment["token"]), uri.GetLeftPart(UriPartial.Authority));
    }

    public static string CodeNow(AuthApiFactory factory, string secretBase32, int stepOffset = 0)
    {
        Assert.True(Base32.TryDecode(secretBase32, out var secret));
        return Totp.Compute(secret, Totp.StepOf(factory.Time.GetUtcNow()) + stepOffset);
    }

    /// <summary>Avança o relógio até o PRÓXIMO passo de 30 s (um código novo, nunca igual ao já usado).</summary>
    public static void NextStep(AuthApiFactory factory) => factory.Time.Advance(TimeSpan.FromSeconds(31));

    public sealed record Enrolled(string Email, Guid UserId, string Secret, IReadOnlyList<string> RecoveryCodes);

    /// <summary>Cria o usuário, entra, reautentica, cadastra e confirma o 2º fator. Devolve o segredo e os códigos de recuperação.</summary>
    public static async Task<Enrolled> EnrollAsync(AuthApiFactory factory, bool isOperator = false)
    {
        var email = AuthHarness.NewEmail();
        var id = await AuthHarness.CreateUserAsync(factory, email, isOperator: isOperator);
        var browser = NewBrowser(factory);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.ReauthAsync()).StatusCode);
        var setup = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/setup");
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var secret = (string)(await Browser.Json(setup))["secret"]!;
        var confirm = await browser.SendAsync(HttpMethod.Post, "/api/v1/mfa/confirm", new { code = CodeNow(factory, secret) });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var codes = ((JsonArray)(await Browser.Json(confirm))["recoveryCodes"]!).Select(c => (string)c!).ToArray();
        return new Enrolled(email, id, secret, codes);
    }

    /// <summary>Senha certa, depois o 2º fator: devolve a resposta do segundo passo e o navegador (com cookies).</summary>
    public static async Task<(HttpResponseMessage Response, Browser Browser)> LoginWithSecondFactorAsync(AuthApiFactory factory, string email, string code, string? ip = null)
    {
        var browser = NewBrowser(factory, ip);
        var first = await browser.LoginAsync(email);
        Assert.Equal("AUTH_MFA_REQUIRED", await Browser.ErrorCodeAsync(first));
        var second = await browser.SendAsync(HttpMethod.Post, "/api/v1/session/two-factor", new { code });
        if (second.StatusCode == HttpStatusCode.OK)
        {
            browser.CsrfToken = (string)(await Browser.Json(second))["requestToken"]!;
        }

        return (second, browser);
    }

    public static async Task<JsonArray> ClaimsAsync(Browser browser) =>
        (JsonArray)(await Browser.Json(await browser.SendAsync(HttpMethod.Get, "/__test/claims")))["claims"]!;

    public static async Task<string?> ClaimAsync(Browser browser, string type) =>
        (await ClaimsAsync(browser)).FirstOrDefault(c => (string?)c!["type"] == type)?["value"]?.GetValue<string>();

    public static async Task<string> SecurityStampAsync(DatabaseFixture db, Guid userId) =>
        (await AuthHarness.ScalarAsync<string>(db, "SELECT security_stamp FROM app_user WHERE id = @i", ("i", userId)))!;
}
