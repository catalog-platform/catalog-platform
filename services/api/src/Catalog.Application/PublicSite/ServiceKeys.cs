using System.Security.Cryptography;
using System.Text;

namespace Catalog.Application.PublicSite;

/// <summary>Chave de serviço: gerada com 32 bytes aleatórios; guardada só como SHA-256 (<c>service_client.key_hash_*</c>).</summary>
public static class ServiceKeys
{
    public const int MaxKeyLength = 256;
    public const int HashLength = 32;

    public static string Generate() => "ck_" + Base64Url(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return SHA256.HashData(Encoding.UTF8.GetBytes(key));
    }

    /// <summary>
    /// Compara o hash da chave apresentada com TODOS os hashes ativos, sempre em tempo constante e sem sair cedo
    /// (o tempo não revela qual cliente nem quantos bytes bateram). Devolve o cliente ou null.
    /// </summary>
    public static ServiceClientRow? Match(string? presented, IReadOnlyList<ServiceClientRow> clients)
    {
        ArgumentNullException.ThrowIfNull(clients);
        var valid = !string.IsNullOrEmpty(presented) && presented.Length <= MaxKeyLength;
        var hash = Hash(valid ? presented! : string.Empty);
        ServiceClientRow? found = null;
        foreach (var client in clients)
        {
            var m1 = CryptographicOperations.FixedTimeEquals(hash, client.KeyHash1);
            var m2 = client.KeyHash2 is { } second && CryptographicOperations.FixedTimeEquals(hash, second);
            if ((m1 | m2) && valid)
            {
                found = client;
            }
        }

        return found;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
