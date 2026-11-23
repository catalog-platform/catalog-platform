# Catalog API (.NET 10)

API do F2-01. S0: esqueleto. S1: banco PostgreSQL, papéis, migration 0001 e RLS. Decisões em `docs/35-adr-0003-auth-sessao-tenant-f2.md` (seção f) e plano em `docs/36-plano-f2-01.md`.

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
Os testes de integração exigem **Docker** (Testcontainers: `postgres:17.6-alpine` + PgBouncer em modo transação). Com Docker 20.10 (API 1.41), exporte `DOCKER_API_VERSION=1.41` antes de rodar. Endpoints de falha forçada existem só no host de teste (`IEndpointContributor`), nunca em produção.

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

## Banco (S1)
- Papéis (`catalog_migrator`, `catalog_app`, `catalog_auth`, `catalog_definer`, `catalog_retention`) são criados **por SQL** pelo administrador: `src/Catalog.Infrastructure/Persistence/Scripts/roles.sql` (sem senhas; defina com `ALTER ROLE ... PASSWORD` a partir do secret store). Nenhum tem `BYPASSRLS` nem superusuário.
- Connection strings por configuração/ambiente, **nunca no git**: `ConnectionStrings__CatalogApp`, `ConnectionStrings__CatalogAuth` (runtime, pooler ok) e `ConnectionStrings__CatalogMigrator` (migrations, conexão **direta**).
- A API recusa subir (e `/health/ready` fica 503) se `CatalogApp` ou `CatalogAuth` forem superusuário, `BYPASSRLS` ou membros de `neon_superuser`. `/health/ready` também exige as migrations aplicadas; sem banco configurado fica 503.
- Migration 0001: `Persistence/Scripts/0001_up.sql` (reverso testado em `0001_down.sql`). Aplicada por `DatabaseMigrator.MigrateAsync` como `catalog_migrator`.
- Dados de tenant só por `ITenantUnitOfWork` (transação com `set_config(..., true)`); o `TenantDbContext` recusa comandos fora dela.
