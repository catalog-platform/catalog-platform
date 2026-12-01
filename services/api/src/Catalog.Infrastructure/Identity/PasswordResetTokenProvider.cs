using System.Buffers.Text;
using System.Security.Cryptography;
using Catalog.Application.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// Token de redefinição de senha (ADR a, B4): valor PROTEGIDO (Data Protection), nunca guardado, atrelado ao usuário, ao propósito e ao
/// <c>SecurityStamp</c> (a troca de senha rotaciona o stamp, então o token é de USO ÚNICO) e válido por <c>Auth:Reset:TokenLifespan</c>
/// (30 min). Escrito à mão, e não com o <c>DataProtectorTokenProvider</c> do framework, porque este lê o relógio do sistema
/// (propriedade estática do .NET): aqui o relógio é o <see cref="TimeProvider"/>, então a expiração é testável e honra a política do projeto.
/// </summary>
public sealed class PasswordResetTokenProvider(IDataProtectionProvider protection, TimeProvider time, IOptions<AuthOptions> options)
    : IUserTwoFactorTokenProvider<AppUser>
{
    public const string Name = "CatalogPasswordReset";

    private const byte Version = 1;

    private IDataProtector Protector => protection.CreateProtector("catalog.password-reset.v1");

    public Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<AppUser> manager, AppUser user) => Task.FromResult(false);

    public async Task<string> GenerateAsync(string purpose, UserManager<AppUser> manager, AppUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(user);
        var stamp = await manager.GetSecurityStampAsync(user).ConfigureAwait(false) ?? string.Empty;
        using var stream = new MemoryStream();
        await using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Version);
            writer.Write(time.GetUtcNow().ToUnixTimeSeconds());
            writer.Write(user.Id.ToByteArray());
            writer.Write(purpose);
            writer.Write(stamp);
        }

        return Base64Url.EncodeToString(Protector.Protect(stream.ToArray()));
    }

    public async Task<bool> ValidateAsync(string purpose, string token, UserManager<AppUser> manager, AppUser user)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrEmpty(token) || token.Length > 1024)
        {
            return false;
        }

        try
        {
            using var stream = new MemoryStream(Protector.Unprotect(Base64Url.DecodeFromChars(token)));
            using var reader = new BinaryReader(stream);
            if (reader.ReadByte() != Version)
            {
                return false;
            }

            var issued = DateTimeOffset.FromUnixTimeSeconds(reader.ReadInt64());
            var userId = new Guid(reader.ReadBytes(16));
            var tokenPurpose = reader.ReadString();
            var stamp = reader.ReadString();
            var now = time.GetUtcNow();
            var current = await manager.GetSecurityStampAsync(user).ConfigureAwait(false) ?? string.Empty;

            return userId == user.Id
                && string.Equals(tokenPurpose, purpose, StringComparison.Ordinal)
                && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(stamp), System.Text.Encoding.UTF8.GetBytes(current))
                && issued <= now.AddMinutes(1)
                && now - issued <= options.Value.Reset.TokenLifespan;
        }
#pragma warning disable CA1031 // qualquer defeito do token (adulterado, truncado, de outro ambiente) = inválido, sem detalhe
        catch (Exception ex) when (ex is CryptographicException or FormatException or EndOfStreamException or ArgumentException or OverflowException)
#pragma warning restore CA1031
        {
            return false;
        }
    }
}
