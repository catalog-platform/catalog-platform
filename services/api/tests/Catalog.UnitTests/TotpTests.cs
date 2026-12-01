using Catalog.Api.Observability;
using Catalog.Application.Auth;
using Catalog.Domain.Authentication;
using Microsoft.Extensions.Time.Testing;

namespace Catalog.UnitTests;

/// <summary>S5a (unidade): TOTP (RFC 6238), base32 (RFC 4648), códigos de recuperação, limitadores e redação de segredos novos.</summary>
public class TotpTests
{
    private static readonly byte[] Rfc6238Secret = System.Text.Encoding.ASCII.GetBytes("12345678901234567890"); // vetor público do RFC 6238

    [Theory]
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void Vetores_do_RFC_6238_SHA1_com_8_digitos_e_os_6_digitos_sao_o_sufixo(long seconds, string expected8)
    {
        var step = seconds / Totp.PeriodSeconds;

        Assert.Equal(expected8, Totp.Compute(Rfc6238Secret, step, digits: 8));
        Assert.Equal(expected8[2..], Totp.Compute(Rfc6238Secret, step)); // 6 dígitos = módulo 10^6 do mesmo valor
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Base32_segue_os_vetores_do_RFC_4648_sem_preenchimento(string text, string encoded)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(text);

        Assert.Equal(encoded, Base32.Encode(bytes));
        if (encoded.Length > 0)
        {
            Assert.True(Base32.TryDecode(encoded.ToLowerInvariant(), out var decoded));
            Assert.Equal(bytes, decoded);
        }
    }

    [Theory]
    [InlineData("MZXW6=")]
    [InlineData("MZ XW")]
    [InlineData("0189")]
    [InlineData("")]
    public void Base32_recusa_caractere_fora_do_alfabeto(string text) => Assert.False(Base32.TryDecode(text, out _));

    [Fact]
    public void Verify_aceita_o_passo_atual_e_a_tolerancia_e_recusa_alem_dela()
    {
        var now = new DateTimeOffset(2026, 11, 20, 12, 0, 10, TimeSpan.Zero);
        var step = Totp.StepOf(now);

        Assert.Equal(step, Totp.Verify(Rfc6238Secret, Totp.Compute(Rfc6238Secret, step), now, null));
        Assert.Equal(step - 1, Totp.Verify(Rfc6238Secret, Totp.Compute(Rfc6238Secret, step - 1), now, null));
        Assert.Equal(step + 1, Totp.Verify(Rfc6238Secret, Totp.Compute(Rfc6238Secret, step + 1), now, null));
        Assert.Null(Totp.Verify(Rfc6238Secret, Totp.Compute(Rfc6238Secret, step + 2), now, null));
        Assert.Null(Totp.Verify(Rfc6238Secret, Totp.Compute(Rfc6238Secret, step - 2), now, null));
        Assert.Equal(step, Totp.Verify(Rfc6238Secret, Totp.Compute(Rfc6238Secret, step), now, null, tolerance: 0)); // tolerância 0 ainda aceita o atual
        Assert.Null(Totp.Verify(Rfc6238Secret, Totp.Compute(Rfc6238Secret, step - 1), now, null, tolerance: 0));
    }

    [Fact]
    public void Anti_reuso_so_vale_passo_MAIOR_que_o_ultimo_aceito()
    {
        var now = new DateTimeOffset(2026, 11, 20, 12, 0, 10, TimeSpan.Zero);
        var step = Totp.StepOf(now);
        var code = Totp.Compute(Rfc6238Secret, step);

        Assert.Null(Totp.Verify(Rfc6238Secret, code, now, lastAcceptedStep: step));         // o mesmo código no mesmo passo
        Assert.Null(Totp.Verify(Rfc6238Secret, code, now, lastAcceptedStep: step + 1));     // passo anterior ao último aceito
        Assert.Equal(step, Totp.Verify(Rfc6238Secret, code, now, lastAcceptedStep: step - 1));
        Assert.Equal(step + 1, Totp.Verify(Rfc6238Secret, Totp.Compute(Rfc6238Secret, step + 1), now, lastAcceptedStep: step));
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("abcdef")]
    [InlineData("１２３４５６")] // dígitos de largura total
    [InlineData("12 34 5a")]
    [InlineData("")]
    [InlineData(null)]
    public void Codigo_malformado_nunca_e_aceito(string? input)
    {
        var now = new DateTimeOffset(2026, 11, 20, 12, 0, 10, TimeSpan.Zero);

        Assert.Null(Totp.Verify(Rfc6238Secret, input, now, null));
    }

    [Fact]
    public void Codigo_com_espaco_ou_hifen_de_agrupamento_e_aceito()
    {
        var now = new DateTimeOffset(2026, 11, 20, 12, 0, 10, TimeSpan.Zero);
        var code = Totp.Compute(Rfc6238Secret, Totp.StepOf(now));

        Assert.NotNull(Totp.Verify(Rfc6238Secret, code[..3] + " " + code[3..], now, null));
        Assert.NotNull(Totp.Verify(Rfc6238Secret, code[..3] + "-" + code[3..], now, null));
    }

    [Fact]
    public void Uri_otpauth_traz_emissor_conta_segredo_e_parametros_escapados()
    {
        var uri = Totp.ProvisioningUri("Catalog Plataforma", "maria+loja@example.test", Rfc6238Secret);

        Assert.Equal(
            "otpauth://totp/Catalog%20Plataforma:maria%2Bloja%40example.test?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Catalog%20Plataforma&algorithm=SHA1&digits=6&period=30",
            uri);
        Assert.Equal(20, Totp.NewSecret().Length);
        Assert.NotEqual(Totp.NewSecret(), Totp.NewSecret());
    }

