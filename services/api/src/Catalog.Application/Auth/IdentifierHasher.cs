using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Catalog.Application.Auth;

/// <summary>
/// <c>identifier_hash</c> = HMAC-SHA256(chave do ambiente, e-mail normalizado). A mesma função vale para e-mail existente e
/// inexistente (anti-enumeração) e resiste a dicionário de e-mails (a chave nunca vai ao git nem ao banco).
/// As demais chaves (par identificador+IP, 2º fator, código de recuperação) usam sub-chaves derivadas com rótulo próprio: espaços de
/// valores disjuntos na mesma tabela, sem colisão com o identificador de e-mail.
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

    /// <summary>Chave do par (conta, origem) do lockout: o atacante só bloqueia a si mesmo, a partir do próprio IP.</summary>
    public byte[] HashPair(string normalizedEmail, string origin)
    {
        ArgumentNullException.ThrowIfNull(normalizedEmail);
        ArgumentNullException.ThrowIfNull(origin);
        return Scoped("pair", normalizedEmail.Length.ToString(CultureInfo.InvariantCulture) + ":" + normalizedEmail + "|" + origin);
    }

    /// <summary>Chave do lockout do 2º fator (por usuário; independente do de senha).</summary>
    public byte[] HashTwoFactor(Guid userId) => Scoped("2fa", userId.ToString("N"));

    /// <summary>Hash de código de recuperação: HMAC com chave do servidor (um vazamento só do banco não permite testar códigos offline).</summary>
    public byte[] HashRecoveryCode(Guid userId, string normalizedCode)
    {
        ArgumentNullException.ThrowIfNull(normalizedCode);
        return Scoped("recovery", userId.ToString("N") + ":" + normalizedCode);
    }

    private byte[] Scoped(string label, string value)
    {
        var subKey = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes("catalog-hash-v1:" + label));
        return HMACSHA256.HashData(subKey, Encoding.UTF8.GetBytes(value));
    }
}
