# Catalog API (.NET 10)

Esqueleto da API do F2-01 (fatia S0, sem banco). Decisões em `docs/35-adr-0003-auth-sessao-tenant-f2.md` (seção f) e plano em `docs/36-plano-f2-01.md`.

Camadas: `Api -> Application -> Domain`; `Infrastructure -> Application/Domain`. Sem MediatR nem repositório genérico.

## Requisitos
- .NET SDK 10.0.x (`global.json`, `rollForward: latestFeature`).

## Rodar
```bash
cd services/api
dotnet run --project src/Catalog.Api
# GET http://localhost:5000/health/live   |  /health/ready   |  /api/v1/ping
```
Configuração em `src/Catalog.Api/appsettings.json` (`AllowedHosts` explícito, `ApiLimits`), sobrescrevível por variável de ambiente (`ApiLimits__MaxRequestBodyBytes`, `AllowedHosts`). `AllowedHosts` não aceita `*`.

## Testar
```bash
cd services/api
dotnet build Catalog.sln -warnaserror
dotnet test Catalog.sln
```
Os testes de integração usam `WebApplicationFactory` (sem banco, sem Docker). Endpoints de falha forçada existem só no host de teste (`IEndpointContributor`), nunca em produção.

## OpenAPI
O build gera `openapi/catalog-v1.json` (OpenAPI nativo do .NET 10, `Microsoft.Extensions.ApiDescription.Server`). Para regenerar:
```bash
dotnet build src/Catalog.Api
git diff --exit-code openapi/catalog-v1.json   # o CI roda este diff
```
Commite o arquivo quando a mudança de contrato for intencional.

## Convenções
- Erros: `Result`/`AppError` + `ErrorCodes`/`ErrorCatalog`; `ResultHttpMapper` converte para ProblemDetails (RFC 9457) com `errorCode`, `traceId`, `fieldErrors`. Imprevistos viram `INTERNAL_ERROR` 500 genérico.
- Tempo: injete `TimeProvider`. `DateTime.UtcNow`/`Now` e `DateTimeOffset.UtcNow`/`Now` são proibidos (`BannedSymbols.txt`, falha o build).
- Logs: JSON (Serilog) com redação (T13). Nunca registrar corpo, query string, `Authorization`, `Cookie`, `Set-Cookie`, `X-Service-Key`, e-mail ou telefone.
- Segredos: nunca no repositório. `scripts/scan-secrets-api.sh` roda no CI.
