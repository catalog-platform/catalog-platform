# Catalog API (.NET 10)

API do F2-01. S0: esqueleto. S1: banco PostgreSQL, papéis, migration 0001 e RLS. S2: resolução de tenant. S3: sessão, login e proteções. S4: contexto de tenant, seleção de tenant e membros. S5a: reset de senha, 2º fator TOTP, reautenticação e lockout com backoff. Decisões em `docs/35-adr-0003-auth-sessao-tenant-f2.md` (seção f) e plano em `docs/36-plano-f2-01.md`.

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

## Resolução pública de tenant (S2)
- `GET /api/v1/public/site` com `X-Service-Key` e `X-Catalog-Host`; corpo `{"tenantSlug","publicationVersion"}`. Contrato e códigos em `docs/07`; decisões em `docs/35` (emendas S2).
- Snapshot em memória por instância (`TenantResolution:RefreshInterval` 5-60 s, padrão 30 s; `MaxStaleness` padrão 120 s) + purga por `LISTEN tenant_changed` em **conexão direta**: configure `ConnectionStrings__CatalogAppDirect` (papel `catalog_app`, sem pooler). Sem ela, só a recarga periódica.
- Limites (`PublicSite:*`): 10 falhas de chave/min por origem; 600/min por cliente+host (adquirido PRIMEIRO) e 3000/min por cliente (só para quem passou o do host); 600/min para pedidos que não resolvem (inválidos/desconhecidos). O BFF precisa de cache por host e limite por IP (F2-06). Chave fraca: gere sempre com `openssl rand`; o hash é SHA-256 sem sal (brute-force offline de chave curta; procedimento/CLI da S5c). `Network:ClientIpHeader` (ex.: `Fly-Client-IP`) só atrás de proxy confiável e **obrigatório em produção (a partida falha sem ele)**. Também: `TenantResolution:MinReloadInterval` (padrão 250 ms, máx. 500 ms), `LoadTimeout` (padrão 10 s) e teto de 5 min para `MaxStaleness`.
- Criar um `service_client` (operação de plataforma, como `catalog_migrator`, fora do git): gere uma chave aleatória e grave **só o hash SHA-256**: `KEY="ck_$(openssl rand -base64 32 | tr '+/' '-_' | tr -d '=')"`; `printf %s "$KEY" | openssl dgst -sha256 -binary | xxd -p -c 64`; depois `INSERT INTO service_client (name, environment, key_hash_1) VALUES ('storefront', '<ambiente>', decode('<hex>', 'hex'));`. Rotação: grave a nova em `key_hash_2`, troque no storefront e promova. A chave em texto vai só para o secret store do storefront.

## Sessão, login e proteções (S3)
Contrato em `docs/07` (seção "Contrato de sessão"); decisões e emendas em `docs/35` (emendas S3).
- **Segredos por ambiente, nunca no git** (a API **não sobe** com banco configurado sem eles):
  - `Auth__IdentifierHmacKey`: base64, >= 32 bytes (`openssl rand -base64 32`). Chave do HMAC de `auth_lockout.identifier_hash`; trocar a chave zera, na prática, as contagens.
  - `DataProtection__Ring`: nome do ambiente (`production`, `staging`, `preview-123`; a-z, 0-9, `-`). `DataProtection__MasterKey`: base64, >= 32 bytes, **uma por ambiente** (previews nunca recebem a de produção). Cifra as chaves do Data Protection guardadas em `data_protection_key`; ticket de um ambiente não vale em outro.
  - `Cors__AllowedOrigins__0`, `__1`...: origens exatas do admin (`https://admin.<domínio>`); sem `*`, sem barra final, https em produção. Vazia = nenhuma origem cruzada.
  - `Network__AssumeHttps=true` **no Fly** (o TLS termina no proxy; o antiforgery com cookie `Secure` exige https) e `Network__ClientIpHeader=Fly-Client-IP`.
