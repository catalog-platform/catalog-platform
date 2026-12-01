using System.Reflection;
using Catalog.Api.Http;
using Catalog.Application.Errors;

namespace Catalog.UnitTests;

public class ErrorCatalogTests
{
    // Tabela do ADR-0003 (f): código, HTTP, mensagem pública. Copiada literalmente; mudar um valor exige mudar o ADR.
    public static TheoryData<string, int, string> AdrTable => new()
    {
        { "AUTH_INVALID_CREDENTIALS", 401, "E-mail ou senha incorretos." },
        { "AUTH_SESSION_EXPIRED", 401, "Sua sessão expirou. Entre novamente." },
        { "AUTH_MFA_REQUIRED", 401, "Confirme o segundo fator para continuar." },
        { "AUTH_REAUTH_REQUIRED", 401, "Confirme sua senha para continuar." },
        { "AUTH_RATE_LIMITED", 429, "Muitas tentativas. Tente novamente em instantes." },
        { "RATE_LIMITED", 429, "Muitas solicitações. Tente novamente em instantes." },
        { "CSRF_INVALID", 403, "Não foi possível confirmar a origem da solicitação." },
        { "ORIGIN_NOT_ALLOWED", 403, "Origem não permitida." },
        { "HOST_INVALID", 400, "Endereço do site inválido." },
        { "SITE_NOT_FOUND", 404, "Site não encontrado." },
        { "TENANT_ACCESS_DENIED", 403, "Você não tem permissão para esta operação." },
        { "TENANT_NOT_FOUND", 404, "Não encontrado." },
        { "LAST_OWNER_REQUIRED", 422, "A loja precisa de ao menos um proprietário." },
        { "INVITATION_INVALID", 422, "Convite inválido ou expirado." },
        { "VALIDATION_FAILED", 400, "Confira os campos informados." },
        { "SERVICE_KEY_INVALID", 401, "Credencial de serviço inválida." },
        { "INTERNAL_ERROR", 500, "Não foi possível concluir. Tente novamente." },

        // Extras da S0 (limites da API), fora da tabela do ADR.
        { "PAYLOAD_TOO_LARGE", 413, "O conteúdo enviado é grande demais." },
        { "REQUEST_TIMEOUT", 408, "A solicitação demorou demais. Tente novamente." },

        // Extras da S5a (redefinição de senha e 2º fator).
        { "PASSWORD_RESET_INVALID", 422, "Link de redefinição inválido ou expirado. Peça um novo." },
        { "MFA_CODE_INVALID", 401, "Código inválido ou expirado." },
        { "MFA_STATE_INVALID", 422, "Operação indisponível para o estado atual do segundo fator." },

        // Extras da S5c (ciclo de vida do tenant e domínios).
        { "CONFLICT", 409, "Já existe um registro com esses dados." },
        { "STATE_INVALID", 409, "Esta operação não é possível no estado atual." },
        { "LIMIT_REACHED", 422, "Limite atingido. Conclua ou remova itens pendentes e tente novamente." },
        { "DOMAIN_VERIFICATION_FAILED", 422, "Não foi possível confirmar o domínio. Confira o código e o prazo." },

        // Extra da S2 (snapshot de resolução indisponível).
        { "SERVICE_UNAVAILABLE", 503, "Serviço temporariamente indisponível. Tente novamente." },
    };

    private static string[] ConstantCodes() =>
        typeof(ErrorCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToArray();

    [Theory]
    [MemberData(nameof(AdrTable))]
    public void Cada_codigo_do_ADR_tem_status_e_mensagem_publica_esperados(string code, int status, string message)
    {
        var error = ErrorCatalog.Get(code);

        Assert.Equal(code, error.Code);
        Assert.Equal(message, error.Message);
        Assert.Equal(status, ResultHttpMapper.StatusCodeFor(error.Kind));
        var problem = ResultHttpMapper.ToProblem(error, "trace-1");
        Assert.Equal(status, problem.Status);
        Assert.Equal(message, problem.Detail);
        Assert.Equal(code, problem.ErrorCode);
        Assert.Equal("trace-1", problem.TraceId);
    }

    [Fact]
    public void Todo_ErrorCode_declarado_esta_na_tabela_de_teste_e_vice_versa()
    {
        var declared = ConstantCodes().Order().ToArray();
        var tested = AdrTable.Select(row => (string)row[0]).Order().ToArray();

        Assert.Equal(tested, declared);
        Assert.Equal(declared.Length, declared.Distinct().Count());
    }

    [Fact]
    public void Catalogo_cobre_exatamente_os_codigos_declarados()
    {
        var inCatalog = ErrorCatalog.All.Select(e => e.Code).Order().ToArray();
        Assert.Equal(ConstantCodes().Order().ToArray(), inCatalog);
    }

    [Fact]
    public void Codigo_desconhecido_falha_alto()
    {
        Assert.Throws<ArgumentException>(() => ErrorCatalog.Get("NAO_EXISTE"));
    }

    [Theory]
    [InlineData(ErrorKind.Validation, 400)]
    [InlineData(ErrorKind.Unauthenticated, 401)]
    [InlineData(ErrorKind.Forbidden, 403)]
    [InlineData(ErrorKind.NotFound, 404)]
    [InlineData(ErrorKind.Conflict, 409)]
    [InlineData(ErrorKind.BusinessRule, 422)]
    [InlineData(ErrorKind.RateLimited, 429)]
    [InlineData(ErrorKind.Unavailable, 503)]
    [InlineData(ErrorKind.Unexpected, 500)]
    public void Mapeamento_de_kind_segue_o_ADR(ErrorKind kind, int status)
    {
        Assert.Equal(status, ResultHttpMapper.StatusCodeFor(kind));
    }

    [Fact]
    public void Todo_ErrorKind_tem_status_explicito_e_titulo()
    {
        foreach (var kind in Enum.GetValues<ErrorKind>())
        {
            var status = ResultHttpMapper.StatusCodeFor(kind);
            Assert.InRange(status, 400, 599);
            Assert.False(string.IsNullOrWhiteSpace(ResultHttpMapper.TitleFor(kind)));
        }
    }

    [Fact]
    public void FieldErrors_acompanham_o_problema()
    {
        var fields = new Dictionary<string, string[]> { ["email"] = ["Informe um e-mail válido."] };
        var problem = ResultHttpMapper.ToProblem(ErrorCatalog.Get(ErrorCodes.ValidationFailed, fields), "t");

        Assert.Equal(fields, problem.FieldErrors);
        Assert.Equal("https://docs.plataforma.exemplo/errors/validation-failed", problem.Type);
    }
}
