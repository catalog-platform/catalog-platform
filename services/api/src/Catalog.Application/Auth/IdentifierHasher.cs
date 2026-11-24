using System.Security.Cryptography;
using System.Text;

namespace Catalog.Application.Auth;

/// <summary>
/// <c>identifier_hash</c> = HMAC-SHA256(chave do ambiente, e-mail normalizado). A mesma função vale para e-mail existente e
/// inexistente (anti-enumeração) e resiste a dicionário de e-mails (a chave nunca vai ao git nem ao banco).
/// </summary>
public sealed class IdentifierHasher(byte[] key)
{
    private readonly byte[] _key = key.Length >= 32 ? key : throw new ArgumentException("Chave HMAC curta demais.", nameof(key));

    public static IdentifierHasher FromBase64(string base64) => new(Convert.FromBase64String(base64));

    public byte[] Hash(string normalizedEmail)
    {
        ArgumentNullException.ThrowIfNull(normalizedEmail);
        return HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(normalizedEmail));
    }
}
