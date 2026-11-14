# ADR-0003 — Autenticação, sessão, papéis, contexto de tenant, RLS e esqueleto da API (F2)

- **Status:** PROPOSTA (não aprovada; nada aqui está implementado)
- **Data:** 2026-11-14
- **Autor:** Claude (Tech Lead / Arquiteto)
- **Revisor técnico:** pendente — exige agente de segurança independente (AGENTS.md: auth e tenancy)
- **Aprovador:** pendente — proprietário do projeto, no chat da sessão
- **Relaciona-se com:** ADR-0001 e ADR-0002 (`docs/21-adr-inicial.md`), `docs/34-threat-model-tenancy-dominios.md` (T1–T23), decisão D-12 de `docs/18-decisoes-pendentes.md`, cartão F2-01.
- **Escopo:** só o que o F2-01 precisa e o que ele deixa pronto para F2-02 em diante. Sem catálogo, estoque nem painel.

## Contexto
A F2 introduz a primeira API, o primeiro banco e o primeiro login da plataforma. Até aqui nada disso existe: o storefront lê um `SiteConfig` em arquivo (`docs/34`, "O que existe hoje"). O maior risco continua sendo servir ou alterar dados da loja errada (AGENTS.md, invariante 1). Este ADR fecha as decisões que o F2-01 precisa para começar sem retrabalho: como o admin se autentica, como o tenant entra no contexto, como o host público vira tenant, se haverá RLS, quanto tempo guardar logs, e qual é o esqueleto .NET.

Restrições herdadas: .NET 10 LTS, EF Core 10, PostgreSQL (Neon), API em Fly.io, storefront e admin em Vercel (`docs/04`, `docs/12`); tenant nunca vem do corpo (`docs/05`); erros em RFC 9457 com códigos estáveis (`docs/07`); PostgreSQL real nos testes (`docs/10`); sem segredos no repositório (AGENTS.md, invariante 5).

Convenção deste documento: **Decisão** = o que se recomenda adotar; **Pergunta ao proprietário** = decisão de negócio ou jurídica que este ADR não toma. Valores numéricos de limites e prazos são **parâmetros iniciais configuráveis**, não fatos medidos.

---

## (a) Autenticação do admin

### Decisão
**ASP.NET Core Identity (somente o núcleo, `AddIdentityCore` + `SignInManager`, sem Identity UI e sem os endpoints prontos) com sessão em cookie**, hospedado na própria API. Endpoints de auth próprios, no padrão Result/ProblemDetails.

| Aspecto | Decisão |
|---|---|
| Armazenamento | Identity com EF Core no mesmo PostgreSQL. A entidade `AppUser` de `docs/06` **é** o usuário do Identity (`app_user`); `AuthProviderSubject` permanece nulo e reservado para uma futura troca por OIDC. |
| Senha | Mínimo de 12 caracteres, sem regras de composição, bloqueio de senhas comuns (lista local versionada) e da própria identidade (e-mail). Hasher padrão do Identity (PBKDF2); no F2-01 conferir `IterationCount` contra a recomendação vigente da OWASP e subir se estiver abaixo. Nunca guardar ou logar a senha. |
| Cookie de sessão | `Set-Cookie: __Host-cat.sid=<ticket protegido>; Path=/; Secure; HttpOnly; SameSite=Strict` — **sem** `Domain` (host-only, exigência do prefixo `__Host-`) e sem `Max-Age` (cookie de sessão do navegador; a validade real é do ticket no servidor). Sem "lembrar de mim" no F2. |
| Ticket | Cookie authentication do ASP.NET Core com Data Protection. As chaves do Data Protection ficam persistidas no banco (tabela `data_protection_key`) e protegidas em repouso com chave vinda do cofre do provedor, porque a API roda em mais de uma máquina e o ticket tem que valer em todas. |
| Expiração (parâmetros iniciais) | Usuário de tenant: ociosidade 2 h deslizante, absoluta 12 h. `PlatformOperator`: ociosidade 15 min, absoluta 8 h, e MFA recente (≤10 min) para ações sensíveis (habilitar domínio, abrir acesso a tenant). |
| Revogação | `SecurityStamp` do Identity validado a cada 1 min (mesmo teto de 60 s do cache de tenant) e **status da membership revalidado** na mesma janela. Trocar senha, redefinir senha, desativar MFA ou remover membership invalida as sessões em até 1 min. Logout apaga o cookie e rotaciona o stamp daquela sessão. |
| CSRF | Três camadas nas mutações (`POST/PUT/PATCH/DELETE`): (1) `SameSite=Strict`; (2) checagem de `Origin` contra a allowlist e, na falta dele, `Sec-Fetch-Site: same-origin\|same-site`; (3) token antiforgery do ASP.NET Core em cabeçalho `X-XSRF-TOKEN`, obtido por `GET /api/v1/session/csrf` e ligado ao cookie `__Host-cat.csrf`. Falha → `403 CSRF_INVALID` ou `ORIGIN_NOT_ALLOWED`. Mutação por `GET` é proibida. |
| MFA | TOTP (RFC 6238, chave do Identity) + 10 códigos de recuperação de uso único. **Obrigatório para `PlatformOperator`**: sem MFA cadastrado, a sessão só alcança os endpoints de cadastro de MFA. Para `TenantOwner`: oferecido no F2, **obrigatório é pergunta ao proprietário** (Q2). Passkeys/WebAuthn: avaliar depois do F2-01 (o Identity do .NET 10 tem suporte; conferir a maturidade no momento). |
| Redefinição de senha | Fluxo por e-mail: token de uso único gerado pelo Identity, validade 30 min, guardado só como hash, resposta idêntica exista ou não a conta (anti-enumeração, T11/T21), e-mail sem a senha. Concluir invalida todas as sessões. |
| Rate limit e bloqueio | Rate limiter do ASP.NET Core particionado por IP+rota **e** por conta; lockout do Identity por conta (persistido no banco, vale em todas as máquinas). Parâmetros iniciais: login 10/min por IP; 5 falhas em 15 min bloqueiam a conta por 15 min com backoff; reset 5/h por IP e 3/h por e-mail; convite/MFA 10/h por usuário. Excesso → `429 AUTH_RATE_LIMITED` com `Retry-After`. O IP vem só do proxy confiável (Fly: `Fly-Client-IP`); `X-Forwarded-For` de cliente é ignorado. Os contadores em memória valem **por máquina**; o lockout por conta é a barreira global (risco R6 do plano). |
| Eventos de segurança | Tabela `auth_event` (login ok/falha, lockout, reset pedido/concluído, MFA, troca de papel) sem senha, token nem e-mail em texto: usa `user_id` e o hash do identificador tentado. |

