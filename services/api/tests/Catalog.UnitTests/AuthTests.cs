using System.Security.Claims;
using Catalog.Api.Http;
using Catalog.Api.Observability;
using Catalog.Application.Auth;
using Catalog.Application.Email;
using Catalog.Application.Errors;
using Catalog.Domain.Authentication;
using Catalog.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Catalog.UnitTests;

internal static class AuthFakes
{
    public static readonly string Hmac = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 1)).ToArray());

    public static AuthOptions Options(int iterations = 220_000) => new()
    {
        IdentifierHmacKey = Hmac,
        PasswordIterations = iterations,
        Reset = { BaseUrl = "https://admin.plataforma.test" },
    };

    /// <summary>Hasher que conta as verificações e delega ao hasher real (220.000 iterações, NFKC).</summary>
    public sealed class SpyHasher(IPasswordHasher<AppUser> inner) : IPasswordHasher<AppUser>
    {
        public int Verifications { get; private set; }

        public string HashPassword(AppUser user, string password) => inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            Verifications++;
            return inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    public sealed class MemoryLockouts(TimeProvider time) : ILockoutStore
    {
        public Dictionary<string, LockoutState> Rows { get; } = [];

        /// <summary>Chamadas de registro de falha (cada chamada registra TODAS as chaves da tentativa).</summary>
        public int Registered { get; private set; }

        public Task<IReadOnlyList<LockoutState?>> GetAsync(IReadOnlyList<byte[]> keys, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LockoutState?>>([.. keys.Select(k => Rows.TryGetValue(Convert.ToHexString(k), out var state) ? state : null)]);

        public Task<IReadOnlyList<FailureResult>> RegisterFailureAsync(IReadOnlyList<(byte[] Key, LockoutRule Rule, bool SkipWhenOtherBlocked)> entries, CancellationToken cancellationToken)
        {
            Registered++;
            var now = time.GetUtcNow();
            var before = entries.Select(e => Rows.TryGetValue(Convert.ToHexString(e.Key), out var state) ? state : null).ToArray();
            var results = new List<FailureResult>();
            for (var i = 0; i < entries.Count; i++)
            {
                var hex = Convert.ToHexString(entries[i].Key);
                var otherBlocked = Enumerable.Range(0, entries.Count).Any(j => j != i && LockoutPolicy.IsLocked(before[j], now));
                var next = entries[i].SkipWhenOtherBlocked && otherBlocked
                    ? before[i] ?? new LockoutState(0, null, now)
                    : LockoutPolicy.RegisterFailure(before[i], now, entries[i].Rule);
                if (!(entries[i].SkipWhenOtherBlocked && otherBlocked))
                {
                    Rows[hex] = next;
                }

                results.Add(new FailureResult(before[i], next));
            }

            return Task.FromResult<IReadOnlyList<FailureResult>>(results);
        }

        public Task<AttemptResult> AttemptAsync(IReadOnlyList<(byte[] Key, LockoutRule Rule, bool SkipWhenOtherBlocked, bool ClearOnSuccess)> entries, bool credentialValid, CancellationToken cancellationToken)
        {
            Registered++;
            var now = time.GetUtcNow();
            var before = entries.Select(e => Rows.TryGetValue(Convert.ToHexString(e.Key), out var state) ? state : null).ToArray();
            var blocked = before.Any(state => LockoutPolicy.IsLocked(state, now));
            var accepted = credentialValid && !blocked;
            var results = new List<FailureResult>();
            for (var i = 0; i < entries.Count; i++)
            {
                var hex = Convert.ToHexString(entries[i].Key);
                if (accepted)
                {
                    if (entries[i].ClearOnSuccess)
                    {
                        Rows.Remove(hex);
                    }

                    results.Add(new FailureResult(before[i], before[i] ?? new LockoutState(0, null, now)));
                    continue;
                }

                var otherBlocked = Enumerable.Range(0, entries.Count).Any(j => j != i && LockoutPolicy.IsLocked(before[j], now));
                var skip = entries[i].SkipWhenOtherBlocked && otherBlocked;
                var next = skip ? before[i] ?? new LockoutState(0, null, now) : LockoutPolicy.RegisterFailure(before[i], now, entries[i].Rule);
                if (!skip)
                {
                    Rows[hex] = next;
                }

                results.Add(new FailureResult(before[i], next));
            }

            return Task.FromResult(new AttemptResult(results, blocked, accepted));
        }

        public Task ClearAsync(IReadOnlyList<byte[]> keys, CancellationToken cancellationToken)
        {
            foreach (var key in keys)
            {
                Rows.Remove(Convert.ToHexString(key));
            }

            return Task.CompletedTask;
        }
    }

    public sealed class MemoryQueue : IEmailEnqueuer
    {
        public List<EmailMessage> Messages { get; } = [];

        public bool TryEnqueue(EmailMessage message)
        {
            Messages.Add(message);
            return true;
        }
    }

    public sealed class MemoryEvents : IAuthEventWriter
    {
        public List<string> Kinds { get; } = [];

        public Task WriteAsync(string kind, Guid? userId, byte[]? identifierHash, string? ip, string? traceId, CancellationToken cancellationToken)
        {
            Kinds.Add(kind);
            return Task.CompletedTask;
        }
    }

    /// <summary>Armazém de usuários em memória: o suficiente do Identity para o LoginService (e-mail, senha, atualização).</summary>
    public sealed class MemoryStore : IUserStore<AppUser>, IUserEmailStore<AppUser>, IUserPasswordStore<AppUser>
    {
        public Dictionary<Guid, AppUser> Users { get; } = [];

        public void Dispose() => GC.SuppressFinalize(this);

        public Task<string> GetUserIdAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.Id.ToString());

        public Task<string?> GetUserNameAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.UserName);

        public Task SetUserNameAsync(AppUser user, string? userName, CancellationToken cancellationToken)
        {
            user.UserName = userName;
            return Task.CompletedTask;
        }

        public Task<string?> GetNormalizedUserNameAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedUserName);

        public Task SetNormalizedUserNameAsync(AppUser user, string? normalizedName, CancellationToken cancellationToken)
        {
            user.NormalizedUserName = normalizedName;
            return Task.CompletedTask;
        }

        public Task<IdentityResult> CreateAsync(AppUser user, CancellationToken cancellationToken)
        {
            Users[user.Id] = user;
            return Task.FromResult(IdentityResult.Success);
        }

        public Task<IdentityResult> UpdateAsync(AppUser user, CancellationToken cancellationToken)
        {
            Users[user.Id] = user;
            return Task.FromResult(IdentityResult.Success);
        }

        public Task<IdentityResult> DeleteAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);

        public Task<AppUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
            Task.FromResult(Users.GetValueOrDefault(Guid.Parse(userId)));

        public Task<AppUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
            Task.FromResult(Users.Values.FirstOrDefault(u => u.NormalizedUserName == normalizedUserName));

        public Task SetEmailAsync(AppUser user, string? email, CancellationToken cancellationToken)
        {
            user.Email = email;
            return Task.CompletedTask;
        }

        public Task<string?> GetEmailAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.Email);

        public Task<bool> GetEmailConfirmedAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.EmailConfirmed);

        public Task SetEmailConfirmedAsync(AppUser user, bool confirmed, CancellationToken cancellationToken)
        {
            user.EmailConfirmed = confirmed;
            return Task.CompletedTask;
        }

        public Task<AppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
            Task.FromResult(Users.Values.FirstOrDefault(u => u.NormalizedEmail == normalizedEmail));

        public Task<string?> GetNormalizedEmailAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedEmail);

        public Task SetNormalizedEmailAsync(AppUser user, string? normalizedEmail, CancellationToken cancellationToken)
        {
            user.NormalizedEmail = normalizedEmail;
            return Task.CompletedTask;
        }

        public Task SetPasswordHashAsync(AppUser user, string? passwordHash, CancellationToken cancellationToken)
        {
            user.PasswordHash = passwordHash;
            return Task.CompletedTask;
        }

        public Task<string?> GetPasswordHashAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.PasswordHash);

        public Task<bool> HasPasswordAsync(AppUser user, CancellationToken cancellationToken) => Task.FromResult(user.PasswordHash is not null);
    }
}

