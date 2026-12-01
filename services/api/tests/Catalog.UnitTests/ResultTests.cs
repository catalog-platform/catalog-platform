using Catalog.Application.Errors;

namespace Catalog.UnitTests;

public class ResultTests
{
    [Fact]
    public void Ok_nao_tem_erro()
    {
        var result = Result<int>.Ok(7);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
        Assert.Equal(7, result.Value);
    }

    [Fact]
    public void Fail_carrega_o_erro_e_nao_expoe_valor()
    {
        var result = Result<int>.Fail(ErrorCatalog.Get(ErrorCodes.TenantNotFound));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCodes.TenantNotFound, result.Error!.Code);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void Result_sem_valor()
    {
        Assert.True(Result.Ok().IsSuccess);
        Assert.False(Result.Fail(ErrorCatalog.Get(ErrorCodes.ValidationFailed)).IsSuccess);
        Assert.Throws<ArgumentNullException>(() => Result.Fail(null!));
    }
}
