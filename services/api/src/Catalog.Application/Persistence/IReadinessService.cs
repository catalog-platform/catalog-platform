namespace Catalog.Application.Persistence;

/// <summary>Resultado da checagem de prontidão. Sem detalhes sensíveis: o corpo público é mínimo.</summary>
public sealed record ReadinessReport(bool Database, bool Migrations, bool Role)
{
    public bool Ready => Database && Migrations && Role;
}

public interface IReadinessService
{
    Task<ReadinessReport> CheckAsync(CancellationToken cancellationToken);
}