/// <summary>S3 (unidade): o caminho de verificação é o mesmo para existente e inexistente, a contagem não depende do usuário existir.</summary>
public sealed class LoginServiceTests
{
    private const string Senha = "Correct-Horse-Battery-9";

    private sealed class Rig
    {
        public Rig(int iterations = 220_000)
        {
            Options = AuthFakes.Options(iterations);
            Time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
            Store = new AuthFakes.MemoryStore();
            var identity = Microsoft.Extensions.Options.Options.Create(new IdentityOptions());
            Users = new UserManager<AppUser>(
                Store, identity, new NormalizingPasswordHasher(Microsoft.Extensions.Options.Options.Create(Options)), [], [],
                new EmailLookupNormalizer(), new IdentityErrorDescriber(), null!, NullLogger<UserManager<AppUser>>.Instance);
            Hasher = new AuthFakes.SpyHasher(new NormalizingPasswordHasher(Microsoft.Extensions.Options.Options.Create(Options)));
            Lockouts = new AuthFakes.MemoryLockouts(Time);
            Events = new AuthFakes.MemoryEvents();
            Mail = new AuthFakes.MemoryQueue();
            Gate = new PasswordHashGate(Options.Hashing);
            Service = new LoginService(
                Users, Hasher, new DummyCredential(Hasher), Lockouts, IdentifierHasher.FromBase64(Options.IdentifierHmacKey), Events, Gate,
                new SecurityNotifier(Mail, new AuthAbuseLimiter(Time, Options)), Microsoft.Extensions.Options.Options.Create(Options), Time);
        }

