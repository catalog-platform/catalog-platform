using System.Globalization;
using System.Text;

namespace Catalog.Domain.Hosting;

/// <summary>Resultado da normalização de host: ou o host canônico, ou um motivo de rejeição (sem eco da entrada).</summary>
public readonly record struct HostNormalization(bool IsValid, string Host, string? Reason)
{
    public static HostNormalization Ok(string host) => new(true, host, null);

    public static HostNormalization Rejected(string reason) => new(false, string.Empty, reason);
}

/// <summary>
/// Normalização de hostname (ADR-0003 c, T3). Função PURA: mesma regra no cadastro de domínio e na chave de cache.
/// Aceita só: minúsculas, porta, ponto final e IDN para punycode (implementado aqui, RFC 3492, sem depender de ICU:
/// o projeto roda com InvariantGlobalization). Rejeita lista, vírgula, espaço, '@', '#', '/', '\', controle, vazio,
/// IP, rótulo inválido e mais de 253 caracteres. Entrada com acentos decompostos (combinação) é rejeitada: só letras
/// e dígitos Unicode pré-compostos passam. ATENÇÃO: sem NFC/UTS #46 isto NÃO garante uma única grafia por host (formas
/// de compatibilidade como largura total, ou o mesmo nome em Unicode e em punycode, seguem sendo entradas distintas
/// ou convergem só por coincidência). O CADASTRO de domínio (S5c) deve normalizar/rejeitar duplicatas Unicode x punycode,
/// single-label, localhost e IP em hexadecimal; este tipo apenas canonicaliza o que aceita.
/// </summary>
public static class HostNormalizer
{
    public const int MaxHostLength = 253;
    public const int MaxLabelLength = 63;

    // Entrada crua máxima: 253 + ponto final + ":65535". Acima disso nem processa (limite antes de qualquer uso).
    private const int MaxRawLength = MaxHostLength + 1 + 6;
    private const string AcePrefix = "xn--";

    public static HostNormalization Normalize(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return HostNormalization.Rejected("vazio");
        }

        if (raw.Length > MaxRawLength)
        {
            return HostNormalization.Rejected("longo");
        }

