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
| SERVICE_KEY_INVALID | 401 | Credencial de serviço inválida. (`X-Service-Key` ausente, errada ou de cliente desativado; ADR-0003 c, S2) |
| SITE_NOT_FOUND | 404 | Site não encontrado. (host desconhecido, pendente, removido, tenant suspenso ou em offboarding: sempre a mesma resposta; S2) |
| HOST_INVALID | 400 | Endereço do site inválido. (`X-Catalog-Host` com lista, `@`, `#`, `/`, `\`, controle, vazio ou > 253 caracteres; S2) |
| RATE_LIMITED | 429 | Muitas solicitações. Tente novamente em instantes. (com `Retry-After`; por service_client, por service_client + host e por origem de falhas de chave; S2) |
| SERVICE_UNAVAILABLE | 503 | Serviço temporariamente indisponível. Tente novamente. (extra da S2: snapshot de resolução de tenant ainda não carregado, limpo na reconexão do listener ou vencido; falha fechada) |
| AUTH_INVALID_CREDENTIALS | 401 | E-mail ou senha incorretos. (login: senha errada, e-mail inexistente, conta bloqueada, e-mail não confirmado ou usuário desativado: **a mesma resposta**, sem revelar a causa; S3) |
| AUTH_SESSION_EXPIRED | 401 | Sua sessão expirou. Entre novamente. (sem cookie, ticket ocioso (2 h), limite absoluto (12 h usuário, 4 h operador), stamp rotacionado, ticket de outro ambiente; S3) |
| AUTH_MFA_REQUIRED | 401 | Confirme o segundo fator para continuar. (login com 2º fator ativo: grava só o cookie `__Host-cat.2fa`; a verificação do código é a S5a; S3) |
| AUTH_RATE_LIMITED | 429 | Muitas tentativas. Tente novamente em instantes. (login: 10/min por IP, a 11ª recebe 429 com `Retry-After`; S3) |
| CSRF_INVALID | 403 | Não foi possível confirmar a origem da solicitação. (mutação sem `X-XSRF-TOKEN` válido, inclusive o login; S3) |
| ORIGIN_NOT_ALLOWED | 403 | Origem não permitida. (mutação com `Origin: null`, sem `Origin`/`Sec-Fetch-Site`, `cross-site`/`same-site` fora da allowlist ou `Origin` e `Sec-Fetch-Site` divergentes; S3) |

## Contrato de sessão (F2-01 S3)
Cookie-session no mesmo site da API (ADR-0003 a, g). Todas as rotas sob `/api/v1/session`; respostas com `Cache-Control: private, no-store`.
```
GET  /api/v1/session/csrf        anônimo  -> 200 {"requestToken":"..."}   (+ cookie __Host-cat.csrf)
POST /api/v1/session/login       X-XSRF-TOKEN + Origin permitida; {"email","password"}
                                 -> 200 {"userId","requestToken"} + Set-Cookie __Host-cat.sid
                                 -> 401 AUTH_INVALID_CREDENTIALS | AUTH_MFA_REQUIRED (+ __Host-cat.2fa) | 429 AUTH_RATE_LIMITED
POST /api/v1/session/logout      -> 200 {"requestToken":"..."}  (apaga o cookie; NÃO invalida ticket copiado, ADR B3 [A])
POST /api/v1/session/logout-all  sessão -> 200 (rotaciona o SecurityStamp; tickets antigos caem em até 2 min)
GET  /api/v1/session             sessão -> 200 {"userId","authStartUtc","isOperator"} | 401 AUTH_SESSION_EXPIRED
```
- Cookies: `__Host-cat.sid`, `__Host-cat.2fa` (5 min), `__Host-cat.csrf`: `Secure; HttpOnly; SameSite=Strict; Path=/`, sem `Domain`; o de sessão não tem `Max-Age`/`Expires`.
- Toda mutação sob `/api/v1` (exceto `/api/v1/public`, servidor-a-servidor) exige **dois** controles além do `SameSite`: `Origin`/`Sec-Fetch-Site` pela allowlist exata (`Cors:AllowedOrigins`) e o token em `X-XSRF-TOKEN`. O token do login é pedido por `GET /session/csrf` e vem **regenerado** na resposta do login e do logout (atrelado à identidade).
- CORS: negado por padrão; só as origens da allowlist, com credenciais; sem `*`.
- Corpo do login sem `tenantId` nem papel; o tenant ativo é da sessão (S4).

## Contrato público de resolução (F2-01 S2)
```
GET /api/v1/public/site
  X-Service-Key: <chave do service_client>      # única credencial aceita; cookie/sessão/Authorization são ignorados
  X-Catalog-Host: <host verificado pela hospedagem>
200 {"tenantSlug":"loja-a","publicationVersion":1}
```
- Servidor-a-servidor (BFF do storefront). O tenant vem **só** de `X-Catalog-Host`; `Host`, `X-Forwarded-Host`, `Forwarded` e qualquer `tenantId` (query, corpo, cabeçalho) são ignorados.
- `tenantSlug` é o identificador público (único, já usado nas rotas públicas); o id interno do tenant nunca sai. `publicationVersion` começa em 1 e muda a cada publicação.
- Respostas com `Cache-Control: no-store`. Desconhecido/pendente/removido/suspenso/offboarding: `404 SITE_NOT_FOUND` idêntico (exceto `traceId`).
- A chave de serviço **não** autoriza `/api/v1/tenant/*` (nem nenhuma rota fora de `/api/v1/public/*`).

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