        public AuthOptions Options { get; }

        public FakeTimeProvider Time { get; }

        public AuthFakes.MemoryStore Store { get; }

        public UserManager<AppUser> Users { get; }

        public AuthFakes.SpyHasher Hasher { get; }

        public AuthFakes.MemoryLockouts Lockouts { get; }

        public AuthFakes.MemoryEvents Events { get; }

        public AuthFakes.MemoryQueue Mail { get; }

        public PasswordHashGate Gate { get; }

        public LoginService Service { get; }

        public AppUser AddUser(string email, bool confirmed = true, string status = AppUser.StatusActive, string? hash = null)
        {
            var normalized = EmailNormalizer.Normalize(email);
            var user = new AppUser { Id = Guid.NewGuid(), UserName = normalized, Email = normalized, NormalizedEmail = normalized, NormalizedUserName = normalized, EmailConfirmed = confirmed, Status = status };
            user.PasswordHash = hash ?? new NormalizingPasswordHasher(Microsoft.Extensions.Options.Options.Create(Options)).HashPassword(user, Senha);
            Store.Users[user.Id] = user;
            return user;
        }
    }

    [Fact]
    public async Task VerifyHashedPassword_e_chamado_exatamente_uma_vez_em_todos_os_caminhos()
    {
        var rig = new Rig();
        rig.AddUser("existe@example.test");
        rig.AddUser("naoconfirmado@example.test", confirmed: false);
        rig.AddUser("desativado@example.test", status: "disabled");

        var cases = new (string Email, string Senha)[]
        {
            ("existe@example.test", Senha),                 // sucesso
            ("existe@example.test", "Wrong-Password-123"),     // senha errada
            ("inexistente@example.test", Senha),            // usuário inexistente (caminho com hash fictício)
            ("naoconfirmado@example.test", Senha),          // e-mail não confirmado
            ("desativado@example.test", Senha),             // desativado
            ("", Senha),                                    // sem e-mail
        };

        foreach (var (email, password) in cases)
        {
            var before = rig.Hasher.Verifications;
            await rig.Service.VerifyAsync(email, password, "1.2.3.4", "trace", CancellationToken.None);
            Assert.Equal(before + 1, rig.Hasher.Verifications);
        }
    }

    [Fact]
    public async Task Toda_recusa_devolve_o_mesmo_erro_e_a_contagem_e_feita_tambem_para_email_inexistente()
    {
        var rig = new Rig();
        rig.AddUser("existe@example.test");
        rig.AddUser("naoconfirmado@example.test", confirmed: false);

        var wrong = await rig.Service.VerifyAsync("existe@example.test", "Wrong-Password-123", null, null, CancellationToken.None);
        var ghost = await rig.Service.VerifyAsync("fantasma@example.test", Senha, null, null, CancellationToken.None);
        var unconfirmed = await rig.Service.VerifyAsync("naoconfirmado@example.test", Senha, null, null, CancellationToken.None);

        foreach (var result in new[] { wrong, ghost, unconfirmed })
        {
            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCatalog.Get(ErrorCodes.AuthInvalidCredentials), result.Error);
        }