- **ICU obrigatório:** a política de senha usa NFKC e `InvariantGlobalization` está **desligado**; a imagem de execução precisa de ICU (a API recusa subir se o NFKC não funcionar).
- Ajustes (padrões do ADR): `Auth:PasswordIterations` (220000), `Auth:Lockout:{MaxFailures,MaxFailuresPerIdentifier,Window,Backoff}` (5 por par, 20 por conta, 15 min, 1/5/15 min; S5a), `Auth:Login:PerOriginPerMinute` (10), `Auth:Session:{UserIdle,UserAbsolute,OperatorIdle,OperatorAbsolute,ValidationInterval}` (2 h, 12 h, 15 min, 4 h, 1 min).
- **Primeiro usuário (CLI, fora da API):** a senha vem por stdin ou prompt sem eco, **nunca por argumento**.
  ```bash
  export ConnectionStrings__CatalogAuth='<catalog_auth, conexão do secret store>' Auth__IdentifierHmacKey='<o mesmo da API>'
  read -rs -p "Senha: " SENHA; echo   # sem eco e fora do histórico
  printf '%s\n' "$SENHA" | dotnet run --project src/Catalog.Cli -- create-user --email pessoa@exemplo.com; unset SENHA   # usuário de tenant
  dotnet run --project src/Catalog.Cli -- create-user --email operador@exemplo.com --operator                       # operador (prompt)
  ```
  A conta nasce confirmada e com a política aplicada (12 a 256 caracteres, NFKC, sem senhas comuns nem o próprio e-mail). Conta de operador criada aqui **não recebe sessão** só com a senha (`AUTH_MFA_REQUIRED`); o MFA do operador é cadastrado pela CLI (`enroll-mfa`, S5a).
- Migration 0003 (`auth_lockout.window_started_at` e CHECKs de `identifier_hash`): aditiva, reverso testado em `0003_down.sql`.
- **Pendências de implantação** (não há Dockerfile nem `fly.toml` ainda): ICU na imagem e `Network__AssumeHttps=true`. **Rotação de `DataProtection__MasterKey`:** invalida o anel inteiro e derruba todas as sessões (a API cria um anel novo); planeje a troca como logout geral. Risco de CPU do PBKDF2 e DoS por lockout: ver emendas S3 (itens 20 e 21) do ADR-0003.

## Contexto de tenant e membros (S4)
Contrato em `docs/07` ("Contrato de tenant ativo e membros"); decisões em `docs/35` (emendas S4).
- `POST /api/v1/session/tenant` troca o tenant ativo (claim `active_tenant`, só do servidor); `GET /api/v1/tenant/members` e `/{userId}`, `DELETE` e `PUT .../role` operam **só** no tenant do contexto. `tenantId`/`X-Tenant-Id` não existem no contrato.
- `TenantContext:CacheTtl` (padrão e máximo 60 s): cache de membership por instância, purgado por NOTIFY `tenant_changed` (listener em `ConnectionStrings__CatalogAppDirect`, conexão direta) e por escrita local. Sem o listener vale o TTL.
- Migration 0004 (aditiva, reverso em `0004_down.sql` testado): `catalog_app` sem nenhum privilégio em `app_user`, `m_own` só sem tenant no contexto, NOTIFY de `tenant_membership`, `accept_invitation` exige tenant ativo.
- Autorização por **permissão** (`members.read|manage|invite`, `catalog.write`), nunca por nome de papel; novos endpoints de tenant usam `RequireTenantPermission(...)`.

