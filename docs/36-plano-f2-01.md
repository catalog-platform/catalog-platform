# 36 — Plano de implementação do F2-01: Tenant, membership, auth e middleware de autorização

**Status:** plano proposto (revisão 2, após a revisão independente de segurança); depende da aprovação do ADR-0003 (`docs/35-adr-0003-auth-sessao-tenant-f2.md`). Nada aqui está implementado.
**Cartão:** F2-01 (Backend; depende de F0-05; aceite no backlog: "casos cross-tenant"). **Branch por PR:** `feat/F2-01-<fatia>`.
**Base:** `docs/34` (T1–T23), `docs/10`, `AGENTS.md`. Revisão independente e especialista de segurança são obrigatórios em auth e tenancy.

## Objetivo
Entregar na API .NET 10 a base de identidade e isolamento sobre a qual F2-02 em diante constroem: login seguro, papéis, resolução de tenant por host verificado, contexto de tenant confiável, RLS, auditoria e ciclo de vida do tenant. Existe um endpoint de prova (`GET /api/v1/tenant/members` e `/{userId}`) que exercita o caminho inteiro.

## O que NÃO entra
- Catálogo, categorias, produtos, uploads, branding editável, estoque, pedidos, pagamentos (F2-03 a F3).
- UI do admin e telas; a prova é por API, testes e harness de E2E.
- Mudança no storefront (`proxy.ts` ↔ API é F2-06); só o endpoint de resolução e seu contrato.
- Automação de domínio (Vercel/DNS/TLS) e verificação automática (F4).
- Provisionamento de Fly/Neon/Vercel, deploy e domínio da plataforma (exceto o smoke de RLS no Neon de staging quando existir).
- Provedor de e-mail real (porta `IEmailSender` com implementação falsa), SSO/OIDC, passkeys, tabela de sessões e listagem de sessões (ADR (a), decisão B3 [A]), break-glass.

## Fronteira com F2-02 e mudanças de backlog recomendadas (sem editar `data.json`)
O F2-02 depende do F2-01, mas o F2-01 já precisa de banco, migrations e Testcontainers. **Decisão proposta:** o **F2-01 absorve a infraestrutura mínima** — fixture Testcontainers (com PgBouncer), papéis `catalog_migrator/catalog_app/catalog_auth`, migration 0001 de tenancy/identidade, RLS e checagem de papel; o **F2-02 cobre** seeds ampliados, ensaio de restauração e rollback de migration em dados maiores, constraints/índices do catálogo e a revisão `postgres-migration-safety` das migrations seguintes.

Mudanças de backlog recomendadas ao orquestrador (a aprovar; este documento não as aplica):
| Cartão | Mudança | Motivo |
|---|---|---|
| F2-01 | Descrição e aceite incluem: ciclo de vida do tenant, RLS, MFA de operador, grants, retenção (S8). Aceite hoje é só "casos cross-tenant". | Escopo real da revisão |
| F2-02 | Reescrever escopo como acima; manter `dependsOn F2-01` | Evita duplicar infra |
| F2-05 | `dependsOn` passa de `F2-01` para **`F2-01, F2-03`** (precisa de `Asset`/modelo de catálogo e das tabelas com RLS) | Upload sem modelo de catálogo |
| F2-07 | `dependsOn` hoje `[]`; deve ser **`F2-05, F2-06`** (QA de publicação depende do que testa) | Dependência vazia |

## Decisões que travam o início
- **Técnicas, validadas na revisão (não bloqueiam S1 como "pergunta"):** T-1 RLS desde o F2-01, T-2 `/api/v1` e Serilog, T-3 sem tabela de sessões, T-4 PBKDF2 220.000, T-5 NOTIFY em conexão direta, T-6 papéis `catalog_auth`/`catalog_definer` (ADR §A). Se a revisão mudar uma delas, só as fatias afetadas são refeitas.
- **Do proprietário:** Q6 (domínio), Q5 (e-mail), Q1, Q3, Q8, Q9, Q10 não bloqueiam o código, só a produção/staging.