        Assert.Equal(3, rig.Lockouts.Registered); // inclusive o fantasma
        Assert.Equal(6, rig.Lockouts.Rows.Count); // identificador + par (identificador, origem) por tentativa
        Assert.All(rig.Events.Kinds, k => Assert.Equal(AuthEventKinds.LoginFailed, k));
    }

    [Fact]
    public async Task Cinco_falhas_bloqueiam_e_a_senha_certa_nao_entra_enquanto_bloqueado()
    {
        var rig = new Rig();
        rig.AddUser("existe@example.test");
        for (var i = 0; i < 5; i++)
        {
            await rig.Service.VerifyAsync("existe@example.test", "Wrong-Password-123", null, null, CancellationToken.None);
        }

        var locked = await rig.Service.VerifyAsync("existe@example.test", Senha, null, null, CancellationToken.None);

        Assert.False(locked.IsSuccess);
        Assert.Equal(ErrorCodes.AuthInvalidCredentials, locked.Error!.Code);
        Assert.Equal(6, rig.Lockouts.Registered);                   // mesma escrita em todo caminho de falha (T11)...
        Assert.Equal(new[] { 5, 5 }, rig.Lockouts.Rows.Values.Select(v => v.FailedCount).ToArray()); // o PAR bloqueado não soma nem estende, e tentativa de par bloqueado NÃO soma na conta
        Assert.Equal(AuthEventKinds.LoginBlocked, rig.Events.Kinds[^1]);
        Assert.Single(rig.Mail.Messages); // aviso ao titular no instante do bloqueio (um só)
        Assert.Equal(EmailKind.AccountLocked, rig.Mail.Messages[0].Kind);

        rig.Time.Advance(TimeSpan.FromMinutes(2)); // 1º degrau do backoff = 1 min
        Assert.True((await rig.Service.VerifyAsync("existe@example.test", Senha, null, null, CancellationToken.None)).IsSuccess);
        Assert.Equal(5, rig.Lockouts.Rows.Values.Single().FailedCount); // sucesso apaga o PAR e devolve a reserva da conta (sobra só o contador anterior, que decai pela janela)
    }

    [Fact]
    public async Task Hash_de_100000_iteracoes_pede_rehash_e_login_regrava_com_220000()
    {
        var rig = new Rig();
        var legacyHasher = new PasswordHasher<AppUser>(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { IterationCount = 100_000 }));
        var user = rig.AddUser("antigo@example.test", hash: legacyHasher.HashPassword(new AppUser(), Senha));
        var legacy = user.PasswordHash!;
        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, new NormalizingPasswordHasher(Microsoft.Extensions.Options.Options.Create(rig.Options)).VerifyHashedPassword(user, legacy, Senha));

        var result = await rig.Service.VerifyAsync("antigo@example.test", Senha, null, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotEqual(legacy, user.PasswordHash);
        Assert.Equal(220_000u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(Convert.FromBase64String(user.PasswordHash!).AsSpan(5, 4)));
        Assert.Equal(PasswordVerificationResult.Success, new NormalizingPasswordHasher(Microsoft.Extensions.Options.Options.Create(rig.Options)).VerifyHashedPassword(user, user.PasswordHash!, Senha));
    }

    [Fact]
    public void Hasher_aplica_NFKC_senha_em_largura_total_verifica_igual_a_ascii()
    {
        var hasher = new NormalizingPasswordHasher(Microsoft.Extensions.Options.Options.Create(AuthFakes.Options()));
        var user = new AppUser();
        var hash = hasher.HashPassword(user, "ｃｏｒｒｅｃｔ-ｈｏｒｓｅ-９"); // largura total

        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(user, hash, "correct-horse-9"));
    }
}

public sealed class AuthRulesTests
{
    public static TheoryData<string> InvalidTexts => new()
    {
        new string((char)0xFFFE, 1), new string((char)0xFFFF, 1), new string((char)0xFDD0, 1), "ab" + (char)0xFFFE + "cd",
        new string((char)0xD800, 1), "x" + (char)0xDC00 + "y", new string((char)0xD83D, 1), new string([(char)0xDBFF, (char)0xDBFF]),
    };

