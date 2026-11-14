# 36 — Plano de implementação do F2-01: Tenant, membership, auth e middleware de autorização

**Status:** plano proposto; depende da aprovação do ADR-0003 (`docs/35-adr-0003-auth-sessao-tenant-f2.md`). Nada aqui está implementado.
**Cartão:** F2-01 (Backend, depende de F0-05, aceite no backlog: "casos cross-tenant"). **Branch por PR:** `feat/F2-01-<fatia>`.
**Base:** `docs/34` (T1–T23), `docs/10` (matriz), `AGENTS.md`. Revisão independente e especialista de segurança são obrigatórios em auth e tenancy.

## Objetivo
Entregar, na API .NET 10, a base de identidade e isolamento sobre a qual F2-02 em diante constroem: login seguro, papéis, resolução de tenant por host verificado, contexto de tenant confiável, RLS e auditoria. Ao final, existe **um endpoint de prova** (`GET /api/v1/tenant/members`) que exercita todo o caminho e permite os testes cross-tenant sem esperar o catálogo.

## O que NÃO entra
- Catálogo, categorias, produtos, uploads, branding editável, estoque, pedidos, pagamentos (F2-03 a F3).
- Painel/UI do admin e qualquer tela. A prova é por API, testes e um harness mínimo de E2E.
- Mudança no storefront (a integração `proxy.ts` ↔ API é F2-06); apenas o endpoint de resolução e seu contrato.
- Automação de domínio (Vercel/DNS/TLS): verificação continua manual por operador (F4 automatiza).
- Provisionamento de Fly/Neon/Vercel, deploy e domínio da plataforma. O F2-01 roda local e no CI (Testcontainers).
- Provedor de e-mail real (porta `IEmailSender` com implementação falsa), SSO/OIDC, passkeys, break-glass.

## Pré-requisito conflitante com o backlog (decidir antes de começar)
O F2-02 ("PostgreSQL, migrations, constraints, seeds de teste", Testcontainers) **depende** do F2-01, mas o F2-01 já precisa de PostgreSQL, EF migrations e Testcontainers. Proposta: o F2-01 cria só o mínimo de infraestrutura de banco para as tabelas de tenancy/identidade (fatias S0–S1) e o F2-02 passa a cobrir o restante da base de dados (seeds A/B ampliados, ensaio de rollback/restauração, constraints do catálogo). **Pergunta ao orquestrador/proprietário:** manter a dependência como está ou inverter/dividir. Não alterei `backlog/data.json`.

## Decisões do ADR que travam o início
Q4 (RLS) e Q7 (`/api/v1`, Serilog) para S0–S1; Q6 (domínio) e Q5 (e-mail) **não** bloqueiam o código, só a produção. Se o ADR vier com decisão diferente, as fatias afetadas (S1, S4) são revistas.

## Fatias (cada uma = 1 PR pequeno, revisável em uma sessão)
Ordem recomendada: S0 → S1 → S2 → S3 → S4 → S5 → S6 → S7. S2 e S3 podem ir em paralelo depois de S1; S4 exige S2 e S3.

### S0 — Esqueleto da solução, erros, health, CI (sem banco ainda)
- `services/api/` com `global.json`, `Directory.Build.props/Packages.props`, 4 projetos + 2 de teste (ADR §f).
- `Result`/`AppError`/`ErrorKind`, `ResultHttpMapper`, `ErrorCodes` central, `IExceptionHandler` (500 genérico + `traceId`), ProblemDetails com `errorCode/traceId/fieldErrors`.
- `GET /health/live` e `/health/ready` (ready ainda só "vivo"), logs JSON Serilog com redação, OpenAPI exportado para `openapi/catalog-v1.json` e comparado no CI, versão `/api/v1`.
- Job de CI `api`: `dotnet restore/build/test` com `--warnaserror`, verificação do diff de OpenAPI, varredura de segredo.
- **Aceite:** build e testes verdes no CI; `/health/live` responde 200; exceção forçada em endpoint de teste devolve ProblemDetails 500 **sem** stack e com `traceId`; teste de redação (sentinelas `email`, `Authorization`, `Cookie` não aparecem na saída); OpenAPI gerado idêntico ao commitado; tabela erro→HTTP coberta por teste de contrato (T13).
- **Rollback:** reverter o PR (nada em produção).