## Convenções de teste
Todo teste de tempo usa `FakeTimeProvider`. Nenhum aceite usa "latência aproximada": os números estão em cada fatia. **Aceites de "resposta igual" usam como critério principal o critério estrutural** (mesmo caminho de código e mesmo número de consultas ao banco, medido por contador no teste); **o tempo é só diagnóstico e não bloqueia o CI**. Testes de integração conectam como `catalog_app` e passam contra **PgBouncer em modo transação** (imagem no Testcontainers) além da conexão direta. Conexões usam `SSL Mode=VerifyFull` fora do Testcontainers.

## Fatias (cada uma = 1 PR pequeno)
Ordem: S0 → S1 → S2 ∥ S3 → S4 → S5a → S5b → S5c → S6 → S7 → S8. S2 e S3 em paralelo após S1; S4 exige S2 e S3.

### S0 — Esqueleto, erros, health, CI (sem banco)
- `services/api/` (ADR §f): solução, 4+2 projetos, `global.json`, pacotes centrais, `Result`/`AppError`, `ResultHttpMapper`, `ErrorCodes`, `IExceptionHandler`, ProblemDetails, `/health/live` e `/health/ready` (ainda sem banco), Serilog com redação, OpenAPI exportado e diffado no CI, `/api/v1`, limites do Kestrel (corpo 64 KiB, timeout 15 s), `AllowedHosts` explícito, `TimeProvider`.
- Job de CI `api` (`dotnet build/test --warnaserror`, diff de OpenAPI, varredura de segredo).
- **Aceite:** build/testes verdes no CI; `/health/live` 200; exceção forçada → 500 ProblemDetails sem stack, com `traceId`; teste de redação com sentinelas (`email`, `Authorization`, `Cookie`, `Set-Cookie`, `X-Service-Key`) sem nenhuma ocorrência na saída (T13); OpenAPI gerado == commitado; todo `ErrorCode` tem status/mensagem testados; corpo de 64 KiB + 1 → 413; `Host` fora de `AllowedHosts` → 400.

### S1 — Banco, papéis, migration 0001 e RLS (expand)
- Fixture Testcontainers PostgreSQL (versão fixada) + PgBouncer transaction mode; papéis criados **por SQL**: `catalog_migrator`, `catalog_app`, `catalog_auth`, `catalog_definer`, `catalog_retention` (NOLOGIN), sem BYPASSRLS.
- **Checagem de papel** no startup e em `/health/ready`: recusa se `rolsuper`, `rolbypassrls` ou membro de `neon_superuser` (ADR §d).
- Funções `SECURITY DEFINER` `app.accept_invitation(token_hash)` e `app.request_grant(...)` (dona `catalog_definer`). Migration 0001: `tenant`, `tenant_domain`, `app_user` + Identity, `auth_lockout`, `tenant_membership`, `tenant_invitation`, `platform_access_grant` (com os `CHECK` de grant), `audit_log`, `platform_audit_log`, `auth_event`, `service_client`, `data_protection_key`; constraints do ADR; RLS `ENABLE`+`FORCE` e políticas; `app.accept_invitation`; `ALTER DEFAULT PRIVILEGES`; allowlist de tabelas isentas.
- `ITenantUnitOfWork` (`SET TRANSACTION READ ONLY` opcional + `set_config(..., true)` ×3) dentro de `strategy.ExecuteAsync`, mais interceptor que falha comando fora de transação com contexto.
- Seeds de teste: tenants A e B com usuários, slugs e dados paralelos semelhantes.
- **Aceite (um teste por linha):**
  1. A vê só A, B só B, sem contexto 0 linhas; INSERT cross-tenant falha no banco (T4/T15).
  2. 200 requisições alternadas A/B/sem contexto com `Maximum Pool Size=1`, em sequência e em 8 paralelas, **direto e via PgBouncer**: 0 linhas do outro tenant.
  3. Teste de arquitetura: toda tabela com `tenant_id` fora da allowlist tem `relrowsecurity` **e** `relforcerowsecurity` e ≥ 1 política.
  4. **As duas conexões (`catalog_app` e `catalog_auth`)** não são superusuárias nem `BYPASSRLS`; a API **não sobe** com papel que tenha `BYPASSRLS` ou seja membro de `neon_superuser` (o teste cria o papel ruim), e a checagem `EXISTS (… pg_roles … 'neon_superuser')` **não quebra** no PostgreSQL do Testcontainers, que não tem esse papel.
  5. `audit_log` rejeita UPDATE/DELETE como `catalog_app`.
  6. Grant `read` (`READ ONLY` + `access_mode='read'`): INSERT/UPDATE falha no banco.
  7. `accept_invitation(token_hash)` **sem `user_id` por parâmetro** (usa `app.current_user_id()`): aceita convite válido, **não** lê convite de outro tenant nem aceita para outro usuário, falha com token usado/expirado/e-mail não confirmado; cada GRANT e política de `catalog_definer` do ADR (d) é verificado; dono sem BYPASSRLS; `app.request_grant` cria o grant e a linha de `platform_audit_log` na mesma transação; INSERT direto em `platform_access_grant` por `catalog_app` falha.
  7b. **`catalog_auth` não tem nenhum GRANT** em tabela de tenant ou de tenancy (consulta a `information_schema.role_table_grants`).
  8. Login lista só as **próprias** memberships; operador lista só os **próprios** grants; `platform_audit_log` aceita INSERT e só operador lê.
  9. Comando de `DbContext` de tenant fora de transação com contexto → exceção.
  10. `CHECK` de grant: 4 h + 1 s falha; emergência `write` falha; `write` sem aceite do owner falha.
  11. Medição do `set_config`: reverter a decisão se p50 aumentar mais de 5 ms por transação em 1.000 transações locais.
  12. **Smoke contra o Neon de staging, endpoint pooled**, quando o staging existir; até lá, lacuna registrada no PR (não vira "aprovado").
