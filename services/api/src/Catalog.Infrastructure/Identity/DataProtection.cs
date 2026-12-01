using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Catalog.Infrastructure.Identity;

/// <summary>
/// Data Protection (ADR-0003 a, I3, R11): um ANEL de chaves por ambiente (<c>Ring</c>) e uma chave-mestra por ambiente, ambas por
/// configuração (secret do Fly), nunca no git. A chave de cada anel é derivada (HKDF) da mestra + nome do anel: copiar a linha de um
/// ambiente para outro não a decifra.
/// </summary>
public sealed partial class DataProtectionSettings
{
    public const string SectionName = "DataProtection";

    /// <summary>Nome do ambiente/anel (<c>production</c>, <c>staging</c>, <c>preview-123</c>...). Obrigatório: falha fechada.</summary>
    public string Ring { get; set; } = string.Empty;

    /// <summary>Chave-mestra em base64 (mínimo 32 bytes). Por ambiente; previews nunca recebem a de produção.</summary>
    public string MasterKey { get; set; } = string.Empty;

    public string? Check()
    {
        if (!RingRegex().IsMatch(Ring))
        {
            return "DataProtection:Ring é obrigatório (a-z, 0-9 e '-', até 40 caracteres).";
        }

        try
        {
            if (Convert.FromBase64String(MasterKey).Length < 32)
            {
                return "DataProtection:MasterKey deve ter ao menos 32 bytes.";
            }
        }
        catch (FormatException)
        {
            return "DataProtection:MasterKey deve ser base64.";
        }

        return null;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant, 200)]
    private static partial Regex RingRegex();
}

/// <summary>AES-256-GCM com chave derivada da mestra por HKDF; o nome do anel entra como dado associado.</summary>
public sealed class MasterKeyCipher
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly DataProtectionSettings _settings;
    private readonly Lazy<byte[]> _lazyKey;

    // Derivação PREGUIÇOSA: um host sem banco/segredos (testes, geração do OpenAPI) sobe sem tocar na chave-mestra.
    public MasterKeyCipher(DataProtectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _lazyKey = new Lazy<byte[]>(() => HKDF.DeriveKey(
            HashAlgorithmName.SHA256, Convert.FromBase64String(settings.MasterKey), 32, salt: null, info: Encoding.UTF8.GetBytes("catalog-dp-v1:" + settings.Ring)));
    }

    private byte[] _key => _lazyKey.Value;

    private byte[] _associated => Encoding.UTF8.GetBytes(_settings.Ring);

    public string Encrypt(string plaintext)
    {
        var data = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[data.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, data, cipher, tag, _associated);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Decrypt(string payload)
    {
        var raw = Convert.FromBase64String(payload);
        if (raw.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Payload de chave inválido.");
        }

        var plain = new byte[raw.Length - NonceSize - TagSize];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(raw.AsSpan(0, NonceSize), raw.AsSpan(NonceSize + TagSize), raw.AsSpan(NonceSize, TagSize), plain, _associated);
        return Encoding.UTF8.GetString(plain);
    }
}

public sealed class MasterKeyXmlEncryptor(MasterKeyCipher cipher) : IXmlEncryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);
        var element = new XElement("masterKeyEncrypted", new XAttribute("v", "1"), cipher.Encrypt(plaintextElement.ToString(SaveOptions.DisableFormatting)));
        return new EncryptedXmlInfo(element, typeof(MasterKeyXmlDecryptor));
    }
}

/// <summary>Instanciado pelo Data Protection pelo tipo gravado no XML; recebe a cifra por DI.</summary>
public sealed class MasterKeyXmlDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);
        return XElement.Parse(services.GetRequiredService<MasterKeyCipher>().Decrypt(encryptedElement.Value));
    }
}

/// <summary>Anel de chaves em <c>data_protection_key</c> (como <c>catalog_auth</c>). Cada ambiente só enxerga as linhas do seu prefixo.</summary>
public sealed class DbXmlRepository(Func<NpgsqlDataSource> authSource, string ring) : IXmlRepository
{
    private readonly string _prefix = ring + "/";

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var command = authSource().CreateCommand("SELECT xml FROM data_protection_key WHERE starts_with(friendly_name, @prefix) ORDER BY friendly_name");
        command.Parameters.AddWithValue("prefix", _prefix);
        using var reader = command.ExecuteReader();
        var result = new List<XElement>();
        while (reader.Read())
        {
            result.Add(XElement.Parse(reader.GetString(0)));
        }

        return result;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentException.ThrowIfNullOrEmpty(friendlyName);
        using var command = authSource().CreateCommand(
            "INSERT INTO data_protection_key (friendly_name, xml) VALUES (@name, @xml) ON CONFLICT (friendly_name) DO UPDATE SET xml = EXCLUDED.xml");
        command.Parameters.AddWithValue("name", _prefix + friendlyName);
        command.Parameters.AddWithValue("xml", element.ToString(SaveOptions.DisableFormatting));
        command.ExecuteNonQuery();
    }
}

internal sealed class KeyManagementSetup(IServiceProvider services) : IConfigureOptions<KeyManagementOptions>
{
    public void Configure(KeyManagementOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var settings = services.GetRequiredService<DataProtectionSettings>();
        options.XmlRepository = new DbXmlRepository(() => services.GetRequiredKeyedService<NpgsqlDataSource>(Persistence.DatabaseConnectionNames.Auth), settings.Ring);
        options.XmlEncryptor = new MasterKeyXmlEncryptor(services.GetRequiredService<MasterKeyCipher>());
    }
}
