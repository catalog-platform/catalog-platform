# 07 — API, Result Pattern, tratamento de erros

## Padrão de aplicação
Resultados esperados não devem ser usados como exceções. Use `Result<T>`/`Result` com `IsSuccess`, `Value?`, `Error(Code, Message, Type, FieldErrors?)`. Falhas imprevistas são logadas e tratadas por middleware global. Não devolver stack traces ao cliente.

### Exemplo conceitual em C#
```csharp
public sealed record AppError(string Code, string Message, ErrorKind Kind);
public sealed record Result<T>(T? Value, AppError? Error)
{
    public bool IsSuccess => Error is null;
    public static Result<T> Ok(T value) => new(value, null);
    public static Result<T> Fail(AppError error) => new(default, error);
}

public async Task<Result<ProductDto>> RenameProduct(
    TenantContext tenant, Guid productId, string name, CancellationToken ct)
{
    var product = await db.Products.SingleOrDefaultAsync(
        p => p.TenantId == tenant.Id && p.Id == productId, ct);
    if (product is null)
        return Result<ProductDto>.Fail(new("PRODUCT_NOT_FOUND", "Produto não encontrado.", ErrorKind.NotFound));
    // Validar e persistir em casos de uso reais; este trecho é apenas ilustrativo.
    return Result<ProductDto>.Ok(Map(product));
}
```

## HTTP
- 200/201 para sucesso de leitura/criação, 204 para sucesso sem corpo; 400 para payload inválido; 401 sessão ausente; 403 sem permissão; 404 inexistente/sem acesso segundo política anti-enumeração; 409 conflito; 422 regra de negócio; 429 limite; 500 imprevisto; 503 indisponível.
- Respostas de erro seguem **RFC 9457 Problem Details** com extensões `errorCode`, `traceId`, `fieldErrors` (quando aplicável).

```json
{
  "type": "https://docs.plataforma.exemplo/errors/stock-insufficient",
  "title": "Estoque insuficiente",
  "status": 409,
  "detail": "Não há quantidade suficiente para concluir o ajuste.",
  "errorCode": "STOCK_INSUFFICIENT",
  "traceId": "00-exemplo-redigido",
  "fieldErrors": {}
}
```

**Observação:** domínio `.exemplo` é placeholder, trocar pelo domínio real da plataforma. Não há necessidade de criar infraestrutura apenas para o exemplo.

## Códigos estáveis
| Code | HTTP | Mensagem pública sugerida |
|---|---|---|
| CATEGORY_NAME_ALREADY_EXISTS | 409 | Já existe uma categoria com esse nome. |
| PRODUCT_NOT_FOUND | 404 | Produto não encontrado. |
| PRODUCT_PRICE_INVALID | 422 | Informe um preço válido. |
| TENANT_ACCESS_DENIED | 403/404 | Você não tem permissão para esta operação. |
| IMAGE_FILE_INVALID | 422 | Envie uma imagem JPG, PNG ou WebP válida. |
| STOCK_INSUFFICIENT | 409 | Estoque insuficiente para esta alteração. |
| STOCK_VERSION_CONFLICT | 409 | O estoque foi alterado por outra pessoa. Atualize e tente novamente. |
| DOMAIN_NOT_VERIFIED | 409 | Confirme a propriedade do domínio antes de ativá-lo. |
| PAYLOAD_TOO_LARGE | 413 | O conteúdo enviado é grande demais. (limite de corpo da API, ADR-0003 f) |
| REQUEST_TIMEOUT | 408 | A solicitação demorou demais. Tente novamente. (limite de tempo da API, ADR-0003 f) |

## Contrato inicial (F2)
```
GET    /api/public/sites/{siteSlug}/catalog
GET    /api/public/sites/{siteSlug}/products/{productSlug}
GET    /api/admin/categories
POST   /api/admin/categories
PUT    /api/admin/categories/{id}
POST   /api/admin/products
PUT    /api/admin/products/{id}
POST   /api/admin/assets/upload-init
POST   /api/admin/assets/upload-complete
PATCH  /api/admin/sites/branding
POST   /api/admin/inventory/adjustments       # F3
GET    /api/admin/inventory/movements          # F3
```
Rotas administrativas têm tenant inferido da membership autorizada e contexto do portal. Rotas públicas por slug são um detalhe de transporte: não usar slug fornecido como autorização. OpenAPI e tipos consumidos pelo frontend devem ser gerados/validados em CI.

## Idempotência e concorrência
Mutação de saldo e uploads completados com retry suportam `Idempotency-Key` e deduplicação em transação. `POST` de criação pode aceitar chave idempotente quando a UI permitir retry após timeout. Não usar retry automático cego em endpoints com efeito sem idempotência.