- **Rollback:** migration com script reverso testado local; RLS desligável por migration separada.

### S2 — Normalização de host e resolução de tenant (público)
- `HostNormalizer` puro; `TenantResolver` com **snapshot em memória** de todos os domínios `verified` de tenants `active` (recarga a cada 30–60 s e a cada NOTIFY; host desconhecido resolve sem consulta); `GET /api/v1/public/site` por `X-Catalog-Host` + `X-Service-Key` (`service_client`, duas chaves ativas, rate limit de falhas); purge por `LISTEN/NOTIFY` (payload `tenantId`+hosts) em conexão direta; rate limit por (`service_client`+host); **spike** que verifica se `pg_notify` emitido por conexão pooled é entregue (se não, escrita por conexão direta ou polling de `change_seq` a 10 s e aceites de purge em ≤ 10 s).
- **Aceite:** unidade — tabela de entradas (`Loja.Exemplo.com.`, `a.com:443`, `xn--` válido, `a.com, b.com`, `a.com@evil`, `a.com#x`, controle, vazio, 254 caracteres) → tenant ou rejeição (T3). Integração — desconhecido, `pending`, `removed`, tenant `suspended` e `offboarding` devolvem **status, corpo e cabeçalhos idênticos exceto `traceId`**, e passam pelo **mesmo caminho de código com o mesmo número de consultas** (T1; tempo só diagnóstico); `X-Forwarded-Host`/`Forwarded` forjados não mudam o tenant (T2); sem/errada `X-Service-Key` → 401; **sessão/cookie válidos não autorizam** o endpoint público e a chave de serviço **não autoriza** `/api/v1/tenant/*`; `tenantId` em query ou corpo é ignorado (teste de reflexão: sem parâmetro `tenantId`); suspender com snapshot quente → a **instância 2** dá 404 em ≤ 1 s (≤ 10 s se a decisão for polling), **com a escrita e o NOTIFY passando por PgBouncer no Testcontainers**; com NOTIFY desligado de propósito, em ≤ 60 s (`FakeTimeProvider`); domínio marcado `verified` é servido em ≤ 1 s na instância 2; **rajada de 1.000 hosts distintos em 10 s gera 0 consultas ao banco por host (resolve no snapshot)** e, após reiniciar a API, o primeiro host legítimo é servido sem 429 (T21); reconexão do listener após derrubar a conexão recarrega o snapshot; dois tenants com mesmo slug de negócio não se misturam na chave de cache (T6); `X-Service-Key` nunca aparece nos logs.

