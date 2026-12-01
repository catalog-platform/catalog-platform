using Catalog.Application.Errors;
using Catalog.Domain.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// Cria usuário confirmado pela política de senha (usado pela CLI do bootstrap; não há rota HTTP para isto). A senha chega só como
/// parâmetro em memória: nunca é registrada, nem devolvida.
/// </summary>
public sealed class UserProvisioningService(UserManager<AppUser> users)
{
    public async Task<Result<Guid>> CreateConfirmedAsync(string? email, string? password, bool isOperator, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = EmailNormalizer.Normalize(email);
        if (!EmailNormalizer.IsPlausible(normalized))
        {
            return Result<Guid>.Fail(ErrorCatalog.Get(ErrorCodes.ValidationFailed, new Dictionary<string, string[]> { ["email"] = ["Informe um e-mail válido."] }));
        }

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = normalized,
            Email = normalized,
            EmailConfirmed = true,
            PlatformRole = isOperator ? AppUser.PlatformRoleOperator : null,
        };

        var created = await users.CreateAsync(user, password ?? string.Empty).ConfigureAwait(false);
        if (created.Succeeded)
        {
            return Result<Guid>.Ok(user.Id);
        }

        var passwordErrors = created.Errors.Where(e => e.Code == "PasswordPolicy").Select(e => e.Description).ToArray();
        var fields = new Dictionary<string, string[]>();
        if (passwordErrors.Length > 0)
        {
            fields["password"] = passwordErrors;
        }

        if (created.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
        {
            fields["email"] = ["Já existe um usuário com este e-mail."];
        }

        return Result<Guid>.Fail(ErrorCatalog.Get(ErrorCodes.ValidationFailed, fields));
    }
}