    [Theory]
    [MemberData(nameof(InvalidTexts))]
    public void Texto_com_nao_caractere_ou_surrogate_solto_nunca_lanca_e_a_senha_e_recusada(string text)
    {
        var normalizable = UnicodeSafe.TryNormalize(text, out _); // depende do ICU: U+FFFE lança aqui; o contrato é nunca propagar
        Assert.Equal((text + "@example.test").ToLowerInvariant(), EmailNormalizer.Normalize(text + "@Example.test")); // não lança; minúsculas estáveis
        _ = PasswordPolicy.Normalize(text);
        var errors = PasswordPolicy.Validate("valid-prefix-1234" + text, null);
        Assert.Equal(!normalizable, errors.Contains(PasswordPolicy.InvalidCharacters)); // recusa exatamente o que não normaliza
        var hasher = new NormalizingPasswordHasher(Options.Create(AuthFakes.Options()));
        var user = new AppUser();
        var hash = hasher.HashPassword(user, "Correct-Horse-Battery-9");
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(user, hash, text)); // mesma verificação, sem exceção
    }

    [Fact]
    public void U_FFFE_nao_normaliza_e_e_tratado_como_entrada_invalida()
    {
        var text = "a" + (char)0xFFFE;
        Assert.False(UnicodeSafe.TryNormalize(text, out _));
        Assert.Contains(PasswordPolicy.InvalidCharacters, PasswordPolicy.Validate("valid-prefix-1234" + text, null));
        Assert.Equal(text + "@x.test", EmailNormalizer.Normalize(text + "@X.test"));
    }

    [Fact]
    public void Normalizacao_NFKC_esta_disponivel_neste_processo()
    {
        Assert.True(PasswordPolicy.NormalizationAvailable());
        Assert.Equal("fi", "ﬁ".Normalize(System.Text.NormalizationForm.FormKC));
    }

    [Theory]
    [InlineData("curta12345", false)]                    // 10
    [InlineData("12345678901", false)]                   // 11
    [InlineData("a1b2c3d4e5f6", true)]                   // 12
    [InlineData("ｆｕｌｌｗｉｄｔｈ１２３４", true)]            // 12 em largura total, depois do NFKC
    [InlineData("password1234", false)]                  // comum
    [InlineData("PASSWORD1234", false)]                  // comum, outra caixa
    [InlineData("aaaaaaaaaaaaaaaa", false)]              // um só caractere
    [InlineData("frase longa só com letras e espaços", true)] // sem regra de composição
    public void Politica_de_senha(string password, bool accepted) =>
        Assert.Equal(accepted, PasswordPolicy.Validate(password, "pessoa@example.test").Count == 0);

    [Fact]
    public void Politica_limita_a_256_e_recusa_a_propria_identidade()
    {
        Assert.Empty(PasswordPolicy.Validate(new string('x', 128) + new string('y', 128), null));
        Assert.Contains(PasswordPolicy.TooLong, PasswordPolicy.Validate(new string('x', 120) + new string('y', 137), null));
        Assert.Contains(PasswordPolicy.ContainsIdentity, PasswordPolicy.Validate("pessoa@example.test", "pessoa@example.test"));
        Assert.Contains(PasswordPolicy.ContainsIdentity, PasswordPolicy.Validate("minha-PESSOA-secreta1", "pessoa@example.test"));
        Assert.Contains(PasswordPolicy.TooShort, PasswordPolicy.Validate(null, null));
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    private static LockoutState Fail(LockoutState? state, LockoutRule rule, DateTimeOffset at, int times)
    {
        for (var i = 0; i < times; i++)
        {
            state = LockoutPolicy.RegisterFailure(state, at, rule);
        }

        return state!;
    }

    [Fact]
    public void Lockout_cinco_falhas_na_janela_bloqueiam_e_janela_vencida_recomeca()
    {
        var rule = LockoutRule.ForPair(new AuthOptions.LockoutOptions());
        LockoutState? state = null;
        for (var i = 0; i < 4; i++)
        {
            state = LockoutPolicy.RegisterFailure(state, T0.AddSeconds(i), rule);
            Assert.False(LockoutPolicy.IsLocked(state, T0.AddSeconds(i)));
        }

        state = LockoutPolicy.RegisterFailure(state, T0.AddSeconds(4), rule);
        Assert.True(LockoutPolicy.IsLocked(state, T0.AddSeconds(4)));
        Assert.Equal(T0.AddSeconds(4) + TimeSpan.FromMinutes(1), state.LockedUntil); // 1º degrau do backoff
        Assert.Same(state, LockoutPolicy.RegisterFailure(state, T0.AddSeconds(30), rule)); // bloqueado: não estende
        Assert.False(LockoutPolicy.IsLocked(state, T0.AddSeconds(4) + TimeSpan.FromMinutes(1)));

        var expiredWindow = LockoutPolicy.RegisterFailure(new LockoutState(4, null, T0), T0.AddMinutes(15), rule);
        Assert.Equal(1, expiredWindow.FailedCount);
    }

    [Fact]
    public void Backoff_cresce_1_5_15_minutos_com_teto_e_volta_ao_primeiro_degrau_apos_periodo_calmo()
    {
        var rule = LockoutRule.ForPair(new AuthOptions.LockoutOptions());
        var now = T0;
        var durations = new List<TimeSpan>();
        LockoutState? state = null;
        for (var cycle = 0; cycle < 5; cycle++)
        {
            state = Fail(state, rule, now, 5);
            durations.Add(state.LockedUntil!.Value - now);
            now = state.LockedUntil.Value.AddSeconds(1); // o bloqueio acaba e a pessoa volta a errar
        }

        Assert.Equal(
            [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(15)],
            durations);
        Assert.Equal(3, state!.Level);

        // 1 h sem novo bloqueio: o degrau volta ao primeiro.
        var later = state.LockedUntil!.Value.AddHours(1).AddSeconds(1);
        var calm = Fail(state, rule, later, 5);
        Assert.Equal(TimeSpan.FromMinutes(1), calm.LockedUntil!.Value - later);
        Assert.Equal(1, calm.Level);
    }

    [Fact]
    public void Ao_fim_do_bloqueio_a_contagem_recomeca_e_cada_ciclo_exige_cinco_falhas_novas()
    {
        var rule = LockoutRule.ForPair(new AuthOptions.LockoutOptions());
        var locked = Fail(null, rule, T0, 5);
        var after = locked.LockedUntil!.Value.AddSeconds(1);

        var one = LockoutPolicy.RegisterFailure(locked, after, rule);

        Assert.Equal(1, one.FailedCount);
        Assert.False(LockoutPolicy.IsLocked(one, after));
        Assert.Equal(1, one.Level); // o degrau lembra: o próximo bloqueio será de 5 min
    }

    [Fact]
    public void Configuracao_exige_teto_da_conta_acima_da_soma_maxima_de_um_unico_IP()
    {
        var ok = AuthFakes.Options();
        Assert.Null(ok.Check()); // 20 > 5 x 3 degraus = 15
        var weak = AuthFakes.Options();
        weak.Lockout.MaxFailuresPerIdentifier = 15;
        Assert.Contains("MAIOR", weak.Check(), StringComparison.Ordinal);
        weak.Lockout.MaxFailuresPerIdentifier = 16;
        Assert.Null(weak.Check());
    }

    [Fact]
    public void Limite_por_identificador_e_maior_que_o_do_par_e_o_do_2o_fator_e_fixo_em_15_minutos()
    {
        var options = new AuthOptions.LockoutOptions();
        var pair = LockoutRule.ForPair(options);
        var identifier = LockoutRule.ForIdentifier(options);
        Assert.Equal(5, pair.MaxFailures);
        Assert.Equal(20, identifier.MaxFailures);
        Assert.True(LockoutPolicy.IsLocked(Fail(null, pair, T0, 5), T0));
        Assert.False(LockoutPolicy.IsLocked(Fail(null, identifier, T0, 19), T0)); // 4 IPs x 5 ainda não derrubam a conta...
        Assert.True(LockoutPolicy.IsLocked(Fail(null, identifier, T0, 20), T0));  // ...a 20ª falha de qualquer origem sim

        var twoFactor = LockoutRule.ForTwoFactor(new AuthOptions.TwoFactorOptions());
        var blocked = Fail(null, twoFactor, T0, 5);
        Assert.Equal(TimeSpan.FromMinutes(15), blocked.LockedUntil!.Value - T0);
        var again = Fail(blocked with { LockedUntil = T0.AddMinutes(15) }, twoFactor, T0.AddMinutes(16), 5);
        Assert.Equal(TimeSpan.FromMinutes(15), again.LockedUntil!.Value - T0.AddMinutes(16)); // sem degrau crescente: sempre 15 min
    }

    [Fact]
    public void Identificador_e_HMAC_dependente_da_chave_e_nao_e_hash_simples()
    {
        var one = IdentifierHasher.FromBase64(AuthFakes.Hmac);
        var other = IdentifierHasher.FromBase64(Convert.ToBase64String(new byte[32].Select(_ => (byte)9).ToArray()));

        var hash = one.Hash("pessoa@example.test");

        Assert.Equal(32, hash.Length);
        Assert.Equal(hash, one.Hash("pessoa@example.test"));
        Assert.NotEqual(hash, other.Hash("pessoa@example.test")); // outro ambiente, outro identificador
        Assert.NotEqual(hash, System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("pessoa@example.test")));
        Assert.Throws<ArgumentException>(() => new IdentifierHasher(new byte[16]));
    }

    [Fact]
    public void Normalizacao_de_email_e_unica()
    {
        Assert.Equal("pessoa@example.test", EmailNormalizer.Normalize("  Pessoa@Example.TEST "));
        Assert.Equal("pessoa@example.test", EmailNormalizer.Normalize("ｐｅｓｓｏａ@example.test"));
        Assert.True(EmailNormalizer.IsPlausible("a@b.co"));
        Assert.All(new[] { "", "a", "a@", "@b.co", "a@b", "a b@c.co", "a@@b.co" }, e => Assert.False(EmailNormalizer.IsPlausible(e)));
    }

    [Fact]
    public void Claims_imutaveis_sao_copiados_na_reemissao_do_ticket()
    {
        var start = SessionClaims.Timestamp(SessionClaims.AuthStartUtc, new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero));
        var mfa = SessionClaims.Timestamp(SessionClaims.MfaAtUtc, new DateTimeOffset(2026, 11, 20, 8, 5, 0, TimeSpan.Zero));
        var current = new ClaimsPrincipal(new ClaimsIdentity([start, mfa, new Claim(ClaimTypes.NameIdentifier, "x")], "test"));
        var replacement = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "x"), SessionClaims.Timestamp(SessionClaims.AuthStartUtc, DateTimeOffset.UnixEpoch.AddDays(1))], "test"));

        SessionClaims.CopyImmutable(current, replacement);

        Assert.Equal(new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), SessionClaims.ReadTimestamp(replacement, SessionClaims.AuthStartUtc));
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 8, 5, 0, TimeSpan.Zero), SessionClaims.ReadTimestamp(replacement, SessionClaims.MfaAtUtc));
        Assert.Single(replacement.FindAll(SessionClaims.AuthStartUtc)); // sem duplicata
        Assert.Null(SessionClaims.ReadTimestamp(new ClaimsPrincipal(new ClaimsIdentity()), SessionClaims.AuthStartUtc));
    }

    [Fact]
    public void Limites_absolutos_sao_12_horas_para_usuario_e_4_horas_para_operador()
    {
        var session = new AuthOptions.SessionOptions();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "x")], "t"));
        var op = new ClaimsPrincipal(new ClaimsIdentity([new Claim(SessionClaims.PlatformRole, "operator")], "t"));

        Assert.Equal(TimeSpan.FromHours(12), SessionClaims.AbsoluteLimit(user, session));
        Assert.Equal(TimeSpan.FromHours(4), SessionClaims.AbsoluteLimit(op, session));
        Assert.Equal(TimeSpan.FromHours(2), session.UserIdle);
        Assert.Equal(TimeSpan.FromMinutes(1), session.ValidationInterval);
        Assert.Equal(TimeSpan.FromMinutes(5), session.TwoFactorCookie);
        Assert.Equal(220_000, new AuthOptions().PasswordIterations);
    }

    [Fact]
    public void Chave_mestra_cifra_por_anel_e_outro_ambiente_nao_decifra()
    {
        string Key() => Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var master = Key();
        var one = new MasterKeyCipher(new DataProtectionSettings { Ring = "production", MasterKey = master });
        var sameRingOtherInstance = new MasterKeyCipher(new DataProtectionSettings { Ring = "production", MasterKey = master });
        var otherRing = new MasterKeyCipher(new DataProtectionSettings { Ring = "preview-1", MasterKey = master });
        var otherMaster = new MasterKeyCipher(new DataProtectionSettings { Ring = "production", MasterKey = Key() });

        var payload = one.Encrypt("<key id='1'/>");

        Assert.DoesNotContain("<key", payload, StringComparison.Ordinal); // o texto em claro não aparece na cifra
        Assert.Equal("<key id='1'/>", sameRingOtherInstance.Decrypt(payload)); // instâncias do mesmo ambiente
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => otherRing.Decrypt(payload));   // preview nunca lê o anel de produção
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => otherMaster.Decrypt(payload)); // outra chave-mestra
        Assert.NotNull(new DataProtectionSettings { Ring = "Prod!", MasterKey = master }.Check());
        Assert.NotNull(new DataProtectionSettings { Ring = "production", MasterKey = Convert.ToBase64String(new byte[8]) }.Check());
        Assert.Null(new DataProtectionSettings { Ring = "production", MasterKey = master }.Check());
    }

    [Fact]
    public void SecurityStampValidatorOptions_padrao_do_framework_e_30_minutos_e_a_API_configura_1()
    {
        // Resolve o "verificar" do ADR (a): o padrão do framework no .NET 10 é bem maior que o exigido (1 min).
        Assert.Equal(TimeSpan.FromMinutes(30), new SecurityStampValidatorOptions().ValidationInterval);
        Assert.Equal(TimeSpan.FromMinutes(1), new AuthOptions().Session.ValidationInterval);
    }

    [Fact]
    public void Configuracao_de_autenticacao_exige_chave_hmac_forte_e_prazos_coerentes()
    {
        Assert.Null(AuthFakes.Options().Check());
        Assert.NotNull(new AuthOptions().Check());                                                  // sem chave
        Assert.NotNull(new AuthOptions { IdentifierHmacKey = Convert.ToBase64String(new byte[8]) }.Check());
        var broken = AuthFakes.Options();
        broken.Session.UserAbsolute = TimeSpan.FromHours(1);
        Assert.NotNull(broken.Check());
    }
}

