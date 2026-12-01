using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Catalog.Domain.Authentication;

/// <summary>Base32 (RFC 4648, alfabeto A-Z 2-7, sem preenchimento): formato do segredo que os aplicativos autenticadores aceitam.</summary>
public static class Base32
{
    public const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var builder = new StringBuilder((data.Length * 8 / 5) + 1);
        var buffer = 0;
        var bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                builder.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }

            buffer &= (1 << bits) - 1;
        }

        if (bits > 0)
        {
            builder.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return builder.ToString();
    }

    public static bool TryDecode(string? text, out byte[] data)
    {
        data = [];
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var bytes = new List<byte>((text.Length * 5 / 8) + 1);
        var buffer = 0;
        var bits = 0;
        foreach (var raw in text)
        {
            var value = Alphabet.IndexOf(char.ToUpperInvariant(raw), StringComparison.Ordinal);
            if (value < 0)
            {
                return false;
            }

            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
                buffer &= (1 << bits) - 1;
            }
        }

        data = [.. bytes];
        return true;
    }
}

/// <summary>
/// TOTP (RFC 6238 sobre HOTP, RFC 4226): HMAC-SHA1, 6 dígitos, passo de 30 s. SHA-1 é o único algoritmo que os aplicativos autenticadores
/// aceitam de forma universal; aqui ele só autentica um HMAC (não há colisão a explorar). Função pura: o instante entra por parâmetro.
/// </summary>
public static class Totp
{
    public const int Digits = 6;
    public const int PeriodSeconds = 30;
    public const int SecretBytes = 20;

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(SecretBytes);

    public static long StepOf(DateTimeOffset instant) => instant.ToUnixTimeSeconds() / PeriodSeconds;

    public static string Compute(ReadOnlySpan<byte> secret, long step, int digits = Digits)
    {
        Span<byte> counter = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> mac = stackalloc byte[20];
#pragma warning disable CA5350 // RFC 6238: SHA-1 é o padrão dos autenticadores; usado só como HMAC.
        HMACSHA1.HashData(secret, counter, mac);
#pragma warning restore CA5350
        var offset = mac[19] & 0x0F;
        var binary = ((mac[offset] & 0x7F) << 24) | (mac[offset + 1] << 16) | (mac[offset + 2] << 8) | mac[offset + 3];
        var modulus = 1;
        for (var i = 0; i < digits; i++)
        {
            modulus *= 10;
        }

        return (binary % modulus).ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }

    /// <summary>Só 6 dígitos ASCII (espaços e hífen de agrupamento são ignorados); qualquer outra coisa não é um código TOTP.</summary>
    public static bool TryNormalize(string? input, out string code)
    {
        code = string.Empty;
        if (string.IsNullOrWhiteSpace(input) || input.Length > 16)
        {
            return false;
        }

        var builder = new StringBuilder(Digits);
        foreach (var c in input)
        {
            if (c is ' ' or '-')
            {
                continue;
            }

            if (c is < '0' or > '9')
            {
                return false;
            }

            builder.Append(c);
        }

        code = builder.ToString();
        return code.Length == Digits;
    }

    /// <summary>
    /// Confere o código nos passos <c>[atual - tolerância, atual + tolerância]</c> e devolve o passo aceito, ou nulo. ANTI-REUSO: só vale um
    /// passo MAIOR que <paramref name="lastAcceptedStep"/> (o mesmo código no mesmo passo, ou em passo anterior, é recusado). Todos os passos
    /// são calculados e comparados em tempo constante (sem saída antecipada).
    /// </summary>
    public static long? Verify(ReadOnlySpan<byte> secret, string? input, DateTimeOffset now, long? lastAcceptedStep, int tolerance = 1)
    {
        if (!TryNormalize(input, out var code))
        {
            return null;
        }

        var current = StepOf(now);
        var provided = Encoding.ASCII.GetBytes(code);
        long? accepted = null;
        for (var step = current - tolerance; step <= current + tolerance; step++)
        {
            var expected = Encoding.ASCII.GetBytes(Compute(secret, step));
            var equal = CryptographicOperations.FixedTimeEquals(expected, provided);
            if (equal && (lastAcceptedStep is null || step > lastAcceptedStep) && (accepted is null || step > accepted))
            {
                accepted = step;
            }
        }

        return accepted;
    }

    /// <summary>URI <c>otpauth://</c> (formato Google Authenticator) para QR no cliente. O segredo vai só aqui e na resposta do cadastro.</summary>
    public static string ProvisioningUri(string issuer, string account, ReadOnlySpan<byte> secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(issuer);
        ArgumentException.ThrowIfNullOrEmpty(account);
        var label = Uri.EscapeDataString(issuer) + ":" + Uri.EscapeDataString(account);
        return $"otpauth://totp/{label}?secret={Base32.Encode(secret)}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={PeriodSeconds}";
    }
}

/// <summary>Códigos de recuperação do 2º fator: 10 caracteres base32 (50 bits) em dois grupos de 5; uso único (guardados só em hash).</summary>
public static class RecoveryCodes
{
    public const int Count = 10;
    public const int Length = 10;

    public static IReadOnlyList<string> Generate(int count = Count)
    {
        var codes = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var raw = RandomNumberGenerator.GetBytes(Length);
            var builder = new StringBuilder(Length + 1);
            for (var j = 0; j < Length; j++)
            {
                if (j == Length / 2)
                {
                    builder.Append('-');
                }

                builder.Append(Base32.Alphabet[raw[j] & 31]); // 256 % 32 == 0: sem viés
            }

            codes.Add(builder.ToString());
        }

        return codes;
    }

    /// <summary>Forma canônica (maiúsculas, sem hífen nem espaço) ou nulo se não parece um código de recuperação.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 32)
        {
            return null;
        }

        var builder = new StringBuilder(Length);
        foreach (var raw in input)
        {
            if (raw is ' ' or '-')
            {
                continue;
            }

            var c = char.ToUpperInvariant(raw);
            if (!Base32.Alphabet.Contains(c, StringComparison.Ordinal))
            {
                return null;
            }

            builder.Append(c);
        }

        return builder.Length == Length ? builder.ToString() : null;
    }
}
