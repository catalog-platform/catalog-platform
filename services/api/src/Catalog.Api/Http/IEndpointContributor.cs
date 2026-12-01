namespace Catalog.Api.Http;

/// <summary>
/// Ponto de extensão para mapear endpoints adicionais. Produção não registra nenhum; os testes
/// registram endpoints de falha forçada somente no host de teste.
/// </summary>
public interface IEndpointContributor
{
    void Map(IEndpointRouteBuilder endpoints);
}