### S1 — Banco e migrations de tenancy/identidade + RLS (expand)
- Fixture Testcontainers PostgreSQL real (versão fixada) que cria `catalog_migrator` e `catalog_app` (NOSUPERUSER, NOBYPASSRLS); conexão de teste **como `catalog_app`**.
- Migration inicial aditiva: `tenant`, `tenant_domain`, `app_user` (+ tabelas do Identity), `tenant_membership`, `tenant_invitation`, `platform_access_grant`, `audit_log`, `auth_event`, `data_protection_key`, com as constraints do ADR (unicidade parcial de hostname, um primário, checks de papel/status, FK compostas onde houver filho de tenant).
- RLS `ENABLE` + `FORCE` e políticas de `tenant_membership`, `tenant_invitation`, `platform_access_grant`, `audit_log` (append-only com `REVOKE`), funções `app.current_tenant_id()/current_user_id()`.
- `ITenantUnitOfWork` (`set_config(..., true)` na abertura da transação) e guarda contra uso fora de transação.
- Seeds de teste: tenants A e B com **o mesmo slug de membro/usuários similares** e dados paralelos, para revelar filtro incorreto (`docs/10`, "Dados").
- **Aceite:** migration aplica em banco vazio e em banco do estado anterior (hoje: nenhum; o teste de "migrar a partir de banco antigo" passa a valer a partir de S5 quando houver segunda migration); `SELECT` com contexto A só vê A, B só vê B, sem contexto 0 linhas; `INSERT` cross-tenant falha no banco (T4/T15); teste de poluição de pool (`Maximum Pool Size=1`, 200 requisições alternadas) sem vazamento; teste de arquitetura "toda tabela com `tenant_id` tem RLS ativa+forçada+política"; teste que falha se a conexão for superusuária/BYPASSRLS; `audit_log` rejeita `UPDATE/DELETE`.
- **Rollback:** migration reversível por script (down) em staging/local; RLS desligável por migration separada (ADR §d).

### S2 — Normalização de host e resolução de tenant (público)
- `HostNormalizer` puro no Domain (tabela de entradas do T3); `TenantResolver` com cache (TTL ≤60 s, negativo ≤30 s, limite de entradas), purge por `LISTEN/NOTIFY` entre instâncias, rate limit.
- `GET /api/v1/public/site` (resolve por `X-Catalog-Host` + `X-Service-Key`), resposta mínima: `tenantId` opaco do ponto de vista do chamador, `slug`, `status` público, `publicationVersion`.
- Chave de serviço: `service_client` por ambiente com hash SHA-256 e duas chaves ativas (rotação). *(tabela adicional da fatia; registrar no PR)*
- **Aceite:** unidade: tabela host→tenant/rejeição (`Loja.Exemplo.com.`, `a.com:443`, `xn--` válido, `a.com, b.com`, `a.com@evil`, `a.com#x`, controle, vazio, longo) (T3); integração: desconhecido, `pending`, `removed`, tenant `suspended` e `offboarding` devolvem **corpo, status e cabeçalhos idênticos** (T1); `X-Forwarded-Host`/`Forwarded` forjados não mudam o tenant (T2); sem/errada `X-Service-Key` → 401; suspender domínio com cache quente: próxima requisição já dá 404 (purge) e, com o NOTIFY desligado de propósito, no máximo em 60 s (T21/ADR §c); rajada de 1.000 Hosts aleatórios gera no máximo N consultas ao banco (N definido pelo teto do cache/rate limit, medido no teste); dois tenants com mesmo slug de membro não se misturam na chave de cache (T6).
- **Rollback:** feature desligável por configuração; API pública sem consumidor até F2-06.

### S3 — Sessão, login e proteções (T17, T18, T21)
- Identity core, hasher, política de senha, login/logout, cookie `__Host-cat.sid` (flags do ADR), expiração e revalidação por `SecurityStamp` a 1 min, endpoint de CSRF, middleware de `Origin`/`Sec-Fetch-Site`, CORS por allowlist, `Cache-Control: private, no-store` em respostas autenticadas, rate limit por IP+rota e lockout por conta, `auth_event`.
- Comando de CLI para criar o primeiro usuário/operador **fora** da API.
- **Aceite:** login correto → `Set-Cookie` com `__Host-`, `Secure`, `HttpOnly`, `SameSite=Strict`, sem `Domain` (asserção sobre o cabeçalho cru); credencial errada e usuário inexistente → mesma resposta e latência aproximada (T11/T21); 5 falhas bloqueiam a conta e o bloqueio vale entre duas instâncias da API; 6ª requisição acima do limite → 429 com `Retry-After`; sessão ociosa/absoluta expira; troca de senha invalida sessão antiga em ≤1 min; mutação sem `X-XSRF-TOKEN` → 403 `CSRF_INVALID`; `Origin` fora da allowlist → 403 `ORIGIN_NOT_ALLOWED` e preflight sem `Access-Control-Allow-*`; allowlist nunca contém `*` (teste de configuração) (T17/T18/T21).
- **Rollback:** feature desligável; sem usuários de produção até o fim do plano.