## Reset de senha, 2º fator, reautenticação e lockout (S5a)
Contrato em `docs/07` ("Contrato de redefinição de senha, 2º fator e reautenticação"); decisões em `docs/35` (emendas S5a).
- **Configuração nova** (padrões do ADR; segredos só por ambiente): `Auth__Reset__BaseUrl` (**obrigatória** com banco configurado: origem https do SPA que recebe o link, ex. `https://admin.<domínio>`; o link **nunca** usa o `Host` da requisição), `Auth:Reset:{TokenLifespan (30 min),RequestsPerIpPerHour (5),RequestsPerIdentifierPerHour (3),ConfirmPerIpPerHour (10)}`, `Auth:Lockout:{MaxFailures (5, por par conta+IP),MaxFailuresPerIdentifier (20, qualquer origem),Window (15 min),Backoff (1, 5, 15 min),BackoffReset (1 h)}`, `Auth:TwoFactor:{MaxFailures (5),LockDuration (15 min),PerOriginPerMinute (10),Tolerance (1),Issuer}`, `Auth:Hashing:{MaxConcurrency (núcleos, mín. 2),QueueTimeout (2 s)}`, `Auth:Reauth:Validity` (5 min). O antigo `Auth:Lockout:Duration` foi substituído por `Backoff`.
- **E-mail:** só a implementação **falsa** (`FakeEmailSender`, caixa de saída em memória; o log registra apenas o tipo). Reset e avisos **não chegam a ninguém** até o provedor (Q5); produção segue bloqueada por processo. O envio é assíncrono (fila em memória, perdida se o processo cair).
- **Operador: cadastro do 2º fator só pela CLI** (a API nunca dá sessão a operador sem 2º fator). Mesmas variáveis do `create-user` mais as do Data Protection, que **devem ser as da API do mesmo ambiente**:
  ```bash
  export ConnectionStrings__CatalogAuth='<catalog_auth, do secret store>' Auth__IdentifierHmacKey='<o da API>' \
         DataProtection__Ring='<anel do ambiente>' DataProtection__MasterKey='<chave-mestra do ambiente>'
  dotnet run --project src/Catalog.Cli -- enroll-mfa --email operador@exemplo.com            # imprime segredo base32 e URI otpauth UMA vez; pede o 1º código; imprime os 10 códigos de recuperação UMA vez
  dotnet run --project src/Catalog.Cli -- enroll-mfa --email operador@exemplo.com --replace  # troca um 2º fator já ativo (derruba as sessões, invalida os códigos)
  ```
  Cadastre a URI/segredo no aplicativo autenticador (o QR é do cliente) e guarde os códigos fora do computador; nada disso vai a argumento, log ou arquivo. Sem o código correto nada é ativado.
- Migration 0005 (aditiva, reverso em `0005_down.sql` testado): `app_user.totp_last_step`, `auth_lockout.lock_level` e `mfa_recovery_code` (só `catalog_auth` acessa; `catalog_app` não lê nada novo de identidade).

## Ciclo de vida do tenant e domínios (S5c)
Contrato em `docs/07`; decisões em `docs/35` (emendas S5c). O operador cria, suspende e reativa tenant, convida o primeiro owner e registra/verifica/remove domínio (`/api/v1/platform/*`, 2º fator recente); o owner pede e cancela domínio do próprio tenant (`/api/v1/tenant/domains`) e nunca verifica. Toda escrita é por função `SECURITY DEFINER` (migration 0008); `catalog_app` segue sem escrita em `tenant` e `tenant_domain`. O token de verificação (TXT `_catalog-verify.<host>`) só aparece na resposta do registro; o banco guarda o SHA-256. O cadastro recusa rótulo único, IP, TLD reservado, escrita mista e os sufixos de `Auth:Platform:BlockedDomainSuffixes` (configure o domínio da plataforma).

## Operador, grants e auditoria de plataforma (S5b)
Contrato em `docs/07` ("Contrato de operador, grants e auditoria de plataforma"); decisões em `docs/35` (emendas S5b).
- Operador: criado pela CLI (`create-user --operator`) e com 2º fator cadastrado pela CLI (`enroll-mfa`); **nenhuma rota promove operador**. Ação de plataforma exige o 2º fator de até 10 min (`POST /api/v1/platform/mfa/verify` renova).
- Pedido de grant só por `app.request_grant` (via `POST /api/v1/platform/grants`); o **owner** aceita (`/api/v1/tenant/grants/{id}/approve`) ou revoga; emergência (só leitura, até 60 min) vale na hora e avisa o owner, com cooldown após a revogação (`Auth:Platform:EmergencyCooldown`, 60 min) e teto diário por operador e por tenant (`EmergencyPerOperatorPerDay` 3, `EmergencyPerTenantPerDay` 5; `429 RATE_LIMITED`). O operador cancela o próprio pedido. Cada acesso do operador a um tenant grava `audit_log` antes do dado.
- Ajustes: `Auth:Platform:MfaRecent` (10 min, máx. 10), `Auth:Mutations:PerUserPerMinute` (60). A guarda de configuração do lockout agora considera `Auth:Lockout:Window`: se aumentar a janela, aumente `MaxFailuresPerIdentifier` (a partida falha se a margem quebrar).
- Migration 0006 (aditiva, reverso em `0006_down.sql` testado): `app.cancel_grant` e a política `d_grant_upd` do definer.
