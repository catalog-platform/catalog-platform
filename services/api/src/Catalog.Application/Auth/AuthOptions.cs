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

    public TwoFactorOptions TwoFactor { get; set; } = new();

    public ResetOptions Reset { get; set; } = new();

    public HashingOptions Hashing { get; set; } = new();

    public ReauthOptions Reauth { get; set; } = new();

    public EmailOptions Email { get; set; } = new();

    public PlatformOptions Platform { get; set; } = new();

    public MutationOptions Mutations { get; set; } = new();

    public LoginOptions Login { get; set; } = new();

    public SessionOptions Session { get; set; } = new();

    /// <summary>
    /// Lockout de senha (S5a). Duas contagens em <c>auth_lockout</c>: por PAR (identificador + IP) com <see cref="MaxFailures"/> falhas, e por
    /// IDENTIFICADOR (todas as origens) com <see cref="MaxFailuresPerIdentifier"/>. O bloqueio cresce em degraus (<see cref="Backoff"/>).
    /// </summary>
    public sealed class LockoutOptions
    {
        /// <summary>Falhas dentro da janela, do MESMO IP contra a mesma conta, que bloqueiam o par (5).</summary>
        [Range(1, 100)]
        public int MaxFailures { get; set; } = 5;

        /// <summary>
        /// Falhas dentro da janela, de QUALQUER origem, que bloqueiam a conta inteira (20). Teto do brute force distribuído: um atacante
        /// com N IPs tem no máximo este número de tentativas por bloqueio; para derrubar a conta de outra pessoa precisa de
        /// <c>ceil(MaxFailuresPerIdentifier / MaxFailures)</c> IPs distintos.
        /// </summary>
        [Range(1, 1000)]
        public int MaxFailuresPerIdentifier { get; set; } = 20;

        /// <summary>Janela de contagem de falhas (15 min).</summary>
        public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(15);

        /// <summary>Degraus do bloqueio crescente: 1º bloqueio, 2º, 3º em diante (o último é o teto).</summary>
        public TimeSpan[] Backoff { get; set; } = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

        /// <summary>Sem nenhum bloqueio novo por este tempo após o fim do último bloqueio, o degrau volta ao primeiro (1 h).</summary>
        public TimeSpan BackoffReset { get; set; } = TimeSpan.FromHours(1);
    }

    /// <summary>Segundo fator (S5a): lockout PRÓPRIO por usuário, independente do de senha (5 erros bloqueiam 15 min).</summary>
    public sealed class TwoFactorOptions
    {
        [Range(1, 100)]
        public int MaxFailures { get; set; } = 5;

        public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(15);

        public TimeSpan LockDuration { get; set; } = TimeSpan.FromMinutes(15);

        /// <summary>Tentativas de 2º fator por origem por minuto (429 acima).</summary>
        [Range(1, 10_000)]
        public int PerOriginPerMinute { get; set; } = 10;

        /// <summary>Passos de 30 s aceitos antes e depois do atual (relógio do aparelho).</summary>
        [Range(0, 3)]
        public int Tolerance { get; set; } = 1;

        /// <summary>Nome do emissor mostrado no aplicativo autenticador.</summary>
        public string Issuer { get; set; } = "Catalog";
    }

    /// <summary>Redefinição de senha. A URL base vem SEMPRE daqui, nunca de <c>Host</c>/<c>X-Forwarded-Host</c>.</summary>
    public sealed class ResetOptions
    {
        /// <summary>Origem do SPA que recebe o link (ex.: <c>https://admin.plataforma.exemplo</c>). Obrigatória com banco configurado.</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Validade do token (30 min; o padrão do framework seria 1 dia).</summary>
        public TimeSpan TokenLifespan { get; set; } = TimeSpan.FromMinutes(30);

        [Range(1, 1000)]
        public int RequestsPerIpPerHour { get; set; } = 5;

        [Range(1, 1000)]
        public int RequestsPerIdentifierPerHour { get; set; } = 3;

        [Range(1, 1000)]
        public int ConfirmPerIpPerHour { get; set; } = 10;
    }

    /// <summary>Semáforo global do PBKDF2: limita as verificações/hashes de senha simultâneos por instância (risco de CPU, ADR S3 item 21c).</summary>
    public sealed class HashingOptions
    {
        [Range(1, 1024)]
        public int MaxConcurrency { get; set; } = Math.Max(2, Environment.ProcessorCount);

        /// <summary>Quanto esperar por uma vaga antes de recusar com 503 (fail-closed).</summary>
        public TimeSpan QueueTimeout { get; set; } = TimeSpan.FromSeconds(2);
    }

    /// <summary>Reautenticação por senha para ação sensível (ADR a: recente, até 5 min).</summary>
    public sealed class ReauthOptions
    {
        public TimeSpan Validity { get; set; } = TimeSpan.FromMinutes(5);
    }

    /// <summary>Operador de plataforma (S5b): ação de plataforma exige o 2º fator RECENTE (claim <c>mfa_at_utc</c>).</summary>
    public sealed class PlatformOptions
    {
        public TimeSpan MfaRecent { get; set; } = TimeSpan.FromMinutes(10);

        /// <summary>Sufixos que o cadastro de domínio recusa além dos reservados (ex.: o domínio da plataforma, <c>admin.</c> e <c>api.</c>; S5c).</summary>
        public string[] BlockedDomainSuffixes { get; set; } = [];

        /// <summary>Depois que o owner REVOGA uma emergência do operador, nova emergência no MESMO tenant só após este prazo (padrão 60 min).</summary>
        public TimeSpan EmergencyCooldown { get; set; } = TimeSpan.FromMinutes(60);

        /// <summary>Emergências por operador nas últimas 24 h (padrão 3).</summary>
        [Range(1, 100)]
        public int EmergencyPerOperatorPerDay { get; set; } = 3;

        /// <summary>Emergências contra o mesmo tenant nas últimas 24 h, somados todos os operadores (padrão 5).</summary>
        [Range(1, 100)]
        public int EmergencyPerTenantPerDay { get; set; } = 5;
    }

    /// <summary>Limite por USUÁRIO das mutações administrativas (papel, remoção, grants): excedente = 429 <c>RATE_LIMITED</c> com <c>Retry-After</c>.</summary>
    public sealed class MutationOptions
    {
        [Range(1, 10_000)]
        public int PerUserPerMinute { get; set; } = 60;
    }

    public sealed class EmailOptions
    {
        /// <summary>No máximo um aviso de bloqueio por identificador por hora (o aviso não vira canal de spam contra o titular).</summary>
        [Range(1, 100)]
        public int LockNoticesPerIdentifierPerHour { get; set; } = 1;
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

    /// <summary>
    /// Quantos grupos de <c>MaxFailures</c> falhas UM só IP consegue completar dentro de <c>Window</c> esperando cada bloqueio acabar
    /// (degraus 1, 5, 15, 15... min, duração EXATA: um novo grupo começa assim que o bloqueio acaba). Com a janela padrão de 15 min são 3 (5+5+5 = 15 &lt; 20); com 1 h seriam 6 (30). A soma que um IP
    /// consegue colocar na conta tem de ficar abaixo do teto da conta (achado A1/P22).
    /// </summary>
    public static int GroupsOneOriginCanFinish(LockoutOptions lockout)
    {
        ArgumentNullException.ThrowIfNull(lockout);
        if (lockout.Backoff.Length == 0 || lockout.Window <= TimeSpan.Zero)
        {
            return 1;
        }

        var groups = 0;
        var elapsed = TimeSpan.Zero;
        while (elapsed < lockout.Window && groups < 1000)
        {
            groups++;
            elapsed += lockout.Backoff[Math.Min(groups - 1, lockout.Backoff.Length - 1)];
        }

        return groups;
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

        if (Lockout.Window <= TimeSpan.Zero || Lockout.BackoffReset <= TimeSpan.Zero || Lockout.Backoff.Length == 0 || Array.Exists(Lockout.Backoff, d => d <= TimeSpan.Zero))
        {
            return "Auth:Lockout: janela, degraus e reinício do backoff devem ser positivos (ao menos um degrau).";
        }

        // Um único IP soma no identificador até MaxFailures por degrau do backoff dentro da janela (5 + 5 + 5 = 15 com os padrões): o teto da conta
        // precisa ficar ACIMA disso, senão um só IP derrubaria a conta inteira (achado A1 da re-revisão).
        var groups = GroupsOneOriginCanFinish(Lockout);
        if (Lockout.MaxFailuresPerIdentifier <= Lockout.MaxFailures * groups)
        {
            return $"Auth:Lockout: o limite por identificador ({Lockout.MaxFailuresPerIdentifier}) deve ser MAIOR que MaxFailures x grupos que UM IP completa na janela ({Lockout.MaxFailures} x {groups}); senão um só IP bloqueia a conta.";
        }

        if (Platform.MfaRecent <= TimeSpan.Zero || Platform.MfaRecent > TimeSpan.FromMinutes(10))
        {
            return "Auth:Platform:MfaRecent deve ficar entre 0 e 10 minutos (ADR b).";
        }

        if (Platform.EmergencyCooldown < TimeSpan.FromMinutes(1) || Platform.EmergencyCooldown > TimeSpan.FromHours(24)
            || Platform.EmergencyPerOperatorPerDay is < 1 or > 100 || Platform.EmergencyPerTenantPerDay is < 1 or > 100
            || Platform.EmergencyPerTenantPerDay < Platform.EmergencyPerOperatorPerDay)
        {
            return "Auth:Platform: cooldown de emergência entre 1 min e 24 h; tetos diários entre 1 e 100, com o do tenant >= o do operador.";
        }

        if (Platform.BlockedDomainSuffixes.Any(s => string.IsNullOrWhiteSpace(s) || s.Trim().Trim('.').Length < 3 || s.Contains('*', StringComparison.Ordinal) || s.Contains('/', StringComparison.Ordinal)))
        {
            return "Auth:Platform:BlockedDomainSuffixes: cada item deve ser um sufixo de domínio (ex.: plataforma.exemplo), sem curinga nem barra.";
        }

        if (TwoFactor.Window <= TimeSpan.Zero || TwoFactor.LockDuration <= TimeSpan.Zero || string.IsNullOrWhiteSpace(TwoFactor.Issuer))
        {
            return "Auth:TwoFactor: janela, bloqueio e emissor são obrigatórios.";
        }

        if (Reset.TokenLifespan <= TimeSpan.Zero || Reset.TokenLifespan > TimeSpan.FromHours(1))
        {
            return "Auth:Reset:TokenLifespan deve ficar entre 0 e 1 hora (ADR: 30 min).";
        }

        if (!Uri.TryCreate(Reset.BaseUrl, UriKind.Absolute, out var baseUrl)
            || baseUrl.Query.Length > 0 || baseUrl.Fragment.Length > 0 || baseUrl.UserInfo.Length > 0 || baseUrl.AbsolutePath != "/"
            || (baseUrl.Scheme != Uri.UriSchemeHttps && !(baseUrl.Scheme == Uri.UriSchemeHttp && baseUrl.IsLoopback)))
        {
            return "Auth:Reset:BaseUrl deve ser uma origem absoluta https (ex.: https://admin.exemplo), sem caminho, consulta nem credenciais.";
        }

        if (Hashing.QueueTimeout < TimeSpan.Zero || Reauth.Validity <= TimeSpan.Zero)
        {
            return "Auth: prazos de hashing e reautenticação inválidos.";
        }

        return null;
    }
}
