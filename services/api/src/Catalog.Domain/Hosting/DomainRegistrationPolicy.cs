namespace Catalog.Domain.Hosting;

/// <summary>Resultado do cadastro de domínio: o host canônico (minúsculo, punycode) ou o motivo da rejeição (sem eco da entrada).</summary>
public readonly record struct DomainValidation(bool IsValid, string Hostname, string? Reason)
{
    public static DomainValidation Ok(string hostname) => new(true, hostname, null);

    public static DomainValidation Rejected(string reason) => new(false, string.Empty, reason);
}

/// <summary>
/// Regra do CADASTRO de domínio (S5c; ADR-0003 c, T7/T8, N3). Função PURA, em cima do <see cref="HostNormalizer"/> (que só canonicaliza):
/// rejeita porta, rótulo único (<c>localhost</c>, <c>intranet</c>), IP em decimal/hexadecimal/octal, TLDs reservados (<c>.localhost</c>,
/// <c>.local</c>, <c>.internal</c>, <c>.arpa</c>, <c>.invalid</c>) e sufixos configurados (domínio da plataforma), rótulo IDN de ESCRITA MISTA
/// (latim + cirílico/grego, ...) e rótulo inteiro em cirílico/grego feito só de letras que imitam o latim. Unicode e punycode do mesmo nome
/// convergem para o mesmo host canônico (o índice único do banco recusa o segundo).
/// </summary>
public static class DomainRegistrationPolicy
{
    private static readonly string[] ReservedSuffixes = ["localhost", "local", "internal", "arpa", "invalid", "onion"];

    // Letras cirílicas e gregas visualmente idênticas a letras latinas (lista curta, de alto risco; não pretende ser o UTS #39 completo).
    private static readonly HashSet<char> Lookalikes =
    [
        'а', 'в', 'е', 'ё', 'з', 'и', 'й', 'к', 'м', 'н', 'о', 'р', 'с', 'т', 'у', 'х', 'ь', 'ѕ', 'і', 'ј', 'ӏ', 'ү', 'ԁ', 'ԛ', 'ԝ', 'ɡ',
        'α', 'β', 'γ', 'ε', 'ι', 'κ', 'ν', 'ο', 'ρ', 'τ', 'υ', 'χ',
    ];

    public static DomainValidation Validate(string? raw, IReadOnlyCollection<string>? extraBlockedSuffixes = null)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains(':', StringComparison.Ordinal))
        {
            return DomainValidation.Rejected("formato");
        }

        var normalized = HostNormalizer.Normalize(raw);
        if (!normalized.IsValid)
        {
            return DomainValidation.Rejected("formato");
        }

        var host = normalized.Host;
        var labels = host.Split('.');
        if (labels.Length < 2)
        {
            return DomainValidation.Rejected("rotulo-unico");
        }

        if (LooksLikeIp(labels))
        {
            return DomainValidation.Rejected("ip");
        }

        if (IsBlocked(host, ReservedSuffixes) || (extraBlockedSuffixes is { Count: > 0 } && IsBlocked(host, extraBlockedSuffixes)))
        {
            return DomainValidation.Rejected("reservado");
        }

        foreach (var label in labels)
        {
            if (!label.StartsWith("xn--", StringComparison.Ordinal))
            {
                continue;
            }

            var decoded = Punycode.Decode(label[4..]);
            if (decoded is null)
            {
                return DomainValidation.Rejected("formato");
            }

            var reason = CheckScripts(decoded);
            if (reason is not null)
            {
                return DomainValidation.Rejected(reason);
            }
        }

        return DomainValidation.Ok(host);
    }

    private static bool IsBlocked(string host, IEnumerable<string> suffixes)
    {
        foreach (var raw in suffixes)
        {
            var suffix = raw.Trim().Trim('.').ToLowerInvariant();
            if (suffix.Length > 0 && (host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    // IP disfarçado: todo rótulo é decimal ou 0x..., ou o último rótulo (TLD) é só dígitos (TLD nunca é numérico).
    private static bool LooksLikeIp(string[] labels)
    {
        static bool Numeric(string l) => l.Length > 0 && l.All(char.IsAsciiDigit);
        static bool Hex(string l) => l.Length > 2 && l.StartsWith("0x", StringComparison.Ordinal) && l[2..].All(char.IsAsciiHexDigit);
        return Numeric(labels[^1]) || Hex(labels[^1]) || labels.All(l => Numeric(l) || Hex(l));
    }

    private enum Script
    {
        None,
        Latin,
        Cyrillic,
        Greek,
        Other,
    }

    private static Script Of(char c) => c switch
    {
        >= 'a' and <= 'z' => Script.Latin,
        >= 'A' and <= 'Z' => Script.Latin,
        >= 'À' and <= 'ɏ' => Script.Latin,
        >= 'Ḁ' and <= 'ỿ' => Script.Latin,
        >= 'Ͱ' and <= 'Ͽ' => Script.Greek,
        >= 'ἀ' and <= '῿' => Script.Greek,
        >= 'Ѐ' and <= 'ԯ' => Script.Cyrillic,
        _ when char.IsLetter(c) => Script.Other,
        _ => Script.None,
    };

    private static string? CheckScripts(string label)
    {
        var scripts = new HashSet<Script>();
        var letters = 0;
        var lookalikes = 0;
        foreach (var c in label)
        {
            var script = Of(c);
            if (script == Script.None)
            {
                continue;
            }

            scripts.Add(script);
            letters++;
            if (Lookalikes.Contains(c))
            {
                lookalikes++;
            }
        }

        if (scripts.Count > 1)
        {
            return "escrita-mista";
        }

        return scripts.Count == 1 && scripts.First() is Script.Cyrillic or Script.Greek && letters > 0 && lookalikes == letters
            ? "confundivel"
            : null;
    }
}