### S3 — Sessão, login e proteções (T17, T18, T21)
- Identity core (`RequireConfirmedEmail`, hasher 220.000 com rehash, política de senha NFKC/12–256), login/logout, `__Host-cat.sid`, `__Host-cat.2fa`, `ValidationInterval` 1 min, expiração absoluta por claim imutável `auth_start_utc` e MFA recente por `mfa_at_utc`; `auth_lockout` como **única** fonte de lockout, CSRF em três camadas (inclusive no login, token regenerado após login), CORS por allowlist, `Cache-Control: private, no-store`, rate limit, `auth_lockout` por `identifier_hash` (HMAC), `auth_event`, "sair de todos" (rotaciona stamp), Data Protection no banco cifrado, CLI para criar o primeiro usuário.
- **Aceite:** `Set-Cookie` cru com `__Host-`, `Secure`, `HttpOnly`, `SameSite=Strict`, **sem `Domain`** (T17); cookie do 2º fator com os mesmos atributos e validade 5 min; credencial errada, usuário inexistente e conta bloqueada → **mesmo status e corpo**; `VerifyHashedPassword` chamado nos dois caminhos (teste de unidade); 5 falhas bloqueiam, **inclusive e-mail inexistente**, e o bloqueio vale entre duas instâncias; a 11ª tentativa/min por IP → 429 com `Retry-After`; sessão ociosa (2 h) expira; **13 h de atividade contínua (ticket renovado a cada validação) → 401 `AUTH_SESSION_EXPIRED`**, operador com 4 h 1 min idem; conta com e-mail não confirmado devolve **o mesmo `AUTH_INVALID_CREDENTIALS`** (`NotAllowed` mapeado); a contagem por `identifier_hash` é a única (lockout nativo desligado); após rotacionar o stamp (troca de senha ou "sair de todos") o ticket antigo é recusado em **≤ 2 min** (1 min do validador + 1 min do cache de membership); logout apaga o cookie (e o teste documenta que ticket copiado segue válido até o stamp mudar: limitação B3 [A]); login e demais mutações sem `X-XSRF-TOKEN` → 403 `CSRF_INVALID`; `Origin: null`, sem `Origin`/`Sec-Fetch-Site` e `Sec-Fetch-Site: cross-site` → 403 `ORIGIN_NOT_ALLOWED`; `Origin` na allowlist funciona; preflight de origem fora da lista sem `Access-Control-Allow-*`; allowlist sem `*` (teste de configuração); ticket emitido pela instância 1 aceito pela 2 e **rejeitado por outro ambiente** (Data Protection, ADR (a)); hasher com 220.000 iterações e hash antigo de 100.000 é regravado no login.

### S4 — Contexto de tenant e autorização (T4, T5, T11)
- Claim `active_tenant`, `POST /api/v1/session/tenant`, `TenantContextMiddleware` (cache ≤ 60 s, purge), políticas por permissão, papéis, `GET /api/v1/tenant/members` e **`GET /api/v1/tenant/members/{userId}`**, `ITenantUnitOfWork` ligado ao contexto, invariante do último owner (teste de concorrência com duas remoções simultâneas), DTOs sem `tenantId`/`role`.
- **Aceite:** usuário em A não lê nem altera nada de B por id, lista, paginação ou busca; **`members/{userId}` com o `userId` de B e sessão de A devolve 404 idêntico ao de um id inexistente em status, corpo, `Content-Type` e cabeçalhos (exceto `traceId`), e mesmo caminho de código/mesmo número de consultas; tempo só diagnóstico** (T4/T11/I10); `tenantId` no corpo, query, rota ou `X-Tenant-Id` é ignorado (T5); selecionar tenant sem membership → 404 igual ao inexistente; editor chamando gestão de membros → 403 `TENANT_ACCESS_DENIED`; membership desativada ou tenant suspenso → acesso negado em ≤ 1 s na instância que recebeu a mudança e ≤ 60 s sem NOTIFY; RLS e aplicação **cada um barra sozinho** (teste remove o filtro da aplicação e o RLS segura, e vice-versa) (T15); respostas autenticadas com `Cache-Control: private, no-store`; duas remoções simultâneas dos 2 owners deixam ≥ 1 owner (`LAST_OWNER_REQUIRED`); reflexão: nenhum DTO de request tem `tenantId`/`role`.