### S4 — Contexto de tenant e autorização (T4, T5, T11)
- Claim `active_tenant`, `POST /api/v1/session/tenant`, `TenantContextMiddleware` (membership/tenant ativos, cache ≤60 s), políticas por permissão, papéis `owner/editor`, `GET /api/v1/tenant/members` (prova), `ITenantUnitOfWork` ligado ao contexto.
- Invariante "último owner" na aplicação (+ teste de concorrência com duas remoções simultâneas).
- **Aceite:** usuário A ativo em A não lê/altera nada de B por id, lista, paginação ou busca (404 idêntico ao inexistente) (T4/T11); `tenantId` no corpo, query ou `X-Tenant-Id` é ignorado e o escopo continua o da sessão (T5); selecionar tenant sem membership → 404 igual ao inexistente; editor chamando gestão de membros → 403 `TENANT_ACCESS_DENIED`; membership desativada ou tenant suspenso → acesso negado em ≤60 s; teste A×B por RLS e por aplicação, **cada um falhando sozinho** (remover o filtro da aplicação em um teste controlado e ver o RLS segurar, e vice-versa) (T15); respostas autenticadas com `Cache-Control: private, no-store`.
- **Rollback:** reverter PR; tabelas permanecem.

### S5 — Reset de senha, MFA e operador de plataforma (T21, T22)
- Reset por e-mail (porta falsa nos testes), MFA TOTP + códigos de recuperação, obrigatoriedade para `platform_role='operator'`, sessão curta e MFA recente para ação sensível, `platform_access_grant` (criar, listar ao owner, expirar, revogar), `audit_log` de toda ação de operador, registro/verificação de `tenant_domain` por operador.
- Segunda migration (aditiva) para qualquer ajuste, validada **a partir da primeira** (teste "banco antigo → novo").
- **Aceite:** reset responde igual para e-mail existente e inexistente; token vale uma vez, expira em 30 min e invalida sessões; operador sem MFA só alcança os endpoints de cadastro de MFA; operador sem `grant` vigente não lê dado de tenant (403/404); com `grant`, cada leitura gera `audit_log` com `actor_kind='operator'`, `tenantId`, ator e ação, e o `TenantOwner` enxerga o acesso (T22); `grant` expira e é revogável; verificar domínio exige MFA recente e grava `verified_by` (T7/T8); nenhuma rota promove usuário a operador.
- **Rollback:** reversível por migration; sem dado de produção.

### S6 — Membros e convites (pode virar F2-01b se estourar)
- Convidar/aceitar/revogar (`tenant_invitation`, token em hash, 72 h, uso único), alterar papel, desativar membro; primeiro `TenantOwner` convidado por operador.
- **Aceite:** convite expirado/usado/revogado falha com mesmo erro; aceitar com e-mail diferente do convidado falha; owner A não convida para B; último owner não é removido nem rebaixado; todas as mudanças geram `audit_log`.

### S7 — Fechamento: E2E, revisão de segurança e documentos
- Harness E2E (Playwright, API + páginas estáticas mínimas em `a.localhost`, `b.localhost`, `admin.localhost`) para os casos que dependem de navegador (cookie, CORS).
- Atualizar `docs/34` (estado T1–T23 conforme o entregue), `docs/21` (ADR-0003 → aceita), `docs/06`/`docs/07` (tabelas novas, `/api/v1`, códigos).
- Revisão independente de segurança sobre o conjunto; relatório com comandos e resultados.
- **Aceite:** todos os testes da matriz abaixo verdes no CI, evidência de execução anexada ao PR, revisão APPROVE do especialista; só então `docs/34` marca "Impl." e o orquestrador atualiza o backlog (`backlog-board-operations`).

## Matriz de testes (T1–T6, T11, T17, T18, T21, T22)
U = unidade, I = integração (PostgreSQL real, conexão `catalog_app`), E = E2E (Playwright, API + hosts `*.localhost`). Fatia entre parênteses.

