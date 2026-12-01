using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Application.Errors;
using Catalog.Application.Platform;
using Catalog.Domain.Hosting;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Platform;

/// <summary>Domínio pedido/registrado + o que o registrante precisa publicar no DNS. O token só existe AQUI (uma vez); no banco fica o SHA-256.</summary>
public sealed record DomainRegistration(DomainView Domain, string TxtName, string TxtValue);

/// <summary>
/// Ciclo de vida do tenant e dos domínios (S5c): valida a entrada (slug, e-mail, hostname pela <see cref="DomainRegistrationPolicy"/>), gera o token
/// (256 bits, só o hash vai ao banco), chama as funções definer e avisa por e-mail (assíncrono). Nada aqui decide acesso: operador e owner são
/// conferidos pela política da rota E de novo pela função no banco.
/// </summary>
public sealed partial class TenantLifecycleService(
    IPlatformTenantStore platform,
    ITenantDomainStore owner,
    UserManager<AppUser> users,
    SecurityNotifier notifier,
    IOptions<AuthOptions> options)
{
    public const int MaxDisplayNameLength = 100;
    public const string TxtPrefix = "_catalog-verify.";

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex SlugPattern();

    private static Result<T> Invalid<T>(string field, string message) =>
        Result<T>.Fail(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { [field] = [message] }));

    public Task<IReadOnlyList<TenantView>> ListAsync(Guid operatorId, CancellationToken cancellationToken) => platform.ListAsync(operatorId, cancellationToken);

    public Task<Result<TenantView>> CreateAsync(Guid operatorId, string? slug, string? displayName, CancellationToken cancellationToken)
    {
        if (slug is null || !SlugPattern().IsMatch(slug))
        {
            return Task.FromResult(Invalid<TenantView>("slug", "Use de 1 a 63 letras minúsculas, números e hífens (sem hífen nas pontas)."));
        }

        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > MaxDisplayNameLength)
        {
            return Task.FromResult(Invalid<TenantView>("displayName", $"Informe o nome da loja (até {MaxDisplayNameLength} caracteres)."));
        }

        return platform.CreateAsync(operatorId, slug, displayName.Trim(), cancellationToken);
    }

    public Task<Result<TenantView>> SetSuspendedAsync(Guid operatorId, Guid tenantId, bool suspend, CancellationToken cancellationToken) =>
        platform.SetSuspendedAsync(operatorId, tenantId, suspend, cancellationToken);

    /// <summary>Convida o PRIMEIRO owner (tenant sem owner ativo). O link vai só por e-mail; a resposta HTTP nunca carrega o token.</summary>
    public async Task<Result<Guid>> InviteFirstOwnerAsync(Guid operatorId, Guid tenantId, string? email, CancellationToken cancellationToken)
    {
        var trimmed = email?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 254 || !System.Net.Mail.MailAddress.TryCreate(trimmed, out var address) || address.Address != trimmed)
        {
            return Invalid<Guid>("email", "Informe um e-mail válido.");
        }

        var token = NewToken();
        var result = await platform.InviteFirstOwnerAsync(operatorId, tenantId, users.NormalizeEmail(trimmed)!, Hash(token), cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            notifier.OwnerInvitation(trimmed, $"{options.Value.Reset.BaseUrl.TrimEnd('/')}/convite#token={token}");
        }

        return result;
    }

    public Task<IReadOnlyList<DomainView>> ListDomainsAsync(Guid operatorId, Guid tenantId, CancellationToken cancellationToken) =>
        platform.ListDomainsAsync(operatorId, tenantId, cancellationToken);

    public Task<Result<DomainRegistration>> RegisterDomainAsync(Guid operatorId, Guid tenantId, string? hostname, CancellationToken cancellationToken) =>
        RegisterAsync(hostname, (host, hash) => platform.RegisterDomainAsync(operatorId, tenantId, host, hash, cancellationToken));

    public Task<Result<DomainRegistration>> RequestDomainAsync(string? hostname, CancellationToken cancellationToken) =>
        RegisterAsync(hostname, (host, hash) => owner.RequestAsync(host, hash, cancellationToken));

    private async Task<Result<DomainRegistration>> RegisterAsync(string? hostname, Func<string, byte[], Task<Result<DomainView>>> register)
    {
        var validation = DomainRegistrationPolicy.Validate(hostname, options.Value.Platform.BlockedDomainSuffixes);
        if (!validation.IsValid)
        {
            return Result<DomainRegistration>.Fail(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { ["hostname"] = ["Informe um domínio válido, como loja.exemplo.com.br."] }));
        }

        var token = NewToken();
        var result = await register(validation.Hostname, Hash(token)).ConfigureAwait(false);
        return result.IsSuccess
            ? Result<DomainRegistration>.Ok(new DomainRegistration(result.Value, TxtPrefix + result.Value.Hostname, token))
            : Result<DomainRegistration>.Fail(result.Error!);
    }

    /// <summary>Operador confirma o domínio informando o token que viu no DNS (prova de controle manual; a automática é da F4). Token errado e prazo vencido dão a MESMA resposta.</summary>
    public async Task<Result<DomainView>> VerifyDomainAsync(Guid operatorId, Guid domainId, string? token, bool primary, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Trim().Length > 128)
        {
            return Invalid<DomainView>("token", "Informe o código publicado no DNS.");
        }

        var result = await platform.VerifyDomainAsync(operatorId, domainId, Hash(token.Trim()), primary, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Result<DomainView>.Fail(result.Error!);
        }

        return result.Value == DomainVerificationOutcome.Verified
            ? await platform.GetDomainAsync(operatorId, domainId, cancellationToken).ConfigureAwait(false)
            : Result<DomainView>.Fail(ErrorCatalog.Get(ErrorCodes.DomainVerificationFailed));
    }

    public Task<Result> RemoveDomainAsync(Guid operatorId, Guid domainId, CancellationToken cancellationToken) =>
        platform.RemoveDomainAsync(operatorId, domainId, cancellationToken);

    public Task<IReadOnlyList<DomainView>> ListOwnDomainsAsync(CancellationToken cancellationToken) => owner.ListAsync(cancellationToken);

    public Task<Result> CancelOwnDomainAsync(Guid domainId, CancellationToken cancellationToken) => owner.CancelAsync(domainId, cancellationToken);

    private static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