public sealed class OriginPolicyTests
{
    private const string Admin = "https://admin.plataforma.test";
    private const string Self = "https://api.plataforma.test";

    private static AllowedOrigins List(params string[] origins) =>
        new(Options.Create(new AllowedOriginsOptions { AllowedOrigins = origins }));

    [Theory]
    [InlineData(Admin, "same-site", true)]
    [InlineData(Admin, null, true)]
    [InlineData(Admin, "same-origin", true)]
    [InlineData(Admin, "cross-site", false)]       // divergentes: allowlist + cross-site
    [InlineData(Admin, "none", false)]
    [InlineData("null", "same-origin", false)]
    [InlineData("null", null, false)]
    [InlineData("", "same-origin", false)]
    [InlineData("https://evil.plataforma.test", "same-site", false)]   // subdomínio hostil
    [InlineData("https://evil.plataforma.test", null, false)]
    [InlineData("https://evil.example.test", "cross-site", false)]
    [InlineData(Self, "same-origin", true)]         // a própria origem da API
    [InlineData(Self, "same-site", false)]
    [InlineData("https://admin.plataforma.test:8443", "same-site", false)]
    [InlineData("https://ADMIN.plataforma.test", "same-site", false)]
    [InlineData("https://admin.plataforma.test/", "same-site", false)]
    [InlineData("https://admin.plataforma.test,https://evil.test", "same-site", false)]
    [InlineData(null, "same-origin", true)]
    [InlineData(null, "same-site", false)]
    [InlineData(null, "cross-site", false)]
    [InlineData(null, null, false)]
    public void Decisao_da_camada_2(string? origin, string? fetchSite, bool expected) =>
        Assert.Equal(expected, OriginPolicy.IsAllowed(origin, fetchSite, List(Admin), Self));