### S5a — Reset de senha e MFA (T21)
- Reset (e-mail assíncrono, URL base da configuração, `TokenLifespan` 30 min), MFA TOTP (chave protegida, recovery em hash, anti-reuso do time-step, lockout/rate limit próprios, desativar/regenerar com senha + 2º fator), bootstrap do operador pela CLI, avisos por e-mail, reautenticação para ação sensível.
- **Aceite:** reset responde igual (status, corpo, mesmo caminho e mesmo número de consultas; tempo só diagnóstico) para e-mail existente e inexistente e não espera o envio do e-mail; o link usa a base URL da configuração mesmo com `Host: evil.test` na requisição; token expira em 30 min e invalida sessões; mesmo código TOTP reutilizado no mesmo time-step é recusado; 5 códigos errados bloqueiam o 2º fator por 15 min; recovery code funciona uma vez e só existe em hash no banco; chave TOTP não está em texto no banco; desativar MFA sem senha ou sem 2º fator falha; troca de senha/MFA envia e-mail de aviso.

### S5b — Operador, grants e auditoria de plataforma (T22)
- Papel `PlatformOperator` (MFA obrigatório, sessão 15 min/**4 h absoluta**, MFA recente ≤ 10 min por claim `mfa_at_utc`), `PlatformContext` separado do `TenantContext`, `platform_access_grant` com `status` (`requested|approved|revoked|expired`), criado **só** por `app.request_grant` (pedido, **aceite do owner**, emergência `read` ≤ 1 h com notificação e alerta, revogação, expiração), `grant_id` revalidado a cada requisição **sem cache**, `audit_log` de cada acesso, `platform_audit_log`, owner enxerga os grants.
- **Aceite:** operador sem MFA só alcança o cadastro de MFA; sem grant vigente → 404; **operador `owner` em A sem grant em B recebe 404 em B**; `TenantContext.Role='owner'` não concede nenhuma permissão de plataforma; grant sem aceite do owner não vale, `write` sem aceite é impossível (API e `CHECK`); emergência: só `read`, expira em 1 h, e-mail ao owner enviado e linha em `platform_audit_log`; grant revogado/expirado nega na **próxima requisição** (sem cache); cada leitura de operador gera `audit_log` com `actor_kind='operator'`, **gravado em transação separada já confirmada antes de servir o dado**; se a gravação falha, a requisição é negada; a transação de leitura `READ ONLY` **não** bloqueia a auditoria; middleware só aceita `status='approved'`; `approved_by_owner_id = operator_user_id` é rejeitado pelo `CHECK`; aprovador que não é `owner` do tenant é rejeitado pela FK composta; `INSERT` direto em `platform_access_grant` falha e `request_grant` funciona; nenhuma rota promove usuário a operador; ação de plataforma com MFA mais antigo que 10 min → 401 `AUTH_MFA_REQUIRED`.

### S5c — Ciclo de vida do tenant e domínios (T1, T7, T8, T21)
- `POST/…` de plataforma para **criar, suspender, reativar** tenant e **registrar e verificar domínio** (`pending`/7 dias → `verified` → `removed`), com MFA recente, `platform_audit_log`, `verified_by` e `NOTIFY`; convite do primeiro `TenantOwner` pelo operador.
- **Aceite:** só `PlatformOperator` com MFA recente executa; `TenantOwner` pede domínio mas não verifica; suspender gera NOTIFY e, em ≤ 1 s, o host dá 404 na instância 2; reativar volta a servir em ≤ 60 s sem NOTIFY; hostname duplicado em dois tenants → 409; `pending` com 7 dias expira; homóglifo misto no cadastro rejeitado; segunda migration (aditiva, se houver) validada **a partir de um banco migrado com a 0001** com dados de A e B; toda ação tem linha em `platform_audit_log`.

### S6 — Membros e convites (destacável como F2-01b)
- Convidar/aceitar/revogar (`tenant_invitation`), alterar papel, desativar membro; limite de 20 convites pendentes por tenant.
- **Aceite:** convite expirado/usado/revogado → mesmo erro `INVITATION_INVALID`; aceitar com e-mail diferente do convidado falha; convite confirma o e-mail e **não** cria membership em conta preexistente sem login com e-mail confirmado (anti-sequestro); o convite 21 pendente → 422; owner de A não convida para B; último owner não é removido nem rebaixado; todas as mudanças geram `audit_log`; resposta idêntica para convidar e-mail existente e inexistente (T11); **convite para conta nova: define a senha pela política, e-mail confirmado pelo token, e falha entre criar a conta e aceitar é idempotente (repetir o link termina o aceite)**.

### S7 — E2E, revisão de segurança e documentos
- Harness Playwright com `*.plataforma.test` apontando para `127.0.0.1` por `--host-resolver-rules="MAP *.plataforma.test 127.0.0.1"` e **TLS local** (CA de teste gerada pelo setup), de modo que `__Host-`/`Secure` funcionem como em produção; **admin e API em `*.plataforma.test`** (`admin`, `api`) e **lojas em `*.lojas.test`** (`loja-a`, `loja-b`), outro domínio registrável; mais um caso **same-site hostil** (outro subdomínio de `plataforma.test`, ex.: `evil.plataforma.test`) cujas mutações **devem ser negadas** pela camada 2 do CSRF (allowlist exata de `Origin`).
- Atualizar `docs/34`, `docs/21`, `docs/06`, `docs/07`, `docs/11` (emendas do ADR), relatório com comandos e resultados.
- **Aceite:** matriz abaixo verde no CI; **link vindo de e-mail (navegação cross-site) abre o SPA e a sessão funciona depois do carregamento com `SameSite=Strict`**; revisão independente de segurança APPROVE; só então `docs/34` marca "Impl.".

### S8 — Job de retenção com relatório
- Job agendado que conecta como `catalog_app` e usa **`SET LOCAL ROLE catalog_retention` dentro da transação** (`SET ROLE` de sessão não funciona no pooler), com `tenant.offboarded_at` e as políticas de `DELETE` e `UPDATE (actor_user_id)` do ADR (e) (exclui/trunca/anonimiza conforme os prazos que o proprietário decidir na Q1), `platform_audit_log` por execução com contagens; teste em staging.
- **Dono e prazo:** Backend; **antes do go-live de produção** da F2 (bloqueia produção, não o merge de S0–S7). Sem decisão de Q1 usa-se a tabela proposta no ADR como padrão configurável.
- **Aceite:** linha mais antiga que o prazo some, mais nova permanece; `catalog_app` continua sem DELETE em `audit_log`; execução gera relatório; falha do job não apaga nada parcial (transação por lote).

## Matriz de testes (T1–T6, T11, T17, T18, T21, T22)
U = unidade, I = integração (PostgreSQL real, `catalog_app`, direto e via PgBouncer), E = E2E (Playwright, `*.plataforma.test` com TLS).

| Ameaça | Cenário | U | I | E |
|---|---|---|---|---|
| T1 host desconhecido | Inexistente, `pending`, `removed`, suspenso → mesmo 404 | resolver com repositório falso (S2) | status/corpo/cabeçalhos idênticos, mesmo caminho e nº de consultas (S2) | `x.plataforma.test` não cai em A (S7) |
| T2 `X-Forwarded-Host` | Forjado não muda tenant | cabeçalho ignorado (S2) | forjado ao host de A continua A (S2) | idem (S7) |
| T3 variação de host | Maiúsculas, porta, ponto, IDN; rejeitar lista/`@`/`#`/controle | tabela completa (S2) | `400 HOST_INVALID` (S2) | — |
| T4 BOLA | Membro de A lê/edita B por id/lista; `members/{userId}` | autorização e filtro (S4) | 404 idêntico em status/corpo/`Content-Type` e mesmo caminho/nº de consultas; INSERT cross-tenant falha; RLS e aplicação barram sozinhas (S1/S4) | sessão de A em recurso de B → 404 (S7) |
| T5 `tenantId` no corpo | Ignorado | reflexão: DTOs sem `tenantId`/`role` (S4) | corpo, query, rota e `X-Tenant-Id` de B não mudam o escopo (S4) | — |
| T6 cache | Mesmo slug em dois tenants | chave com tenant+host+versão (S2) | duas lojas, cache quente, respostas distintas (S2) | aquecer A e B e comparar (S7) |
| T11 enumeração | Mesma resposta inexistente × sem permissão; login, reset, convite iguais | mapeamento de erros (S0/S4) | status/corpo/cabeçalhos e caminho iguais (S3/S4/S5a/S6) | — |
| T17 cookie | `__Host-`, host-only, `Secure`, `HttpOnly`, Strict; cookie de A não vai a B; 2º fator idem | opções (S3) | `Set-Cookie` cru sem `Domain` (S3) | cookie do host da API não vai a `loja-b` nem aparece em `document.cookie`; link de e-mail funciona (S7) |
| T18 CORS/CSRF | Allowlist exata; `Origin: null` negado; mutação e login sem token negados | política e decisão de `Origin`/`Sec-Fetch-Site` (S3) | `Origin` de outro tenant sem ACAO e 403; sem `X-XSRF-TOKEN` → 403 (S3) | `fetch` com credenciais de origem não permitida é bloqueado; permitida funciona (S7) |
| T21 abuso | Rate limit, lockout (inclusive inexistente), rajada de hosts | limitador/backoff (S3) | 429 com `Retry-After`; ≤ 60 consultas/1.000 hosts; bloqueio entre instâncias (S2/S3) | — |
| T22 operador | Sem rastro proibido; MFA obrigatório; grant com aceite | decisão de grant, MFA recente, `CHECK`s (S5b) | owner-em-A sem grant em B → 404; auditoria por leitura; grant revogado nega na próxima requisição (S5b) | fluxo de operador com TOTP (S7; se inviável, lacuna registrada) |

Complementares: T13 (S0), T15 (S1/S4), T7/T8 (S5c), checagem de papel/Neon (S1), retenção (S8).

## Riscos
| # | Risco | Mitigação |
|---|---|---|
| R1 | Papel do Neon com `BYPASSRLS` desliga a RLS sem aviso | `CREATE ROLE` por SQL, checagem no startup/ready, smoke no Neon pooled (S1) |
| R2 | Teste de RLS como superusuário prova nada | Fixture com `catalog_app`; teste que falha se superusuário |
| R3 | `SET` de sessão vaza pelo pool/PgBouncer | `set_config(…, true)`, falha fechada, teste de pool direto e via PgBouncer |
| R4 | `LISTEN/NOTIFY` não passa pelo pooler e pode manter o compute ativo (custo) | Conexão direta; fallback por polling de `change_seq`; TTL 60 s como teto; **verificar** custo |
| R5 | Custo do `set_config` por transação | Medir em S1; critério de reversão numérico |
| R6 | Rate limit em memória é por máquina | Lockout por conta/identificador no banco |
| R7 | Sem provedor de e-mail | Porta falsa; produção bloqueada (Q5) |
| R8 | Sem domínio da plataforma | Testar com `*.plataforma.test`; plano B do ADR §g |
| R9 | Escopo grande | 11 fatias pequenas; S6 destacável; S8 não bloqueia merge |
| R10 | Homóglifos e *squatting* de hostname | Um script por rótulo, lista de bloqueio, `pending` expira em 7 dias |
| R11 | Data Protection sem proteção em repouso | Chave-mestra no secret do Fly, por ambiente; teste de ticket entre ambientes |
| R12 | Preview apontando para banco de produção | `CATALOG_ENV` falha fechado; bancos e chaves por ambiente |
| R13 | Ticket copiado sobrevive ao logout (B3 [A]) | Expiração curta de operador, HttpOnly, "sair de todos"; reavaliar tabela de sessões no F3 |
| R15 | `pg_notify` emitido via conexão pooled pode não ser entregue | Spike no S1/S2; fallback: escrita por conexão direta ou `change_seq` com polling de 10 s (aceites ≤ 10 s) |
| R14 | Dependência do F2-01 em decisões não tomadas (Q3, Q9) | Aceites usam padrões do ADR; produção bloqueada |

## Definição de pronto do cartão
Fatias S0–S7 integradas; matriz verde com comandos e resultados no PR; smoke de RLS no Neon pooled executado (ou a lacuna aprovada por escrito); revisão independente de segurança APPROVE; ADR-0003 aceito; `docs/34` atualizado só com o comprovado; S8 pronto antes da produção; produção bloqueada até Q1, Q3, Q5, Q6 e Q9 respondidas e a ciência de T-3 registrada; **Q8 e Q10 bloqueiam staging/cookies**. Não marcar o cartão `done` sem PR integrado e evidências (`backlog-board-operations`).