        foreach (var c in raw)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c is ',' or '@' or '#' or '/' or '\\' or '?' or '%' or '[' or ']' or ';' or '*' or '_')
            {
                return HostNormalization.Rejected("caractere");
            }
        }

        var value = raw;
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            if (value.IndexOf(':', colon + 1) >= 0 || !IsPort(value.AsSpan(colon + 1)))
            {
                return HostNormalization.Rejected("porta");
            }

            value = value[..colon];
        }

        if (value.EndsWith('.'))
        {
            value = value[..^1];
        }

        if (value.Length == 0)
        {
            return HostNormalization.Rejected("vazio");
        }

        value = value.ToLowerInvariant();

        var labels = value.Split('.');
        var ascii = new StringBuilder(value.Length + 8);
        for (var i = 0; i < labels.Length; i++)
        {
            var label = ToAsciiLabel(labels[i]);
            if (label is null)
            {
                return HostNormalization.Rejected("rotulo");
            }

            if (i > 0)
            {
                ascii.Append('.');
            }

            ascii.Append(label);
        }

        var host = ascii.ToString();
        if (host.Length > MaxHostLength)
        {
            return HostNormalization.Rejected("longo");
        }

        // Endereço IPv4 (último rótulo numérico) não é hostname de loja.
        if (labels[^1].All(char.IsAsciiDigit))
        {
            return HostNormalization.Rejected("ip");
        }

        return HostNormalization.Ok(host);
    }

    private static bool IsPort(ReadOnlySpan<char> digits)
    {
        if (digits.Length is < 1 or > 5)
        {
            return false;
        }

        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        var port = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        return port is >= 1 and <= 65535;
    }

    /// <summary>Rótulo minúsculo para ASCII (LDH) canônico; null se inválido.</summary>
    private static string? ToAsciiLabel(string label)
    {
        if (label.Length == 0)
        {
            return null;
        }

        if (label.All(char.IsAscii))
        {
            if (!IsLdh(label) || label.Length > MaxLabelLength)
            {
                return null;
            }

            // xn-- precisa decodificar e re-codificar para o MESMO texto (forma canônica) com letras/dígitos válidos.
            if (label.StartsWith(AcePrefix, StringComparison.Ordinal))
            {
                var body = label[AcePrefix.Length..];
                var decoded = Punycode.Decode(body);
                if (decoded is null || decoded.Length == 0 || decoded.All(char.IsAscii)
                    || !decoded.All(c => char.IsLetterOrDigit(c) || c == '-') || decoded[0] == '-' || decoded[^1] == '-' || !decoded.All(c => c == char.ToLowerInvariant(c))
                    || Punycode.Encode(decoded) != body)
                {
                    return null;
                }
            }

            return label;
        }

        foreach (var c in label)
        {
            if (!(char.IsLetterOrDigit(c) || c == '-'))
            {
                return null;
            }
        }

        if (label[0] == '-' || label[^1] == '-')
        {
            return null;
        }

        var encoded = AcePrefix + Punycode.Encode(label);
        return encoded.Length > MaxLabelLength ? null : encoded;
    }

    private static bool IsLdh(string label)
    {
        if (label[0] == '-' || label[^1] == '-')
        {
            return false;
        }

        foreach (var c in label)
        {
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Punycode (RFC 3492) puro, sem globalização. <c>Decode</c> devolve null em entrada malformada.</summary>
internal static class Punycode
{
    private const int Base = 36;
    private const int TMin = 1;
    private const int TMax = 26;
    private const int Skew = 38;
    private const int Damp = 700;
    private const int InitialBias = 72;
    private const int InitialN = 128;

    public static string Encode(string input)
    {
        var codePoints = new List<int>();
        for (var i = 0; i < input.Length; i++)
        {
            var cp = char.ConvertToUtf32(input, i);
            if (char.IsHighSurrogate(input[i]))
            {
                i++;
            }

            codePoints.Add(cp);
        }

        var output = new StringBuilder();
        foreach (var cp in codePoints.Where(cp => cp < InitialN))
        {
            output.Append((char)cp);
        }

        var basic = output.Length;
        var handled = basic;
        if (basic > 0)
        {
            output.Append('-');
        }

        var n = InitialN;
        var delta = 0;
        var bias = InitialBias;
        while (handled < codePoints.Count)
        {
            var m = codePoints.Where(cp => cp >= n).Min();
            delta = checked(delta + ((m - n) * (handled + 1)));
            n = m;
            foreach (var cp in codePoints)
            {
                if (cp < n)
                {
                    delta = checked(delta + 1);
                }

                if (cp == n)
                {
                    var q = delta;
                    for (var k = Base; ; k += Base)
                    {
                        var t = k <= bias ? TMin : k >= bias + TMax ? TMax : k - bias;
                        if (q < t)
                        {
                            break;
                        }

                        output.Append(Digit(t + ((q - t) % (Base - t))));
                        q = (q - t) / (Base - t);
                    }

                    output.Append(Digit(q));
                    bias = Adapt(delta, handled + 1, handled == basic);
                    delta = 0;
                    handled++;
                }
            }

            delta++;
            n++;
        }

        return output.ToString();
    }

    public static string? Decode(string input)
    {
        var output = new List<int>();
        var lastDash = input.LastIndexOf('-');
        var start = 0;
        if (lastDash > 0)
        {
            foreach (var c in input[..lastDash])
            {
                output.Add(c);
            }

            start = lastDash + 1;
        }

        var n = InitialN;
        var i = 0;
        var bias = InitialBias;
        var index = start;
        try
        {
            while (index < input.Length)
            {
                var oldI = i;
                var w = 1;
                for (var k = Base; ; k += Base)
                {
                    if (index >= input.Length)
                    {
                        return null;
                    }

                    var digit = DigitValue(input[index++]);
                    if (digit < 0)
                    {
                        return null;
                    }

                    i = checked(i + (digit * w));
                    var t = k <= bias ? TMin : k >= bias + TMax ? TMax : k - bias;
                    if (digit < t)
                    {
                        break;
                    }

                    w = checked(w * (Base - t));
                }

                bias = Adapt(i - oldI, output.Count + 1, oldI == 0);
                n = checked(n + (i / (output.Count + 1)));
                i %= output.Count + 1;
                if (n > 0x10FFFF || (n >= 0xD800 && n <= 0xDFFF))
                {
                    return null;
                }

                output.Insert(i, n);
                i++;
            }
        }
        catch (OverflowException)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var cp in output)
        {
            sb.Append(char.ConvertFromUtf32(cp));
        }

        return sb.ToString();
    }

    private static int Adapt(int delta, int numPoints, bool first)
    {
        delta = first ? delta / Damp : delta / 2;
        delta += delta / numPoints;
        var k = 0;
        while (delta > ((Base - TMin) * TMax) / 2)
        {
            delta /= Base - TMin;
            k += Base;
        }

        return k + (((Base - TMin + 1) * delta) / (delta + Skew));
    }

    private static char Digit(int d) => (char)(d < 26 ? 'a' + d : '0' + (d - 26));

    private static int DigitValue(char c) => c switch
    {
        >= 'a' and <= 'z' => c - 'a',
        >= '0' and <= '9' => c - '0' + 26,
        _ => -1,
    };
}