### Alternativas analisadas
| Opção | Prós | Contras | Veredito |
|---|---|---|---|
| **A. Identity local + cookie (escolhida)** | Sem terceiro no caminho do login, sem custo por usuário, controle total do modelo `AppUser`/membership, cookie HttpOnly resolve D-12, TOTP e lockout prontos | Nós operamos reset, e-mail, MFA e resposta a abuso; precisa de provedor de e-mail (Q5) | Escolhida: poucos usuários, um stack, menor superfície de integração |
| B. OIDC externo (ex.: provedor gerenciado de identidade) | MFA, reset, detecção de credencial vazada e conformidade ficam com o provedor | Custo por usuário ativo e plano (não estimado aqui), lock-in, mais um operador de dados pessoais sob a LGPD (transferência internacional a verificar), login passa a depender de terceiro, mapeamento externo→membership continua nosso | Reavaliar se o número de usuários crescer ou se um cliente exigir SSO. A coluna `AuthProviderSubject` mantém a porta aberta |
| C. JWT próprio | Sem estado no servidor | Revogação difícil, tendência a guardar token em `localStorage`/JS (XSS rouba sessão), reinventa refresh, rotação e logout | Rejeitada |
| D. Sessão opaca em tabela própria | Revogação trivial | Reimplementa o que o cookie auth + `SecurityStamp` já dão | Rejeitada; reconsiderar só se a revalidação de 1 min não bastar |

### Consequências
Mais código de auth para testar (cobre T17, T18, T21). Reset e convite dependem de um serviço de e-mail ainda inexistente: no F2-01 entra a porta `IEmailSender` com implementação falsa para teste, e **produção fica bloqueada** até o proprietário escolher o provedor (Q5). Domínio da plataforma (Q6) é pré-requisito do desenho de cookie abaixo.

---

## (b) Papéis, membership e como o tenant entra no contexto

### Papéis
| Papel | Escopo | Onde fica | Pode (resumo) |
|---|---|---|---|
| `PlatformOperator` | Plataforma | `app_user.platform_role = 'operator'` (nulo para os demais) | Criar/suspender tenant, registrar e **verificar** domínio (T7/T8), convidar o primeiro `TenantOwner`. **Não lê nem altera dados de tenant** sem um acesso concedido e registrado (T22). |
| `TenantOwner` | Um tenant | `tenant_membership.role = 'owner'` | Tudo do tenant: membros e convites, marca, publicação, pedido de domínio (não verifica). Não pode remover/rebaixar o último owner. |
| `TenantEditor` | Um tenant | `tenant_membership.role = 'editor'` | Catálogo, conteúdo e uploads do tenant. Sem gestão de membros, sem domínio. (Estoque entra na F3; a política `inventory.adjust` é decidida lá.) |

Papéis são mapeados a **permissões** (`members.manage`, `catalog.write`, `platform.domains.verify`, …) por uma tabela estática no código. Endpoints declaram **políticas de autorização** por permissão, nunca `if (role == …)` espalhado. Papéis por tenant em tabela configurável ficam fora do F2.

### Modelo de dados essencial (esquema lógico; nomes físicos em snake_case)
`docs/06` continua sendo a referência das demais entidades. O F2-01 cria:

| Tabela | Colunas essenciais | Constraints e notas |
|---|---|---|
| `tenant` | `id uuid pk`, `slug text`, `display_name`, `status` (`active\|suspended\|offboarding`), `time_zone`, `currency` default `BRL`, `created_at` | `unique(slug)` em minúsculas; sem RLS (consultada antes de existir contexto) |
| `tenant_domain` | `id`, `tenant_id fk`, `hostname text` (normalizado), `status` (`pending\|verified\|removed`), `is_primary`, `verification_token_hash`, `verification_expires_at`, `verified_at`, `verified_by fk app_user`, `created_at` | `unique(hostname) where status <> 'removed'`; `unique(tenant_id) where is_primary and status='verified'`; check `hostname = lower(hostname)` e sem `:`, espaço, `@`, `#`; sem RLS |
| `app_user` | `id`, `email_normalized`, `password_hash`, `security_stamp`, `lockout_end`, `access_failed_count`, `two_factor_enabled`, `platform_role null`, `auth_provider_subject null`, `status` | `unique(email_normalized)`; demais colunas padrão do Identity; sem RLS (identidade é global, `docs/05`) |
| `tenant_membership` | `tenant_id fk`, `user_id fk`, `role` (`owner\|editor`), `status` (`active\|disabled`), `created_at`, `created_by` | `pk(tenant_id, user_id)`; check de `role`; **RLS** (abaixo); índice `(user_id)` |
| `tenant_invitation` | `id`, `tenant_id`, `email_normalized`, `role`, `token_hash`, `expires_at`, `accepted_at`, `invited_by` | token só em hash, validade 72 h, uso único; **RLS** |
| `platform_access_grant` | `id`, `tenant_id`, `operator_user_id`, `reason text`, `scope` (`read\|write`), `starts_at`, `expires_at` (máx. 4 h), `revoked_at` | Concedido por `TenantOwner` **ou**, na falta dele, pelo próprio operador com motivo e alerta ao owner (Q3); todo uso grava `audit_log`; **RLS** |
| `audit_log` | `id`, `tenant_id null`, `actor_user_id`, `actor_kind` (`user\|operator\|system`), `action`, `entity_type`, `entity_id`, `at_utc`, `trace_id`, `metadata_safe jsonb` | Append-only: `REVOKE UPDATE, DELETE`; **RLS** de `INSERT`/`SELECT`; sem segredo nem PII além de ids |
| `auth_event` | `id`, `at_utc`, `user_id null`, `identifier_hash`, `kind`, `ip`, `trace_id` | Sem RLS; acesso só de operador; retenção em (e) |
| `data_protection_key` | `friendly_name`, `xml` | Chaves do ticket (protegidas em repouso) |

Mudanças em `docs/06` quando este ADR for aceito: `tenant_domain` ganha `removed`, `verification_*` e `verified_by`; `tenant_membership` ganha `created_by`; entram `tenant_invitation`, `platform_access_grant`, `auth_event`, `data_protection_key`.

### Como o tenant entra no contexto (NUNCA do corpo)
1. **Sessão do admin.** O ticket do cookie identifica o **usuário**. O tenant ativo é um claim `active_tenant` que o **servidor** grava ao escolher a membership: automático quando o usuário tem uma só, ou por `POST /api/v1/session/tenant` quando tem várias. O corpo desse `POST` só pode conter o id **para ser validado contra as memberships do usuário**; um id sem membership responde `404`, igual ao inexistente (T11).
2. **A cada requisição** o middleware `TenantContextMiddleware` lê o claim, confirma `tenant.status = active` e `tenant_membership.status = active` (cache de 60 s no máximo, mesma janela do stamp) e monta `TenantContext { TenantId, UserId, Role }` com o **papel vindo da membership, não do claim**. Sem membership válida: `401/404`. Cabeçalho `X-Tenant-Id`, campo `tenantId` no corpo, query string ou rota **nunca** definem escopo: se presentes são ignorados e, em ambiente de teste, geram falha (T5).
3. **Operador** não tem tenant ativo por padrão. Para tocar dados de um tenant ele precisa de um `platform_access_grant` vigente; só então o contexto é montado (somente leitura se `scope=read`) e cada requisição grava `audit_log` com `actor_kind='operator'`. Sem impersonação: o ator registrado é sempre o operador.
   *Nota:* `scope=read` autoriza apenas consultas; `scope=write` exige que o `TenantOwner` tenha confirmado o grant (Q3). No F2-01 só `read` é implementado para consultas de membership/auditoria; escrita por operador fica para quando existirem dados de catálogo.
4. **Rotas públicas** (storefront): o tenant sai do hostname verificado (seção c), nunca de slug/id enviado.
5. **Acesso a recurso por id** é sempre `WHERE tenant_id = @ctx AND id = @id` e, quando o recurso é de outro tenant, a resposta é a mesma do inexistente (404). `403 TENANT_ACCESS_DENIED` só aparece quando o usuário **é** membro e falta permissão (ex.: editor chamando gestão de membros).

---

## (c) Resolução de tenant por hostname verificado (T1–T3)

### Decisão
Implementa o ADR-0002 na API.