    [Fact]
    public void Lista_vazia_nega_toda_origem_cruzada()
    {
        Assert.False(OriginPolicy.IsAllowed(Admin, "same-site", List(), Self));
        Assert.True(OriginPolicy.IsAllowed(null, "same-origin", List(), Self));
    }

    [Theory]
    [InlineData("*", false)]
    [InlineData("https://*.plataforma.test", false)]
    [InlineData("", false)]
    [InlineData("null", false)]
    [InlineData("https://admin.plataforma.test/", false)]
    [InlineData("https://admin.plataforma.test/x", false)]
    [InlineData("https://ADMIN.plataforma.test", false)]
    [InlineData("ftp://admin.plataforma.test", false)]
    [InlineData("https://user@admin.plataforma.test", false)]
    [InlineData("https://admin.plataforma.test", true)]
    [InlineData("https://admin.plataforma.test:8443", true)]
    [InlineData("http://localhost:3000", false)] // em produção só https
    public void Allowlist_aceita_so_origens_exatas_https_em_producao(string origin, bool valid) =>
        Assert.Equal(valid, new AllowedOriginsOptions { AllowedOrigins = [origin] }.Check(requireHttps: true) is null);

    [Fact]
    public void Allowlist_aceita_http_local_fora_de_producao_e_lista_vazia()
    {
        Assert.Null(new AllowedOriginsOptions { AllowedOrigins = ["http://localhost:3000"] }.Check(requireHttps: false));
        Assert.Null(new AllowedOriginsOptions().Check(requireHttps: true));
    }
}

public sealed class AuthRedactionTests
{
    [Fact]
    public void Redacao_cobre_senha_token_cookie_e_identificador()
    {
        foreach (var name in new[] { "password", "newPassword", "currentPassword", "passwordHash", "securityStamp", "csrfToken", "requestToken", "X-XSRF-TOKEN", "identifier", "identifierHash", "masterKey", "hmacKey", "ticket" })
        {
            Assert.True(Redactor.IsSensitiveName(name), name);
        }

        var scrubbed = Redactor.Scrub("Set-Cookie: __Host-cat.sid=CfDJ8ABC123_xyz; path=/; secure; httponly e __Host-cat.2fa=ZZZ999; X-XSRF-TOKEN: tok-123");
        Assert.DoesNotContain("CfDJ8ABC123", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("ZZZ999", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("tok-123", scrubbed, StringComparison.Ordinal);
        Assert.Contains("secure", scrubbed, StringComparison.Ordinal);
    }
}