    [Fact]
    public void Recovery_codes_tem_formato_fixo_sao_unicos_e_normalizam_de_forma_tolerante()
    {
        var codes = RecoveryCodes.Generate();

        Assert.Equal(10, codes.Count);
        Assert.Equal(10, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^[A-Z2-7]{5}-[A-Z2-7]{5}$", c));
        var first = codes[0];
        Assert.Equal(first.Replace("-", string.Empty, StringComparison.Ordinal), RecoveryCodes.Normalize(first));
        Assert.Equal(RecoveryCodes.Normalize(first), RecoveryCodes.Normalize(first.ToLowerInvariant()));
        Assert.Equal(RecoveryCodes.Normalize(first), RecoveryCodes.Normalize(first.Replace("-", " ", StringComparison.Ordinal)));
        Assert.Null(RecoveryCodes.Normalize("ABCDE-1234")); // '1' não é base32
        Assert.Null(RecoveryCodes.Normalize("ABCDE-ABCD"));  // curto
        Assert.Null(RecoveryCodes.Normalize(new string('A', 50)));
        Assert.Null(RecoveryCodes.Normalize(null));
    }

    [Fact]
    public void Chaves_de_par_2fa_e_recuperacao_sao_derivadas_disjuntas_e_dependem_da_chave_do_ambiente()
    {
        var hasher = IdentifierHasher.FromBase64(AuthFakes.Hmac);
        var other = IdentifierHasher.FromBase64(Convert.ToBase64String(new byte[32].Select(_ => (byte)7).ToArray()));
        var user = Guid.NewGuid();

        var all = new[]
        {
            hasher.Hash("a@b.test"),
            hasher.HashPair("a@b.test", "1.2.3.4"),
            hasher.HashPair("a@b.test", "1.2.3.5"),
            hasher.HashPair("a@b.tes", "t1.2.3.4"), // fronteira entre os campos não é ambígua
            hasher.HashTwoFactor(user),
            hasher.HashRecoveryCode(user, "ABCDEFGHIJ"),
        };

        Assert.Equal(all.Length, all.Select(Convert.ToHexString).Distinct().Count());
        Assert.All(all, h => Assert.Equal(32, h.Length));
        Assert.NotEqual(hasher.HashPair("a@b.test", "1.2.3.4"), other.HashPair("a@b.test", "1.2.3.4"));
        Assert.NotEqual(hasher.HashRecoveryCode(user, "ABCDEFGHIJ"), other.HashRecoveryCode(user, "ABCDEFGHIJ"));
        Assert.Equal(hasher.HashPair("a@b.test", "1.2.3.4"), hasher.HashPair("a@b.test", "1.2.3.4"));
    }

    [Fact]
    public void Balde_de_auditoria_do_login_nao_divide_o_teto_de_chaves_com_o_das_tentativas()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
        var limiter = new LoginRateLimiter(time, perOriginPerMinute: 10);

        // Encher o balde de AUDITORIA (flood de origens diferentes) não pode negar login a uma origem legítima.
        for (var i = 0; i < 100_000; i++)
        {
            Assert.True(limiter.TryAcquireAudit("flood-" + i));
        }

        Assert.False(limiter.TryAcquireAudit("outra-origem")); // cheio: falha fechada (só a trilha deixa de ser gravada)
        Assert.True(limiter.TryAcquire("origem-legitima", out _));
        Assert.Equal(1, limiter.LoginBucket.KeyCount);
        Assert.Equal(100_000, limiter.AuditBucket.KeyCount);
    }

    [Fact]
    public async Task Semaforo_do_PBKDF2_recusa_sem_vaga_em_tempo_e_devolve_a_vaga_ao_liberar()
    {
        using var gate = new PasswordHashGate(new AuthOptions.HashingOptions { MaxConcurrency = 2, QueueTimeout = TimeSpan.FromMilliseconds(50) });

        var one = await gate.TryEnterAsync(CancellationToken.None);
        var two = await gate.TryEnterAsync(CancellationToken.None);
        Assert.NotNull(one);
        Assert.NotNull(two);
        Assert.Equal(0, gate.Available);
        Assert.Null(await gate.TryEnterAsync(CancellationToken.None)); // excedente: recusa (fail-closed), não espera para sempre

        one.Dispose();
        one.Dispose(); // liberar duas vezes não cria vaga fantasma
        Assert.Equal(1, gate.Available);
        using var three = await gate.TryEnterAsync(CancellationToken.None);
        Assert.NotNull(three);
        two.Dispose();
        Assert.Equal(1, gate.Available);
    }

    [Fact]
    public void Redacao_cobre_segredos_novos_por_nome_e_em_texto_livre()
    {
        Assert.True(Redactor.IsSensitiveName("RecoveryCodes"));
        Assert.True(Redactor.IsSensitiveName("otpAuthUri"));
        Assert.True(Redactor.IsSensitiveName("resetLink"));
        Assert.True(Redactor.IsSensitiveName("totp_secret"));
        Assert.True(Redactor.IsSensitiveName("protectedKey"));

        var scrubbed = Redactor.Scrub("uri otpauth://totp/Catalog:a@b.test?secret=JBSWY3DPEHPK3PXP&issuer=Catalog e https://admin.exemplo/redefinir-senha#uid=abc&token=SEGREDO123");
        Assert.DoesNotContain("JBSWY3DPEHPK3PXP", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("SEGREDO123", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("a@b.test", scrubbed, StringComparison.Ordinal);
    }
}