- **Quem informa o host.** O navegador nunca chama a API pública. O **servidor** do storefront (Next, `proxy.ts`/server components) chama a API com (i) credencial de serviço `X-Service-Key` (segredo só em variável de servidor da Vercel; a API guarda apenas o hash SHA-256 e compara em tempo constante, rotação por duas chaves ativas) e (ii) o host como recebido da Vercel em `X-Catalog-Host`. A API **ignora** `X-Forwarded-Host`, `Forwarded` e o próprio `Host` da requisição para decidir tenant (T2). Sem credencial válida → `401`.
- **Normalização** em função pura `HostNormalizer` no Domain: aceita só minúsculas, porta, ponto final e IDN→punycode; rejeita (`400 HOST_INVALID`) lista de hosts, vírgula, espaço, `@`, `#`, `/`, `\`, caracteres de controle e hosts de comprimento inválido (T3). A mesma função normaliza o cadastro de `tenant_domain` e a chave de cache (um único ponto de verdade). Rejeição de homóglifos mistos no cadastro: política "um script por rótulo" mais lista curta de bloqueio; revisar no PR do cadastro.
- **Resolução:** `SELECT … FROM tenant_domain d JOIN tenant t … WHERE d.hostname = @h AND d.status='verified' AND t.status='active'`. Qualquer outro caso (desconhecido, pendente, removido, tenant suspenso ou em offboarding) devolve **a mesma resposta**: `404 SITE_NOT_FOUND`, mesmo corpo, mesmos cabeçalhos, sem `Retry-After` (T1). Sem fallback e sem tenant padrão em nenhuma configuração.
- **Cache** (`IMemoryCache` por máquina; chave = hostname normalizado → `{tenantId, publicationVersion}`; **TTL positivo ≤ 60 s, negativo ≤ 30 s**, teto de entradas e `SizeLimit` para que Hosts aleatórios não encham a memória; T21). A chave de cache de **dados** deriva sempre de `tenantId` + hostname + versão de publicação (T6); nunca só do hostname nem tag global.
- **Purge ativo.** Suspender tenant, remover/despromover domínio ou trocar o primário: dentro da mesma transação grava a mudança e executa `NOTIFY tenant_domain_changed, '<hostname>'`; cada máquina da API faz `LISTEN` e remove a entrada. O TTL de 60 s é o **limite superior** se a notificação se perder (reconexão do listener recarrega tudo). Isso fecha a lacuna de várias máquinas Fly que um purge local não cobriria. `LISTEN/NOTIFY` não passa por PgBouncer em modo transação: o listener usa conexão **direta/não-pooled** (a verificar no Neon, risco R4).
- **Rate limit** do endpoint de resolução por IP do storefront+host (T21): rajada de Hosts aleatórios não gera consulta ilimitada, porque o cache negativo e o limite absorvem.
- **Verificação de domínio** (`pending→verified`) é ação de `PlatformOperator` com MFA recente, grava `audit_log` e `verified_by` (T7/T8). A prova de controle/HTTPS continua manual na F1 e automatizada na F4 (`docs/05`).

### Alternativas
Fallback para loja padrão (rejeitada no ADR-0002); resolver o host dentro do Next sem a API (duplica a regra e o cache, divide a verdade); cache distribuído (Redis) para o purge (mais um serviço; `LISTEN/NOTIFY` + TTL curto basta nesta escala; reavaliar em 10+ máquinas ou se o NOTIFY falhar nos testes); tenant por cabeçalho em chamada pública (viola ADR-0002).

---

## (d) RLS no PostgreSQL

### Decisão
**SIM, como defesa em profundidade, a partir do F2-01, restrita a tabelas com `tenant_id` de dados do tenant** (`tenant_membership`, `tenant_invitation`, `platform_access_grant`, `audit_log` agora; toda tabela `tenant_id` futura **nasce** com RLS). A aplicação continua obrigada a escopar por tenant: RLS **não** a substitui (`docs/05`). Tabelas de resolução e identidade global (`tenant`, `tenant_domain`, `app_user`, `auth_event`) ficam **fora** de RLS por serem lidas antes de existir contexto; o acesso a elas é por caminhos de código estreitos e testados.

**Por que já agora:** custa pouco antes de existirem dados, e o teste "INSERT/SELECT cross-tenant falha no banco" do T4/T15 fica completo. Depois de haver catálogo, ligar RLS é migração arriscada e cheia de lock.

### Papéis do banco (essencial)
- `catalog_migrator`: dono dos objetos, roda migrations; conexão **direta** (não-pooled) por causa de locks de migration.
- `catalog_app`: papel de runtime, `NOSUPERUSER NOBYPASSRLS`, só DML; **não é dono**. Tabelas com `FORCE ROW LEVEL SECURITY` para que nem o dono contorne por engano.
- Testes de integração conectam como `catalog_app`. **Armadilha:** o usuário padrão do contêiner PostgreSQL é superusuário e ignora RLS; um teste que use esse papel prova nada. O fixture cria `catalog_app` e a suíte tem um teste que falha se a conexão de teste for superusuária ou tiver `BYPASSRLS`.

### Contexto por conexão/pool
Um `SET` de sessão **vaza** quando a conexão volta ao pool (Npgsql) ou é multiplexada (PgBouncer em modo transação, o que o endpoint pooled do Neon usa — **verificar na documentação do provedor no F2-01**). Logo, a regra é **escopo de transação**:

```sql
-- primeira instrução de toda unidade de trabalho com acesso a tenant
SELECT set_config('app.tenant_id', @tenant_id::text, true);  -- true = LOCAL: some no COMMIT/ROLLBACK
SELECT set_config('app.user_id',   @user_id::text,   true);
```

- Toda leitura/escrita de dados de tenant passa por `ITenantUnitOfWork.BeginAsync(TenantContext)`, que abre a transação e executa o `set_config` antes de qualquer coisa. Um `DbTransactionInterceptor`/guarda registra erro se um `DbContext` de tenant executar fora de transação com contexto.
- **Falha fechada:** as funções leem `current_setting('app.tenant_id', true)`; ausente ou vazio vira `NULL`, o predicado é falso e a consulta devolve zero linhas (e `INSERT` é negado pelo `WITH CHECK`). Esquecer o contexto produz tela vazia, não vazamento.
- O valor é sempre passado como parâmetro `uuid` (nunca concatenado) e nunca vem do usuário: é o `TenantContext` já validado.

### Esboço das políticas
```sql
CREATE SCHEMA IF NOT EXISTS app;
CREATE FUNCTION app.current_tenant_id() RETURNS uuid
  LANGUAGE sql STABLE AS $$ SELECT NULLIF(current_setting('app.tenant_id', true), '')::uuid $$;
