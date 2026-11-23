using System.ComponentModel.DataAnnotations;

namespace Catalog.Application.Auth;

/// <summary>Configuração de autenticação e sessão (seção <c>Auth</c>). Valores iniciais do ADR-0003; segredos só por ambiente.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Chave HMAC do <c>identifier_hash</c> (base64, mínimo 32 bytes). Por ambiente, em secret; nunca no git.</summary>
    public string IdentifierHmacKey { get; set; } = string.Empty;

    /// <summary>Iterações PBKDF2-HMAC-SHA512 (OWASP: 220.000). Hash com menos iterações é regravado no login.</summary>
    [Range(100_000, 5_000_000)]
    public int PasswordIterations { get; set; } = 220_000;

    public LockoutOptions Lockout { get; set; } = new();

    public LoginOptions Login { get; set; } = new();

    public SessionOptions Session { get; set; } = new();

    public sealed class LockoutOptions
    {
        /// <summary>Falhas dentro da janela que bloqueiam (5).</summary>
        [Range(1, 100)]
        public int MaxFailures { get; set; } = 5;

        /// <summary>Janela de contagem de falhas (15 min).</summary>
        public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(15);

        /// <summary>Duração do bloqueio (15 min).</summary>
        public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(15);
    }

    public sealed class LoginOptions
    {
        /// <summary>Tentativas de login por origem (IP) por minuto; a seguinte recebe 429 (10).</summary>
        [Range(1, 10_000)]
        public int PerOriginPerMinute { get; set; } = 10;
    }

    public sealed class SessionOptions
    {
        /// <summary>Ociosidade do usuário de tenant (2 h, deslizante).</summary>
        public TimeSpan UserIdle { get; set; } = TimeSpan.FromHours(2);

        /// <summary>Limite absoluto do usuário de tenant (12 h), contado do <c>auth_start_utc</c> imutável.</summary>
        public TimeSpan UserAbsolute { get; set; } = TimeSpan.FromHours(12);

        /// <summary>Ociosidade do <c>PlatformOperator</c> (15 min).</summary>
        public TimeSpan OperatorIdle { get; set; } = TimeSpan.FromMinutes(15);

        /// <summary>Limite absoluto do operador (4 h).</summary>
        public TimeSpan OperatorAbsolute { get; set; } = TimeSpan.FromHours(4);

        /// <summary>Intervalo do validador de SecurityStamp (1 min; ADR B3).</summary>
        public TimeSpan ValidationInterval { get; set; } = TimeSpan.FromMinutes(1);

        /// <summary>Validade do cookie intermediário do 2º fator (5 min).</summary>
        public TimeSpan TwoFactorCookie { get; set; } = TimeSpan.FromMinutes(5);
    }

    /// <summary>Regras de consistência; devolve a mensagem do primeiro problema ou nulo.</summary>
    public string? Check()
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(IdentifierHmacKey);
        }
        catch (FormatException)
        {
            return "Auth:IdentifierHmacKey deve ser base64.";
        }

        if (key.Length < 32)
        {
            return "Auth:IdentifierHmacKey deve ter ao menos 32 bytes.";
        }

        var s = Session;
        if (s.UserIdle <= TimeSpan.Zero || s.OperatorIdle <= TimeSpan.Zero || s.ValidationInterval <= TimeSpan.Zero || s.TwoFactorCookie <= TimeSpan.Zero)
        {
            return "Auth:Session: prazos devem ser positivos.";
        }

        if (s.UserAbsolute < s.UserIdle || s.OperatorAbsolute < s.OperatorIdle)
        {
            return "Auth:Session: o limite absoluto não pode ser menor que a ociosidade.";
        }

        if (Lockout.Window <= TimeSpan.Zero || Lockout.Duration <= TimeSpan.Zero)
        {
            return "Auth:Lockout: janela e duração devem ser positivas.";
        }

        return null;
    }
}