| Ameaça | Cenário | U | I | E |
|---|---|---|---|---|
| T1 host desconhecido | Host inexistente, `pending`, `removed`, tenant suspenso → mesmo 404 | `HostNormalizer`/resolver com repositório falso (S2) | resposta byte a byte idêntica entre os quatro casos (S2) | dois hosts: A serve, `x.localhost` desconhecido não cai em A (S7) |
| T2 `X-Forwarded-Host` | Forjado não muda tenant | decisão ignora o cabeçalho (S2) | requisição com `X-Forwarded-Host: b.localhost` ao host de A continua A (S2) | idem pelo harness (S7) |
| T3 variação de host | Maiúsculas, porta, ponto final, IDN; rejeitar lista/`@`/`#`/controle | tabela completa de entradas (S2) | `400 HOST_INVALID` na borda (S2) | — |
| T4 BOLA | Membro de A lê/edita recurso de B por id/lista | política de autorização e filtro (S4) | membros de B por id, lista e paginação → 404; INSERT cross-tenant falha no banco; RLS e aplicação cada um barra sozinho (S1/S4) | sessão de A tentando recurso de B → 404 (S7) |
| T5 `tenantId` no corpo | Ignorado | binder/middleware não lê (S4) | corpo, query e `X-Tenant-Id` com id de B não mudam o escopo (S4) | — |
| T6 cache | Mesmo slug em dois tenants não se mistura | geração de chave inclui tenant+host+versão (S2) | dois tenants, mesma chave de negócio, respostas distintas após cache quente (S2) | aquecer A e B e comparar (S7) |
| T11 enumeração | Mesma resposta para inexistente e sem permissão; login e reset sem diferença | mapeamento de erros (S0/S4) | inexistente vs outro tenant: status, corpo e cabeçalhos iguais; login/reset iguais (S3/S4/S5) | — |
| T17 cookie | `__Host-`, host-only, `Secure`, `HttpOnly`, `SameSite=Strict`; cookie de A não vai a B | construção das opções (S3) | `Set-Cookie` cru sem `Domain` (S3) | navegador: cookie emitido pelo host da API não é enviado a `b.localhost` e não aparece em `document.cookie` (S7) |
| T18 CORS/CSRF | Allowlist exata, sem `*` nem reflexão; mutação sem token negada | política (S3) | `Origin` de outro tenant → sem ACAO e 403 em mutação; sem `X-XSRF-TOKEN` → 403 (S3) | `fetch` com credenciais de origem não permitida bloqueado pelo navegador; permitida funciona (S7) |
| T21 abuso | Rate limit, lockout, rajada de hosts, latência semelhante | limitador e backoff (S3) | 429 com `Retry-After`; bloqueio entre instâncias; rajada de hosts não gera consultas ilimitadas (S2/S3) | — |
| T22 operador | Sem rastro proibido; MFA obrigatório | decisão de `grant` e de MFA recente (S5) | leitura de operador gera `audit_log`; sem `grant` negado; owner vê o acesso; sem MFA só cadastra MFA (S5) | fluxo de operador com TOTP (S7, se o harness permitir; senão registrar lacuna) |

Complementares: T13 (S0, redação de log), T15 (S1/S4, RLS), T7/T8 (S5, verificação por operador). Testes de carga leves do `set_config` e do cache em S1/S2.

## Riscos
| # | Risco | Impacto | Mitigação |
|---|---|---|---|
| R1 | Dependência circular F2-01 ↔ F2-02 no backlog | Bloqueio de ordem | Decisão pedida acima; S1 cria só o mínimo |
| R2 | Teste de RLS rodando como superusuário prova nada | Falsa segurança | Fixture cria `catalog_app`; teste que falha se conexão for superusuária |
| R3 | `SET` de sessão vaza pelo pool/PgBouncer | Vazamento cross-tenant | `set_config(..., true)` por transação, falha fechada, teste de poluição de pool |
| R4 | Pooler do Neon e `LISTEN/NOTIFY`/prepared statements | Purge falha ou erro em produção | Listener em conexão direta; verificar documentação do provedor em S1/S2; TTL de 60 s como teto |
| R5 | Custo de latência do `set_config` por transação | Desempenho | Medir em S1; critério de reversão do ADR (d) |
| R6 | Rate limit em memória é por máquina | Limite efetivo maior que o configurado | Lockout por conta no banco; avaliar contador compartilhado se virar problema |
| R7 | Provedor de e-mail inexistente | Reset/convite não saem em produção | Porta falsa; bloquear produção até Q5 |
| R8 | Sem domínio da plataforma (Q6) | `SameSite=Strict` entre admin e API não se confirma | Testar com `*.localhost`; plano B do ADR (g) |
| R9 | Escopo do F2-01 grande para um cartão | Atraso e PRs gigantes | 8 fatias; S6 destacável; nenhuma fatia sem testes |
| R10 | Cadastro de domínio com homóglifos | Takeover/phishing | Regra de script único + lista de bloqueio em S5; revisão do especialista |
| R11 | Dados do Data Protection sem proteção em repouso | Ticket forjável se vazar o banco | Chave de proteção vinda do cofre; teste de configuração; revisão de segurança |
| R12 | Preview apontando para banco de produção | Vazamento (T23) | Configuração falha fechada por `CATALOG_ENV`; bancos e chaves por ambiente |

## Definição de pronto do cartão
Todas as fatias integradas; matriz verde com comandos e resultados no PR; revisão independente (segurança) APPROVE; ADR-0003 aceito pelo proprietário; `docs/34` atualizado só com o que foi comprovado; produção continua bloqueada até Q1, Q3, Q5 e Q6 estarem respondidas. Não marcar o cartão como concluído sem PR integrado e evidências reais (`backlog-board-operations`).