CREATE FUNCTION app.current_user_id() RETURNS uuid
  LANGUAGE sql STABLE AS $$ SELECT NULLIF(current_setting('app.user_id', true), '')::uuid $$;

ALTER TABLE tenant_membership ENABLE ROW LEVEL SECURITY;
ALTER TABLE tenant_membership FORCE  ROW LEVEL SECURITY;
CREATE POLICY membership_by_tenant ON tenant_membership FOR ALL TO catalog_app
  USING (tenant_id = app.current_tenant_id())
  WITH CHECK (tenant_id = app.current_tenant_id());
-- no login ainda não há tenant ativo: o usuário enxerga as PRÓPRIAS memberships (políticas permissivas somam por OR)
CREATE POLICY membership_own ON tenant_membership FOR SELECT TO catalog_app
  USING (user_id = app.current_user_id());

ALTER TABLE audit_log ENABLE ROW LEVEL SECURITY;
ALTER TABLE audit_log FORCE  ROW LEVEL SECURITY;
CREATE POLICY audit_select ON audit_log FOR SELECT TO catalog_app USING (tenant_id = app.current_tenant_id());
CREATE POLICY audit_insert ON audit_log FOR INSERT TO catalog_app WITH CHECK (tenant_id = app.current_tenant_id());
REVOKE UPDATE, DELETE, TRUNCATE ON audit_log FROM catalog_app;   -- append-only
```
Eventos de plataforma sem tenant (`tenant_id null`) usam um caminho separado, com papel/função próprios e revisão específica; não entram no escopo permissivo acima.

### Como testar (obrigatório no PR que liga RLS)
1. Mesma tabela, dois tenants, conexão `catalog_app`: com contexto A só vê A; com B só vê B; sem contexto vê 0; `INSERT` de linha do tenant B no contexto A falha.
2. **Poluição de pool:** `Maximum Pool Size=1`, 200 requisições alternando A/B/sem-contexto, em paralelo e sequencial; nunca aparece linha do outro. Repetir contra um **PgBouncer em modo transação** no Testcontainers (se a imagem estiver disponível; senão registrar como lacuna).
3. Teste de arquitetura: toda tabela com coluna `tenant_id` tem `relrowsecurity` **e** `relforcerowsecurity` e ao menos uma política (consulta a `pg_class`/`pg_policies`); quebra o CI se uma migration futura esquecer.
4. Conexão de teste não é superusuária nem `BYPASSRLS`.
5. Custo: medir o `set_config` por transação num teste de carga pequeno; critério de reversão se o p95 piorar sem justificativa (risco R5 do plano).

### Alternativas
**NÃO** (só aplicação): mais simples, mas T4/T15 ficam sem rede de segurança e um esquecimento de filtro vira vazamento. **SÓ DEPOIS** do catálogo: mais tarde é mais caro e arriscado (`docs/05` já admite RLS "após testes robustos"; este ADR define esses testes). **Banco por tenant**: rejeitado no ADR-0001. **`SET` de sessão com `RESET` ao devolver**: frágil com PgBouncer e com exceções no meio; rejeitado.

### Condição para recuar
Se a medição ou o PgBouncer do provedor tornarem o `SET LOCAL` inviável, a alternativa é conexão não-pooled por requisição de tenant ou desligar RLS, mantendo a suíte cross-tenant. Qualquer recuo exige emenda a este ADR.

---

## (e) Retenção de logs, auditoria e operador autorizado

### Prazos propostos — decisão do proprietário com orientação jurídica (Q1)
A LGPD não fixa prazo em dias para logs: exige finalidade, necessidade, minimização e eliminação ao fim do tratamento. O Marco Civil da Internet (Lei 12.965/2014, art. 15) prevê guarda de registros de acesso a aplicações por 6 meses por provedores de aplicações constituídos como pessoa jurídica com atividade econômica organizada; **se e como isso se aplica à plataforma é ponto para o jurídico** — o 6 meses abaixo é só o piso conservador. Os prazos são **propostas**:

| Dado | Proposta | Justificativa | 
|---|---|---|
| Logs operacionais da API (sem IP, sem PII, com `tenantId`/`traceId`) | 30 dias | Suporte e diagnóstico; minimização |
| Registros de acesso com IP (borda e `auth_event`) | 6 meses com IP completo; depois IP truncado (/24, /64) até 12 meses; depois apagar | Piso do Marco Civil se aplicável; investigação de abuso; minimização depois |
| `auth_event` sem IP (login, reset, MFA, troca de papel) | 12 meses | Investigar conta comprometida e provar quem fez o quê |
| `audit_log` de tenant (mudanças de catálogo, membros, marca) | Enquanto o tenant existir + 6 meses após offboarding; depois anonimizar `actor_user_id` e apagar | Prestação de contas ao cliente; encerra com o contrato (T23) |
| `platform_access_grant` e ações de operador | 24 meses | Evidência para o cliente e para o jurídico sobre acesso da plataforma |
| Backups/PITR | O que o plano contratado do banco fornecer; **documentar o prazo efetivo** e reaplicar exclusões após restore (T23) | A janela real depende do plano (`docs/12`); não assumir |

Exclusão por rotina agendada com relatório (contagem apagada) e teste em staging. Tudo parametrizado; o que o proprietário decidir substitui esta tabela.

### Operador autorizado — proposta de papel; a pessoa é decisão humana (Q3)
- Papel `PlatformOperator`: **no máximo 2 contas nominais**, nunca compartilhadas, criadas por comando de CLI/seed executado fora da API (sem endpoint público para promover operador), MFA obrigatório, sessão curta (seção a).
- Acesso a dados de tenant só com `platform_access_grant` (motivo, ≤4 h, `read` por padrão), visível ao `TenantOwner` em `GET /api/v1/tenant/access-grants`, sem impersonação (T22).
- Acesso de emergência ("break-glass"): fora do F2-01; se o proprietário quiser, vira ADR separado.
- **Quem exerce o papel é decisão do proprietário** (Q3). Recomendação: iniciar com uma única conta, a do proprietário, até existir segunda pessoa de confiança.

---

## (f) Estrutura da solução .NET 10, erros, API e observabilidade

### Layout (segue `docs/04`)
```
services/api/
  global.json                      # SDK 10.0.x fixado, rollForward latestFeature
  Directory.Build.props            # Nullable, TreatWarningsAsErrors, analisadores
  Directory.Packages.props         # gestão central de pacotes
  Catalog.sln
  src/
    Catalog.Domain/                # entidades, VO, HostNormalizer, ErrorCodes; sem EF/HTTP
    Catalog.Application/           # casos de uso por feature, ports, Result, políticas
    Catalog.Infrastructure/        # EF Core 10, Identity stores, RLS, cache, e-mail, LISTEN/NOTIFY
    Catalog.Api/                   # Minimal APIs por feature, auth, middlewares, mapeamento Result→HTTP
  tests/
    Catalog.UnitTests/
    Catalog.IntegrationTests/      # WebApplicationFactory + Testcontainers PostgreSQL real
  openapi/catalog-v1.json          # contrato versionado, diff no CI
```
Dependências: `Api → Application → Domain`; `Infrastructure → Application/Domain` (docs/04). Features no F2-01: `Tenants`, `Identity`, `Memberships`, `Audit`. Sem MediatR, sem repositório genérico (docs/04); `DbContext` atrás de portas de caso de uso onde há fronteira externa.

### Result Pattern e ProblemDetails
`Result`/`Result<T>` com `AppError(Code, Message, Kind, FieldErrors?)`; `ErrorKind` → HTTP em **uma** função central (`ResultHttpMapper`): `Validation→400`, `Unauthenticated→401`, `Forbidden→403`, `NotFound→404`, `Conflict→409`, `BusinessRule→422`, `RateLimited→429`, `Unavailable→503`. Falha imprevista: `IExceptionHandler` global → 500 com corpo genérico + `traceId`, detalhe só no log (AGENTS.md, invariante 6). Entidades EF nunca saem da API (DTOs).

Códigos estáveis novos (somados à tabela de `docs/07`; cada código existe em um único lugar do código, tem teste de status e mensagem e é listado no OpenAPI):

| Code | HTTP | Mensagem pública |
|---|---|---|
| AUTH_INVALID_CREDENTIALS | 401 | E-mail ou senha incorretos. |
| AUTH_SESSION_EXPIRED | 401 | Sua sessão expirou. Entre novamente. |
| AUTH_MFA_REQUIRED | 401 | Confirme o segundo fator para continuar. |
| AUTH_RATE_LIMITED | 429 | Muitas tentativas. Tente novamente em instantes. |
| CSRF_INVALID | 403 | Não foi possível confirmar a origem da solicitação. |
| ORIGIN_NOT_ALLOWED | 403 | Origem não permitida. |
| HOST_INVALID | 400 | Endereço do site inválido. |
| SITE_NOT_FOUND | 404 | Site não encontrado. |
| TENANT_ACCESS_DENIED | 403 | Você não tem permissão para esta operação. (só para membro sem permissão) |
| TENANT_NOT_FOUND | 404 | Não encontrado. (inclui "sem acesso", anti-enumeração) |
| LAST_OWNER_REQUIRED | 422 | A loja precisa de ao menos um proprietário. |
| VALIDATION_FAILED | 400 | Confira os campos informados. |
| SERVICE_KEY_INVALID | 401 | Credencial de serviço inválida. |
| INTERNAL_ERROR | 500 | Não foi possível concluir. Tente novamente. |

Exemplo de resposta (RFC 9457, `Content-Type: application/problem+json`), erro de validação:
```json
{
  "type": "https://docs.plataforma.exemplo/errors/validation-failed",
  "title": "Dados inválidos",
  "status": 400,
  "detail": "Confira os campos informados.",
  "errorCode": "VALIDATION_FAILED",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
  "fieldErrors": { "email": ["Informe um e-mail válido."] }
}
```
`traceId` é o do W3C trace context; o domínio `.exemplo` segue o placeholder de `docs/07` até existir o domínio real (Q6). Nenhuma resposta contém stack, SQL, caminho de arquivo nem se o tenant "existe".

### Versionamento e OpenAPI
Prefixo **`/api/v1/`** (Asp.Versioning). Isto **emenda** `docs/07`, cujo contrato inicial não tem versão; ao aceitar o ADR atualizar o doc. Mudança incompatível = `/v2` com período de convivência. OpenAPI com o gerador nativo do .NET 10 (`Microsoft.AspNetCore.OpenApi`), arquivo exportado no build para `openapi/catalog-v1.json` e **comparado no CI** (detecção de breaking change por ferramenta de diff de OpenAPI; escolher no PR 1); o front consome tipos gerados desse arquivo (`docs/07`).

### Health, logs, métricas
- `GET /health/live`: processo vivo, **sem** dependências. `GET /health/ready`: banco responde (timeout curto) e migrations esperadas aplicadas; corpo mínimo `{"status":"ready"}`, sem detalhe de versão nem de dependência. Expostos só para o health check do Fly e para operadores; sem dados de tenant.
- Logs JSON estruturados (Serilog) com `timeUtc, level, traceId, requestId, tenantId, userId (guid), releaseVersion, operation, durationMs` (`docs/14`). `tenantId` entra por escopo de log depois do `TenantContextMiddleware`. **Nunca** logar corpo de requisição, query string, cabeçalhos `Authorization/Cookie/Set-Cookie` nem e-mail/telefone: o request logging registra método, **rota templada**, status e duração. Redação em duas camadas: política de destructuring e enricher que mascaram propriedades `email, phone, password, token, authorization, cookie, set-cookie`, mais um teste automatizado com valores sentinela (T13). Não se loga o hostname bruto vindo de fora sem normalizar.
- Métricas e traces com OpenTelemetry (`traceId` propagado do storefront/admin para a API); alarmes ficam com o plano de operação (`docs/14`), fora do F2-01.

---

## (g) Como storefront e admin consomem a API; CORS e cookies

### Decisão
- **Storefront (Next):** só o **servidor** chama a API (`X-Service-Key` + `X-Catalog-Host`, seção c). O navegador do visitante **nunca** fala com a API nem recebe a chave. Funciona como BFF de leitura: o Next monta as páginas e controla o cache de rota por tenant (T16). Cookies de sessão de admin **nunca** são emitidos nos domínios das lojas.
- **Admin (React/Vite) — futuro:** fala **direto** com a API, sem BFF, por cookie `HttpOnly`. Sem token em `localStorage`. Pré-requisito: admin e API no **mesmo site** (mesmo domínio registrável), p.ex. `admin.<domínio-da-plataforma>` e `api.<domínio-da-plataforma>`, de modo que `SameSite=Strict` funcione e o cookie `__Host-cat.sid` (host-only, emitido pelo host da API) seja enviado só ao host da API (T17). O domínio da plataforma é a **pergunta Q6**; sem ele o desenho cai na alternativa abaixo.
- **CORS (T18):** negado por padrão. Allowlist **exata**, configurada (`Cors:AllowedOrigins`, ex.: a origem do admin por ambiente), `AllowCredentials` só para essas origens, **sem `*`, sem refletir `Origin`, sem curinga de subdomínio**. Origens de lojas verificadas só entrariam para endpoints públicos acessados pelo navegador, que **não existem** no F2-01. Preflight de origem fora da lista responde sem `Access-Control-Allow-*`. Preview `*.vercel.app` nunca entra na allowlist de produção; ambientes de preview usam banco/chaves próprios (T23).
- **Cookies (T17):** `__Host-` + `Secure` + `HttpOnly` + `SameSite=Strict`, sem `Domain`; CSRF conforme (a). Cookie de A não é enviado a B porque o host da API é um só e o admin troca o **tenant ativo** dentro da sessão, sem criar cookie por tenant.
- **Cabeçalhos de resposta:** `Cache-Control: private, no-store` em toda resposta autenticada (T16); `Strict-Transport-Security`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `Cross-Origin-Resource-Policy: same-site` na API; CSP no admin e no storefront (`docs/11`).

### Alternativas
| Opção | Prós | Contras | Veredito |
|---|---|---|---|
| **A. Admin direto na API, mesmo site (escolhida)** | Menos peças, cookie fica no host da API, CSRF/CORS testáveis | Exige domínio comum (Q6) e CORS com credenciais | Escolhida |
| B. Admin com reescrita same-origin (a Vercel repassa `/api/*` à API) | Sem CORS para o admin | A API vê o IP da Vercel (rate limit por IP perde valor), precisa de segredo de borda para confiar em IP encaminhado, mais um salto | Plano B se não houver domínio comum |
| C. BFF completo para o admin | Esconde a API do navegador | Segundo backend a operar e testar para pouco ganho agora | Reavaliar se surgir necessidade de agregar chamadas |
| D. Navegador do visitante chama a API pública direto | Menos latência | Exige CORS por loja, expõe a API, enfraquece T2/T18 | Rejeitada na F2 |

---

## Consequências gerais
- Todo recurso novo passa a ter: política de autorização por permissão, `tenant_id` com FK composta e RLS, teste A×B, código de erro estável e entrada no OpenAPI. O CI quebra se uma tabela com `tenant_id` não tiver RLS.
- Mais trabalho no F2-01 (auth, MFA, RLS, resolução com purge) do que "só login", em troca de fechar T1–T6, T11, T17, T18, T21 e T22 antes do primeiro dado de catálogo.
- Produção continua bloqueada até: provedor de e-mail (Q5), domínio da plataforma (Q6), operador definido (Q3), prazos de log decididos (Q1) e revisão de segurança independente.
- **Rollback:** migrations são aditivas (expand); desfazer o F2-01 = desligar a feature/rota e manter as tabelas vazias; RLS pode ser desativada por migration reversível sem perda de dados (`DISABLE ROW LEVEL SECURITY`), deixando o escopo só na aplicação.

## Perguntas abertas ao proprietário
| # | Pergunta | Recomendação | Bloqueia |
|---|---|---|---|
| Q1 | Prazos de retenção da tabela (e). Confirmar com o jurídico a aplicação do art. 15 do Marco Civil à plataforma. | Adotar a tabela proposta | Produção (não o F2-01) |
| Q2 | MFA obrigatório também para `TenantOwner`? | Oferecer no F2; exigir a partir da F3 (estoque) ou quando houver mais de um membro | Política de login |
| Q3 | Quem é o `PlatformOperator`? Quantas contas? O `read`/`write` de operador exige confirmação do owner? | Uma conta (o proprietário); `read` com motivo; `write` só com confirmação do owner | Operação em produção |
| Q4 | Aprova RLS (SIM, a partir do F2-01) e o recuo descrito em (d)? | Aprovar | Slice de RLS do plano |
| Q5 | Qual provedor de e-mail transacional (reset, convite)? Custo e dados pessoais envolvidos. | Escolher antes do staging; no F2-01 usar remetente falso | Reset/convite em produção |
| Q6 | Qual é o domínio da plataforma (admin e API no mesmo site)? | Registrar um domínio próprio para `admin.` e `api.` | Desenho de cookie/CORS definitivo |
| Q7 | Confirma `/api/v1` (emenda a `docs/07`) e Serilog como biblioteca de logs? | Confirmar | PR 1 |

## Evidências
Nenhuma execução própria ainda: este ADR é documentação. Verificado no ambiente de trabalho: SDK .NET 10.0.400 instalado; daemon Docker 20.10 responde (`docker info`); sem `psql` local. Fontes internas: `docs/04`, `05`, `06`, `07`, `10`, `11`, `12`, `14`, `18`, `21`, `23`, `25`, `34`. Itens marcados "verificar" (política de PgBouncer do Neon, `IterationCount` do hasher, suporte a passkeys, `LISTEN/NOTIFY` fora do pooler) são para checar na documentação oficial no PR correspondente, não afirmações deste ADR.

## Condição de revisão
Rever ao aprovar o primeiro cliente com SSO, ao passar de 10 tenants ou 2 máquinas de API com o NOTIFY instável, se o provedor de banco inviabilizar `SET LOCAL`, ou após incidente de auth/tenancy. Mudança na decisão de RLS ou do modelo de papéis exige novo ADR.
