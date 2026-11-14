# ADR-0003 — Autenticação, sessão, papéis, contexto de tenant, RLS e esqueleto da API (F2)

- **Status:** PROPOSTA (não aprovada; nada aqui está implementado). Revisão 2 (2026-11-14), após a primeira revisão independente de segurança, que aprovou a direção e apontou 7 bloqueadores (B1–B7) e 12 itens importantes (I1–I12), todos tratados abaixo.
- **Data:** 2026-11-14
- **Autor:** Claude (Tech Lead / Arquiteto)
- **Revisor técnico:** agente de segurança independente (1ª rodada: não aprovou a forma, aprovou a direção). A revisão 2 precisa de nova rodada.
- **Aprovador:** pendente — proprietário do projeto, no chat da sessão
- **Relaciona-se com:** ADR-0001 e ADR-0002 (`docs/21-adr-inicial.md`), `docs/34` (T1–T23), D-12 de `docs/18`, cartão F2-01, plano `docs/36`.
- **Escopo:** o que o F2-01 precisa e o que ele deixa pronto para F2-02 em diante. Sem catálogo, estoque nem painel.

## Contexto
A F2 introduz a primeira API, o primeiro banco e o primeiro login. Até aqui o storefront lê um `SiteConfig` em arquivo (`docs/34`). O maior risco continua sendo servir ou alterar dados da loja errada (AGENTS.md, invariante 1). Este ADR fecha as decisões de que o F2-01 precisa: autenticação do admin, entrada do tenant no contexto, host público → tenant, RLS, retenção de logs e esqueleto .NET.

Restrições herdadas: .NET 10 LTS, EF Core 10, PostgreSQL (Neon), API no Fly.io, storefront e admin na Vercel (`docs/04`, `docs/12`); tenant nunca vem do corpo (`docs/05`); erros em RFC 9457 com códigos estáveis (`docs/07`); PostgreSQL real nos testes (`docs/10`); sem segredos no repositório.

Convenção: **Decisão** = recomendação a adotar. Valores numéricos de limites e prazos são **parâmetros iniciais configuráveis**, não fatos medidos. Fatos de produto/provedor trazem a fonte; o que não foi confirmado está marcado **verificar**.

### Fontes oficiais consultadas em 2026-11-14
| Fato | Fonte |
|---|---|
| O pooler do Neon é PgBouncer em `pool_mode=transaction`; sem suporte a `SET`/`RESET` de sessão, `LISTEN/NOTIFY`, `PREPARE` SQL, advisory locks de sessão; `SET LOCAL` dentro de transação é o contorno indicado; prepared statements de protocolo são suportados (PgBouncer ≥ 1.22, `max_prepared_statements=1000`); migrations devem usar conexão direta | https://neon.com/docs/connect/connection-pooling |
| Papel padrão do projeto (ex.: `neondb_owner`) e papéis criados no Console/API/CLI são membros de `neon_superuser`, que inclui `BYPASSRLS` (projetos criados após 15/08/2023); papéis criados por `CREATE ROLE` em SQL **não** recebem `neon_superuser` e só têm privilégios básicos | https://neon.com/docs/manage/roles |
| Identity: `PasswordHasherOptions.IterationCount` padrão é 100000 (ASP.NET Core 10); lockout padrão 5 tentativas / 5 min; `RequireConfirmedEmail` padrão `false`; "sair de todos" = `UpdateSecurityStampAsync`; o validador do stamp roda **em intervalos** e o exemplo oficial reduz o intervalo para 1 min | https://learn.microsoft.com/aspnet/core/security/authentication/identity-configuration?view=aspnetcore-10.0 |
| PBKDF2-HMAC-SHA512: 220.000 iterações; PBKDF2-HMAC-SHA256: 600.000; Argon2id mínimo m=19 MiB, t=2, p=1 | https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html |

---

## (a) Autenticação do admin

### Decisão
**ASP.NET Core Identity (núcleo: `AddIdentityCore` + `SignInManager`, sem Identity UI)** com sessão em cookie, hospedado na API, endpoints próprios no padrão Result/ProblemDetails.

| Aspecto | Decisão |
|---|---|
| Armazenamento | Identity/EF Core no mesmo PostgreSQL. `AppUser` de `docs/06` **é** o usuário do Identity (`app_user`); `auth_provider_subject` nulo e reservado para OIDC futuro. |
| Conexão de auth | As tabelas de identidade são acessadas por papel de banco **próprio** `catalog_auth` (segundo `DbContext`/connection string); o papel `catalog_app` (dados de tenant) enxerga de `app_user` só colunas não sensíveis (seção d, I8). |
| Senha (I1) | Mínimo 12 e máximo 256 caracteres após normalização Unicode **NFKC**; sem regras de composição; bloqueio de lista local de senhas comuns e da própria identidade. `PasswordHasherOptions.IterationCount = 220_000` (PBKDF2-HMAC-SHA512 do Identity V3, valor atual da OWASP; o padrão do .NET 10 é 100.000), **configurável**; `SuccessRehashNeeded` faz rehash transparente no login. Argon2id (OWASP: m=19 MiB, t=2, p=1) fica como ADR futuro, pois exige pacote externo. |
| Cookie de sessão | `Set-Cookie: __Host-cat.sid=<ticket>; Path=/; Secure; HttpOnly; SameSite=Strict`, sem `Domain` e sem `Max-Age`. Sem "lembrar de mim". |
| Ticket e Data Protection (I3) | Cookie authentication + Data Protection. Chaves no banco (`data_protection_key`) **cifradas em repouso** com chave-mestra vinda dos **secrets do Fly.io** (destino concreto); **uma chave-mestra e um anel de chaves por ambiente**, incluindo preview (previews nunca leem o anel de produção); `SetApplicationName("catalog-api")` fixo; rotação de chave a cada 90 dias (padrão do framework, configurável). Teste: ticket emitido pela instância 1 é aceito pela 2 e **rejeitado** por outro ambiente. |
| Expiração | Usuário de tenant: ociosidade 2 h deslizante, absoluta 12 h. `PlatformOperator`: ociosidade 15 min, absoluta 8 h e MFA recente (≤ 10 min) para ações de plataforma. A **absoluta** é imposta em `OnValidatePrincipal` comparando `IssuedUtc` com `TimeProvider` (o cookie deslizante sozinho não a garante). |
| Revogação (B3) | **Decisão [A]: aceitar a limitação no F2.** O `SecurityStamp` é **por usuário**: logout apaga o cookie do navegador, mas **não invalida** um ticket copiado até expirar ou até o stamp mudar. "Sair de todos os dispositivos", troca/redefinição de senha, desativar/regenerar MFA e desativar o usuário **rotacionam o stamp**. `SecurityStampValidatorOptions.ValidationInterval = 1 min` (o padrão do framework é bem maior — **verificar** o valor exato no código-fonte do ASP.NET Core 10 no PR S3; a documentação oficial só mostra que ele é periódico e que o exemplo usa 1 min). Aceite: após rotacionar o stamp, o ticket antigo é recusado em **≤ 2 min** (1 min do validador + 1 min do cache de membership); a mudança de membership/tenant/grant limpa o cache na hora por NOTIFY (seção c). Revogar **uma** sessão isolada e listar sessões exigem tabela `user_session` (`session_id` no ticket, checada a cada validação): **fica fora do F2** (alternativa D abaixo), reavaliar no F3. Justificativa: poucos usuários, custo de uma consulta extra por requisição e mais código de segurança; o risco residual (ticket roubado vale até 12 h/8 h) é mitigado por HttpOnly, Strict, expiração curta de operador e "sair de todos". |
| CSRF (B5) | Camada 1: `SameSite=Strict`. Camada 2 (mutações **e** login): aceita **somente** `Sec-Fetch-Site: same-origin`, ou `Origin` **exatamente igual** a uma origem da allowlist; mutação com `Origin: null`, sem `Origin` e sem `Sec-Fetch-Site`, ou `Sec-Fetch-Site: cross-site/same-site` fora da allowlist, é negada (`ORIGIN_NOT_ALLOWED`). Camada 3: token antiforgery em `X-XSRF-TOKEN` (cookie `__Host-cat.csrf`; `GET /api/v1/session/csrf` é anônimo), exigido também no `POST` de login; o token é **regenerado depois do login** e do logout. Mutação por `GET` é proibida. `AllowedHosts` é lista explícita (hosts da API), nunca `*`. |
| Segundo fator (B5) | O cookie intermediário do 2º fator é configurado como `__Host-cat.2fa; Path=/; Secure; HttpOnly; SameSite=Strict`, validade 5 min, e some após o uso. |
| Link de e-mail e Strict | Navegação vinda de e-mail é cross-site: o cookie **não** é enviado na primeira requisição. Por isso páginas de reset/convite/entrada **não dependem de sessão no primeiro carregamento**: o SPA carrega e então chama a API do mesmo site. Teste E2E obrigatório (plano S7). |
| MFA (I2) | TOTP (RFC 6238) com códigos de recuperação. A **chave TOTP é protegida em repouso** (`IPersonalDataProtector`/Data Protection); códigos de recuperação guardados **só como hash**; o time-step já usado é gravado e **não pode ser reaproveitado**; o 2º fator tem **lockout e rate limit próprios** (5 erros → bloqueia 15 min); **desativar ou regenerar** MFA exige senha **e** 2º fator. **Obrigatório para `PlatformOperator`**; sem MFA a sessão só alcança o cadastro de MFA. Bootstrap do operador: a CLI cria a conta e **emite o cadastro de MFA no ato** (QR exibido uma vez no terminal) ou um token de cadastro fora de banda de uso único, nunca por e-mail. MFA do `TenantOwner`: Q2. Passkeys: avaliar depois. |
| Redefinição de senha (B4) | O token do Identity (`DataProtectionTokenProvider`) **não é armazenado**: é um valor protegido, válido por `TokenLifespan = 30 min` (o padrão do framework é 1 dia; **configurar**) e de uso efetivamente único porque a troca de senha rotaciona o stamp ao qual ele está atrelado (verificar no teste). O e-mail é enviado **de forma assíncrona** (fila interna) para que a resposta, o status e a latência sejam iguais exista ou não a conta. O link é montado com a **URL base da configuração**, nunca com o `Host` da requisição. Concluir invalida todas as sessões. |
| Anti-enumeração do login (B4) | Lockout **também por `identifier_hash`** (HMAC-SHA256 do e-mail normalizado com segredo do servidor, tabela `auth_lockout`) para contas **inexistentes**, com a **mesma resposta** (`AUTH_INVALID_CREDENTIALS`, sem informar bloqueio). O hasher roda **nos dois caminhos** (usuário inexistente verifica contra um hash fictício de mesmo custo); teste de unidade confirma que `VerifyHashedPassword` é chamado em ambos. |
| E-mail confirmado (B4) | `SignIn.RequireConfirmedEmail = true`. Aceitar convite **confirma** o e-mail pelo token (prova da caixa postal). Se já existir conta com aquele e-mail, o convite só é aceito por quem **já fez login** nela com e-mail confirmado; nunca anexa membership a uma conta por mera coincidência de e-mail (evita sequestro por convite). |
| Rate limit e bloqueio | Particionado por IP+rota e por conta; lockout do Identity persistido no banco. Parâmetros iniciais: login 10/min por IP; 5 falhas em 15 min → bloqueio de 15 min com backoff; reset 5/h por IP e 3/h por e-mail; convite/MFA 10/h por usuário. Excesso → `429 AUTH_RATE_LIMITED` + `Retry-After`. IP vem só do proxy confiável (Fly: `Fly-Client-IP`). Contadores em memória valem por máquina; a barreira global é o lockout no banco. |
| Eventos e avisos (I11) | `auth_event` sem senha/token/e-mail em texto. **E-mail de aviso** ao usuário em troca de senha, ativação/desativação de MFA e novo papel. Ação sensível (mudar papel, remover membro, desativar MFA) exige **reautenticação por senha** recente (≤ 5 min). |

### Alternativas analisadas
| Opção | Prós | Contras | Veredito |
|---|---|---|---|
| **A. Identity local + cookie** | Sem terceiro no login, sem custo por usuário, controle do modelo, resolve D-12 | Operamos reset, e-mail, MFA, abuso | Escolhida |
| B. OIDC externo | MFA/reset/credencial vazada ficam com o provedor | Custo e plano (não estimados), lock-in, mais um operador de dados sob a LGPD (transferência internacional a verificar), dependência no login | Reavaliar com SSO ou crescimento. `auth_provider_subject` mantém a porta |
| C. JWT próprio | Sem estado | Revogação ruim, tendência a token em JS, reinventa refresh | Rejeitada |
| D. Sessão opaca em tabela (`user_session`) | Revoga e lista sessão individual, logout real | Consulta a mais por validação, mais código crítico | Fora do F2 (decisão B3 [A]); reavaliar no F3 |

### Consequências
Reset/convite dependem de provedor de e-mail inexistente: no F2-01 entra `IEmailSender` com implementação falsa; **produção bloqueada** até Q5. O domínio da plataforma (Q6) é pré-requisito do desenho de cookie.

---

## (b) Papéis, membership e contexto de tenant

### Papéis
| Papel | Escopo | Onde fica | Pode (resumo) |
|---|---|---|---|
| `PlatformOperator` | Plataforma | `app_user.platform_role = 'operator'` | Criar/suspender/reativar tenant, registrar e **verificar** domínio, convidar o primeiro `TenantOwner`. **Não lê nem altera dados de tenant** sem grant (abaixo). |
| `TenantOwner` | Um tenant | `tenant_membership.role='owner'` | Tudo do tenant: membros e convites, marca, publicação, pedido de domínio (não verifica), aprovar grants. Último owner não é removido nem rebaixado. |
| `TenantEditor` | Um tenant | `tenant_membership.role='editor'` | Catálogo, conteúdo e uploads. Sem gestão de membros nem domínio. |

Papéis mapeiam a **permissões** (`members.manage`, `catalog.write`, `platform.domains.verify`, …) em tabela estática; endpoints usam políticas por permissão. **`TenantContext.Role` nunca concede permissão de plataforma**: ações de plataforma usam `PlatformContext` separado, derivado de `platform_role` + MFA recente (≤ 10 min). Um operador que também é `owner` do tenant A não ganha nada em B.

### Modelo de dados essencial (snake_case)
| Tabela | Colunas essenciais | Constraints e notas |
|---|---|---|
| `tenant` | `id uuid pk`, `slug`, `display_name`, `status` (`active\|suspended\|offboarding`), `time_zone`, `currency` `BRL`, `created_at` | `unique(lower(slug))`; sem RLS |
| `tenant_domain` | `id`, `tenant_id`, `hostname` (normalizado), `status` (`pending\|verified\|removed`), `is_primary`, `verification_token_hash`, `verification_expires_at`, `verified_at`, `verified_by` | `unique(hostname) where status<>'removed'`; um primário verificado por tenant; check de hostname minúsculo sem `:`, espaço, `@`, `#`; `pending` expira em 7 dias (evita *squatting* de hostname); sem RLS |
| `app_user` | `id`, `email_normalized`, `email_confirmed`, `password_hash`, `security_stamp`, `lockout_end`, `access_failed_count`, `two_factor_enabled`, `totp_key_protected`, `platform_role null`, `auth_provider_subject null`, `status` | `unique(email_normalized)`; sem RLS (identidade global); `catalog_app` lê só `id, email_normalized, status, platform_role` |
| `auth_lockout` | `identifier_hash pk`, `failed_count`, `locked_until` | Contas existentes e inexistentes; sem RLS |
| `tenant_membership` | `tenant_id`, `user_id`, `role` (`owner\|editor`), `status`, `created_at`, `created_by` | `pk(tenant_id,user_id)`; RLS |
| `tenant_invitation` | `id`, `tenant_id`, `email_normalized`, `role`, `token_hash`, `expires_at` (72 h), `accepted_at`, `invited_by` | Uso único; **máx. 20 pendentes por tenant**; RLS; aceite por função `SECURITY DEFINER` (seção d) |
| `platform_access_grant` | `id`, `tenant_id`, `operator_user_id`, `reason`, `scope` (`read\|write`), `emergency bool`, `approved_by_owner_id null`, `starts_at`, `expires_at`, `revoked_at` | **Ver abaixo**; RLS |
| `audit_log` | `id`, `tenant_id`, `actor_user_id`, `actor_kind` (`user\|operator\|system`), `action`, `entity_type`, `entity_id`, `at_utc`, `trace_id`, `metadata_safe jsonb` | Append-only; RLS |
| `platform_audit_log` | `id`, `actor_user_id`, `action`, `target_tenant_id null`, `at_utc`, `trace_id`, `metadata_safe` | Ações de plataforma sem tenant (criar tenant, verificar domínio, grant de emergência); tabela e política próprias (seção d) |
| `auth_event` | `id`, `at_utc`, `user_id null`, `identifier_hash`, `kind`, `ip`, `trace_id` | Sem RLS; só operador lê |
| `service_client` | `id`, `name`, `environment`, `key_hash_1`, `key_hash_2 null`, `status`, `rotated_at` | Chave de serviço do storefront (seção c); sem RLS |
| `data_protection_key` | `friendly_name`, `xml` | Cifrado em repouso |

### Grants do operador (B6, corrige contradição anterior)
- **Grant normal** exige **aceite do `TenantOwner`** (`approved_by_owner_id` preenchido) antes de valer. `scope=read` por padrão; **`write` sempre exige aceite do owner e nunca é auto-grant**.
- **Auto-grant de emergência** (`emergency=true`): só `read`, **≤ 1 h**, com motivo obrigatório, **notificação imediata ao owner** (e-mail + registro visível), alerta interno e linha em `platform_audit_log`. Existência dessa válvula é a Q9.
- `CHECK (expires_at - starts_at <= interval '4 hours')` e `CHECK (NOT emergency OR (scope='read' AND expires_at - starts_at <= interval '1 hour' AND approved_by_owner_id IS NULL))`; `CHECK (scope='read' OR approved_by_owner_id IS NOT NULL)`.
- O `active_tenant` do operador carrega `grant_id`; o middleware **revalida o grant a cada requisição, sem cache** (consulta por chave primária). Grant expirado, revogado ou de outro tenant → `404`.
- Teste obrigatório: operador que é `owner` em A e **sem grant** em B recebe `404` em B.
- Operação em produção e quem opera: Q3.

### Como o tenant entra no contexto (NUNCA do corpo)
1. O ticket identifica o **usuário**. O tenant ativo é o claim `active_tenant`, gravado pelo **servidor**: automático com uma só membership; senão `POST /api/v1/session/tenant`, cujo corpo traz um id **só para ser validado** contra as memberships (sem membership → `404`, igual ao inexistente).
2. A cada requisição o `TenantContextMiddleware` confirma `tenant.status='active'` e `tenant_membership.status='active'` (cache ≤ 60 s, purgado por NOTIFY) e monta `TenantContext{TenantId,UserId,Role}` com o **papel da membership**, não do claim. Cabeçalho `X-Tenant-Id`, `tenantId` no corpo/query/rota **nunca** definem escopo: são ignorados e, nos testes, falham (T5). **DTOs de entrada não têm `tenantId` nem `role`** (teste por reflexão sobre os tipos de request).
3. Operador: sem tenant por padrão; só com grant vigente (acima). Cada requisição grava `audit_log` (`actor_kind='operator'`). Sem impersonação.
4. Rotas públicas: tenant do hostname verificado (seção c).
5. Acesso por id: sempre `WHERE tenant_id=@ctx AND id=@id`; recurso de outro tenant responde **igual ao inexistente** (404). `403 TENANT_ACCESS_DENIED` só para membro sem permissão.

---

## (c) Resolução de tenant por hostname verificado (T1–T3)

### Decisão
- **Quem informa o host (I4).** O navegador nunca chama a API pública. O servidor do storefront (BFF) usa `X-Service-Key` + `X-Catalog-Host`, onde o host é o **verificado pela Vercel** (cabeçalho que a Vercel entrega, nunca um valor do cliente). A API ignora `X-Forwarded-Host`, `Forwarded` e o próprio `Host` para decidir tenant (T2). Endpoints públicos **reresolvem o tenant por `X-Catalog-Host` a cada chamada** e **não aceitam `tenantId`** em nenhum parâmetro.
- **Chave de serviço (I4).** Uma chave **por ambiente** (`service_client`), guardada como hash SHA-256 com comparação em tempo constante; **duas chaves ativas** para rotação com sobreposição; tentativas inválidas têm rate limit (10/min por IP de origem) e geram alerta; **escopo restrito**: só os endpoints públicos de leitura; **sessão/cookie não é aceita** nesses endpoints e **a chave não é aceita** nos endpoints de admin. `X-Service-Key` é **redigida** dos logs. `X-Catalog-Host` é normalizado e limitado a 253 caracteres antes de qualquer uso, log ou chave de cache.
- **Normalização** em `HostNormalizer` (Domain, função pura): só minúsculas, porta, ponto final e IDN→punycode; rejeita (`400 HOST_INVALID`) lista, vírgula, espaço, `@`, `#`, `/`, `\`, controle e comprimento inválido (T3). Mesma função no cadastro de `tenant_domain` e na chave de cache. Homóglifos no cadastro: um script por rótulo + lista de bloqueio.
- **Resolução.** `JOIN tenant_domain/tenant WHERE hostname=@h AND d.status='verified' AND t.status='active'`. Desconhecido, pendente, removido, suspenso ou offboarding → **a mesma resposta** `404 SITE_NOT_FOUND`, mesmo corpo e cabeçalhos (T1). Sem tenant padrão.
- **Cache** por máquina (`IMemoryCache`): hostname normalizado → `{tenantId, publicationVersion}`; TTL positivo ≤ 60 s, negativo ≤ 30 s; `SizeLimit` de 10.000 entradas. Cache de dados: chave com `tenantId`+hostname+versão (T6).
- **Rate limit (I5).** Particionado por **(`service_client` + host normalizado)** e por `service_client` para misses; **não** por IP (o IP visto é o da Vercel). Orçamento de misses: 60 consultas/min por `service_client`; excedente → `429 RATE_LIMITED`.
- **Purge (I6).** `NOTIFY tenant_changed` na **mesma transação** da mudança, com payload JSON `{"tenantId":"…","hosts":["a.com","www.a.com"]}` (≤ 8 KB; acima disso, `{"tenantId":"…","all":true}`). Dispara em: suspender/reativar tenant, domínio **verificado**, removido, trocado de primário, mudança de membership e criação/revogação/expiração de grant — o purge cobre **também** o cache de membership e de grants. Cada máquina faz `LISTEN`; o TTL de 60 s é o teto se a notificação se perder; reconexão do listener **limpa todo o cache**. **Fato verificado:** `LISTEN/NOTIFY` não funciona no endpoint pooled do Neon, então o listener usa **conexão direta** (fonte na tabela de fontes). **Verificar:** se uma conexão `LISTEN` permanente impede o compute de suspender por inatividade (custo); alternativa registrada: tabela `change_seq` consultada a cada 10 s no lugar do `LISTEN`. Teste: suspender o compute (ou derrubar a conexão) e confirmar que o listener reconecta, esvazia o cache e a suspensão posterior vale em ≤ 60 s.
- **Verificação de domínio** (`pending→verified`): ação de `PlatformOperator` com MFA recente, em `platform_audit_log`, `verified_by` (T7/T8). A verificação automática de F4 deve tratar SSRF e *squatting* (notas em `docs/34`).

### Alternativas
Fallback para loja padrão (rejeitada, ADR-0002); resolver o host só no Next (duplica regra e cache); Redis para o purge (mais um serviço; revisar com 10+ máquinas); tenant por cabeçalho em chamada pública (viola ADR-0002). Compatibilidade com `proxy.ts` (ADR-0002 §4): o segmento de rota por tenant deve derivar do **host verificado devolvido por esta API**, nunca de entrada do cliente.

---

## (d) RLS no PostgreSQL

### Decisão
**SIM, como defesa em profundidade, a partir do F2-01**, nas tabelas de dados de tenant. A aplicação continua obrigada a escopar (`docs/05`). **Allowlist explícita de tabelas isentas** (corrige a regra anterior, que contradizia o modelo): `tenant`, `tenant_domain`, `app_user` e demais tabelas do Identity, `auth_lockout`, `auth_event`, `service_client`, `platform_audit_log`, `data_protection_key`. O teste de arquitetura falha se uma tabela com `tenant_id` fora dessa lista não tiver RLS; a lista só cresce por PR com justificativa.

### Papéis do banco (B1) — achado crítico verificado
No Neon, o papel padrão e os papéis criados no Console/API herdam `neon_superuser`, que inclui **`BYPASSRLS`** (fonte na tabela). Um runtime conectado com esses papéis **ignora toda a RLS**. Logo:
1. `catalog_app` e `catalog_auth` são criados **por SQL**: `CREATE ROLE catalog_app LOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEROLE NOCREATEDB NOREPLICATION` (papéis de SQL não ganham `neon_superuser`). `catalog_migrator` é dono dos objetos; conexão **direta**.
2. **Checagem no startup e em `/health/ready`:** a API **recusa subir** (e o ready falha) se a conexão tiver `rolsuper`, `rolbypassrls` ou `pg_has_role(current_user,'neon_superuser','member')`; consulta `pg_roles`/`pg_auth_members`.
3. `FORCE ROW LEVEL SECURITY` sujeita **também o dono** (`catalog_migrator`). Decisão: **não** criar papel com `BYPASSRLS` (**verificar** se o Neon permite criá-lo; mesmo permitindo, evitamos). Seeds e backfills rodam **por tenant**, como `catalog_app` com `set_config` do tenant; passos de migration que precisam atravessar tenants usam política **explícita** `… TO catalog_migrator USING (true)` presente só nas tabelas que a migration toca, fora do runtime.
4. `ALTER DEFAULT PRIVILEGES` do `catalog_migrator` concede a `catalog_app` só DML nas tabelas novas; `REVOKE ALL … FROM PUBLIC`.
5. **Smoke obrigatório** contra o Neon de staging, no **endpoint pooled**, rodando a suíte de RLS (quando o staging existir; antes disso a lacuna fica registrada no PR). Conexão com `SSL Mode=VerifyFull` (equivalente a `sslmode=verify-full`).
6. Testes de integração conectam como `catalog_app`; um teste falha se a conexão for superusuária ou tiver `BYPASSRLS` (o usuário padrão do contêiner é superusuário).

### Contexto por conexão/pool
`SET` de sessão vaza pelo pool do Npgsql e não funciona no PgBouncer em modo transação do Neon (fonte). Regra: **escopo de transação**, nesta ordem:
```sql
SET TRANSACTION READ ONLY;    -- só quando app.access_mode será 'read' (grant de leitura)
SELECT set_config('app.tenant_id',   @tenant_id::text, true);   -- true = local à transação
SELECT set_config('app.user_id',     @user_id::text,   true);
SELECT set_config('app.access_mode', @mode,            true);   -- 'write' | 'read'
```
- `ITenantUnitOfWork.BeginAsync(TenantContext)` abre a transação e executa isso. Com `EnableRetryOnFailure`, usa-se `strategy.ExecuteAsync(async () => { tx; set_config; … })` (I9): transação manual dentro da estratégia de execução, nunca fora.
- **Falha fechada:** ausente → `NULL` → zero linhas; `INSERT` negado por `WITH CHECK`. Um `DbCommandInterceptor` falha o comando de um `DbContext` de tenant **fora de transação com contexto**; teste prova a falha.
- Parâmetro `uuid`, nunca concatenado, nunca do usuário.
- Npgsql com PgBouncer: prepared statements de protocolo são suportados (fonte); **verificar** a combinação `Max Auto Prepare`/multiplexing recomendada na versão do Npgsql do PR S1.

### Esboço das políticas (predicado com `(SELECT …)` para avaliar uma vez por consulta)
```sql
CREATE FUNCTION app.current_tenant_id() RETURNS uuid LANGUAGE sql STABLE
  AS $$ SELECT NULLIF(current_setting('app.tenant_id', true), '')::uuid $$;
CREATE FUNCTION app.current_user_id() RETURNS uuid LANGUAGE sql STABLE
  AS $$ SELECT NULLIF(current_setting('app.user_id', true), '')::uuid $$;
CREATE FUNCTION app.can_write() RETURNS boolean LANGUAGE sql STABLE
  AS $$ SELECT current_setting('app.access_mode', true) = 'write' $$;

ALTER TABLE tenant_membership ENABLE ROW LEVEL SECURITY;
ALTER TABLE tenant_membership FORCE  ROW LEVEL SECURITY;
CREATE POLICY m_by_tenant ON tenant_membership FOR ALL TO catalog_app
  USING (tenant_id = (SELECT app.current_tenant_id()))
  WITH CHECK (tenant_id = (SELECT app.current_tenant_id()) AND (SELECT app.can_write()));
CREATE POLICY m_own ON tenant_membership FOR SELECT TO catalog_app          -- login lista as próprias
  USING (user_id = (SELECT app.current_user_id()));

ALTER TABLE audit_log ENABLE ROW LEVEL SECURITY;  ALTER TABLE audit_log FORCE ROW LEVEL SECURITY;
CREATE POLICY a_sel ON audit_log FOR SELECT TO catalog_app USING (tenant_id = (SELECT app.current_tenant_id()));
CREATE POLICY a_ins ON audit_log FOR INSERT TO catalog_app WITH CHECK (tenant_id = (SELECT app.current_tenant_id()));
REVOKE UPDATE, DELETE, TRUNCATE ON audit_log FROM catalog_app;              -- append-only

-- grants: o operador enxerga os PRÓPRIOS (B2); o owner enxerga os do tenant
CREATE POLICY g_operator ON platform_access_grant FOR SELECT TO catalog_app USING (operator_user_id = (SELECT app.current_user_id()));
CREATE POLICY g_tenant   ON platform_access_grant FOR ALL    TO catalog_app USING (tenant_id = (SELECT app.current_tenant_id()))
  WITH CHECK (tenant_id = (SELECT app.current_tenant_id()) AND (SELECT app.can_write()));
```
### Caminhos anteriores ao contexto (B2) — cada um com política ou função estreita
| Caminho | Mecanismo |
|---|---|
| Aceitar convite (a pessoa ainda não tem membership) | Função `app.accept_invitation(token_hash bytea, user_id uuid)` `SECURITY DEFINER SET search_path = pg_catalog, public`, dona `catalog_definer` (**NOLOGIN, sem BYPASSRLS**) com políticas explícitas `TO catalog_definer` apenas para `SELECT` do convite por `token_hash` e `INSERT` da membership; `REVOKE EXECUTE … FROM PUBLIC; GRANT EXECUTE … TO catalog_app`. A função valida validade, uso único e e-mail confirmado. |
| Login listando memberships | Política `m_own` (acima) |
| Operador lê seus grants | Política `g_operator` |
| Ações de plataforma sem tenant | `platform_audit_log` com `INSERT` liberado a `catalog_app` e `SELECT` só quando o usuário do contexto é operador (`EXISTS` em `app_user` com `platform_role='operator'`); sem `UPDATE/DELETE` |
| Grant `read` imposto **no banco** | Transação `READ ONLY` + `app.access_mode='read'` + `WITH CHECK (… AND can_write())` em todas as políticas de escrita |
| Retenção e exclusão | Papel `catalog_retention` (I7), seção e |

### Mais regras (I8)
Views sobre tabelas de tenant só com `security_invoker = true`; funções `SECURITY DEFINER` sempre com `SET search_path`; **FK composta** `(tenant_id, id)` em toda tabela filha de entidade de tenant (T4); `catalog_app` não é dono de nada.

### Como testar (obrigatório no PR S1; cada caminho da tabela acima tem teste)
1. Dois tenants, conexão `catalog_app`: A só vê A, B só vê B, sem contexto 0 linhas, INSERT cross-tenant falha.
2. **Poluição de pool:** `Maximum Pool Size=1`, 200 requisições alternando A/B/sem contexto, em paralelo e em sequência; e **contra PgBouncer em modo transação no Testcontainers — obrigatório (I9)**, não opcional.
3. Teste de arquitetura com a allowlist de isentas (I8); conexão não superusuária/BYPASSRLS; startup recusa papel com `neon_superuser`.
4. Comando fora de transação com contexto falha; grant `read` tenta `INSERT` → erro do banco; convite aceito por função estreita não lê convite de outro tenant.
5. Custo do `set_config` medido em S1: critério de reversão = acréscimo de mais de 5 ms por transação no p50 em teste local de 1.000 transações, ou decisão do revisor.

### Alternativas
NÃO (só aplicação), SÓ DEPOIS do catálogo, banco por tenant (ADR-0001) e `SET` de sessão com `RESET` (frágil no pooler) foram rejeitadas. **Recuo:** se o pooler ou a medição inviabilizarem, conexão direta por requisição de tenant ou desligar RLS por migration reversível, mantendo a suíte cross-tenant; exige emenda a este ADR.

---

## (e) Retenção de logs, auditoria e operador

### Prazos propostos — decisão do proprietário com orientação jurídica (Q1)
A LGPD não fixa dias para logs: exige finalidade, necessidade, minimização e eliminação ao fim do tratamento. O Marco Civil (Lei 12.965/2014, art. 15) prevê guarda de registros de acesso a aplicações por 6 meses para provedores constituídos como pessoa jurídica com atividade econômica organizada; **se se aplica à plataforma é ponto jurídico** (não confirmado por fonte oficial nesta revisão — **verificar**). Propostas:

| Dado | Proposta | Justificativa |
|---|---|---|
| Logs operacionais (sem IP/PII, com `tenantId`/`traceId`) | 30 dias | Diagnóstico; minimização |
| Registros de acesso com IP (borda, `auth_event`) | 6 meses com IP completo; depois IP truncado (/24, /64) até 12 meses; depois apagar | Piso do art. 15 se aplicável; abuso; minimização |
| `auth_event` sem IP | 12 meses | Investigar conta comprometida |
| `audit_log` de tenant | Enquanto o tenant existir + 6 meses após offboarding; depois anonimizar `actor_user_id` e apagar | Prestação de contas ao cliente; encerra com o contrato |
| `platform_access_grant`, `platform_audit_log` | 24 meses | Evidência ao cliente e ao jurídico |
| Backups/PITR | O que o plano contratado fornecer; **documentar o prazo efetivo** e reaplicar exclusões após restore (T23) | Depende do plano (`docs/12`) |

**Imutabilidade × retenção (I7):** `audit_log` é append-only para `catalog_app`; a exclusão por prazo é feita só pelo papel `catalog_retention` (NOLOGIN usado por um job), com política `FOR DELETE USING (at_utc < now() - interval '<prazo>')` e **cada execução registrada em `platform_audit_log`** com contagens. `identifier_hash` = **HMAC-SHA256 com segredo do servidor** (não hash simples; resiste a dicionário de e-mails). **Direitos do titular** (acesso, correção, eliminação) e quem é **controlador e quem é operador** de cada dado (plataforma × cliente lojista) são pergunta jurídica ligada à Q1 e a D-15 de `docs/18`. O job de retenção é a fatia S8 do plano.

### Operador autorizado — proposta de papel; a pessoa é decisão humana (Q3)
No máximo 2 contas nominais, criadas por CLI fora da API, MFA obrigatório, sessão curta, grants (seção b). Break-glass fora de escopo (a válvula de emergência é só a leitura de 1 h da seção b, sujeita à Q9). **Quem exerce o papel é decisão do proprietário**; recomendação: só o proprietário no início.

---

## (f) Solução .NET 10, erros, API e observabilidade

### Layout (`docs/04`)
```
services/api/
  global.json  Directory.Build.props  Directory.Packages.props  Catalog.sln
  src/ Catalog.Domain  Catalog.Application  Catalog.Infrastructure  Catalog.Api
  tests/ Catalog.UnitTests  Catalog.IntegrationTests   # WebApplicationFactory + Testcontainers
  openapi/catalog-v1.json
```
`Api → Application → Domain`; `Infrastructure → Application/Domain`. Features: `Tenants`, `Identity`, `Memberships`, `Audit`. Sem MediatR nem repositório genérico. **Testes de tempo usam `FakeTimeProvider`**; o código usa `TimeProvider`, nunca `DateTime.UtcNow`.

### Limites da API (I11)
Kestrel/pipeline: corpo máximo 64 KiB (uploads têm rota própria no F2-05); paginação padrão 50, máximo 200; `RequestTimeout` 15 s; `Limits.MaxRequestHeadersTotalSize` reduzido; `AllowedHosts` explícito; todos configuráveis.

### Result Pattern e ProblemDetails
`Result`/`Result<T>` com `AppError(Code, Message, Kind, FieldErrors?)`; `ResultHttpMapper` central: `Validation→400`, `Unauthenticated→401`, `Forbidden→403`, `NotFound→404`, `Conflict→409`, `BusinessRule→422`, `RateLimited→429`, `Unavailable→503`. Imprevisto: `IExceptionHandler` global → 500 genérico + `traceId`. Entidades EF nunca saem da API.

Códigos estáveis novos (somados a `docs/07`):

| Code | HTTP | Mensagem pública |
|---|---|---|
| AUTH_INVALID_CREDENTIALS | 401 | E-mail ou senha incorretos. |
| AUTH_SESSION_EXPIRED | 401 | Sua sessão expirou. Entre novamente. |
| AUTH_MFA_REQUIRED | 401 | Confirme o segundo fator para continuar. |
| AUTH_REAUTH_REQUIRED | 401 | Confirme sua senha para continuar. |
| AUTH_RATE_LIMITED | 429 | Muitas tentativas. Tente novamente em instantes. |
| RATE_LIMITED | 429 | Muitas solicitações. Tente novamente em instantes. |
| CSRF_INVALID | 403 | Não foi possível confirmar a origem da solicitação. |
| ORIGIN_NOT_ALLOWED | 403 | Origem não permitida. |
| HOST_INVALID | 400 | Endereço do site inválido. |
| SITE_NOT_FOUND | 404 | Site não encontrado. |
| TENANT_ACCESS_DENIED | 403 | Você não tem permissão para esta operação. (só membro sem permissão) |
| TENANT_NOT_FOUND | 404 | Não encontrado. (inclui "sem acesso") |
| LAST_OWNER_REQUIRED | 422 | A loja precisa de ao menos um proprietário. |
| INVITATION_INVALID | 422 | Convite inválido ou expirado. |
| VALIDATION_FAILED | 400 | Confira os campos informados. |
| SERVICE_KEY_INVALID | 401 | Credencial de serviço inválida. |
| INTERNAL_ERROR | 500 | Não foi possível concluir. Tente novamente. |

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
Sem stack, SQL, caminho nem existência de tenant. O domínio `.exemplo` é placeholder até Q6.

### Versionamento e OpenAPI
Prefixo `/api/v1/` (Asp.Versioning); OpenAPI nativo do .NET 10 exportado para `openapi/catalog-v1.json` e comparado no CI com ferramenta de diff de OpenAPI (escolher no PR S0). Tipos do front gerados desse arquivo.

### Health, logs
`/health/live` (sem dependências) e `/health/ready` (banco, migrations e **checagem do papel de banco**, seção d), corpo mínimo. Logs JSON Serilog: `timeUtc, level, traceId, requestId, tenantId, userId, releaseVersion, operation, durationMs`; request logging registra método, **rota templada**, status e duração; nunca corpo, query string, `Authorization`, `Cookie`, `Set-Cookie`, **`X-Service-Key`**, e-mail ou telefone; destructuring policy + enricher de redação, com teste de sentinelas (T13). OpenTelemetry com `traceId` propagado.

---

## (g) Consumo da API, CORS e cookies

### Decisão
- **Storefront:** só o **servidor** Next chama a API (seção c). Nada de cookie de admin nos domínios das lojas.
- **Admin (futuro):** direto na API, sem BFF, cookie HttpOnly. Pré-requisito: admin e API no **mesmo site** (`admin.<domínio>` e `api.<domínio>`; Q6). **Domínios das lojas e de previews nunca ficam sob o domínio registrável do admin/API**; se lojas usarem subdomínios da plataforma (Q8), esse sufixo precisa ser **outro domínio registrável** ou entrar na Public Suffix List, para que `SameSite` e cookies não cruzem lojas (T17).
- **CORS (T18):** negado por padrão; allowlist **exata** (`Cors:AllowedOrigins`, a origem do admin por ambiente), `AllowCredentials` só para elas; sem `*`, sem refletir `Origin`, sem curinga. Preflight de origem fora da lista não recebe `Access-Control-Allow-*`. Previews `*.vercel.app` nunca na allowlist de produção.
- **Cookies (T17):** `__Host-`, `Secure`, `HttpOnly`, `SameSite=Strict`, sem `Domain` (refina o "Lax ou Strict" do `docs/34`). O admin troca o tenant ativo **dentro** da sessão.
- **Cabeçalhos:** `Cache-Control: private, no-store` em respostas autenticadas; HSTS, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `Cross-Origin-Resource-Policy: same-site`; CSP no admin e storefront (`docs/11`).

### Alternativas
| Opção | Veredito |
|---|---|
| **A. Admin direto na API, mesmo site** | Escolhida |
| B. Reescrita same-origin da Vercel | Plano B sem domínio comum; a API vê o IP da Vercel (rate limit por IP perde valor) e exige segredo de borda |
| C. BFF completo para o admin | Segundo backend; reavaliar se precisar agregar chamadas |
| D. Navegador do visitante chama a API pública | Rejeitada na F2 |

---

## Emendas a outros documentos quando este ADR for aceito (I12)
| Documento | Emenda |
|---|---|
| `docs/07` | Prefixo `/api/v1`; rotas públicas por slug (`/api/public/sites/{siteSlug}/…`) passam a resolver por `X-Catalog-Host` com chave de serviço; `/api/admin/*` vira `/api/v1/…` com o tenant da **sessão**; tabela de códigos ganha os novos |
| `docs/11` | MFA de operador passa de "recomendado" a **obrigatório**; revisão e retenção conforme (e) |
| `docs/34` | T17: `SameSite=Strict`; notas de SSRF na verificação automática (F4) em T7/T8/T20 e de *squatting* de hostname em T7/T8 |
| `docs/06` | Tabelas e colunas da seção (b) |
| ADR-0002 §4 | O segmento de rota por tenant do `proxy.ts` deriva do host verificado devolvido por esta API |

## Consequências gerais
- Todo recurso novo: política por permissão, `tenant_id` com FK composta e RLS (ou entrada justificada na allowlist), teste A×B, código estável e OpenAPI. O CI quebra se faltar RLS.
- Produção continua bloqueada até Q1, Q3, Q5, Q6 e a nova revisão de segurança, além do smoke de RLS no Neon pooled.
- **Rollback:** migrations aditivas; desfazer o F2-01 = desligar rotas e manter tabelas vazias; RLS desligável por migration reversível.

## (A) Decisões técnicas a validar na revisão (não são do proprietário)
| # | Decisão | Onde |
|---|---|---|
| T-1 | RLS desde o F2-01 e o recuo descrito | (d); antes "Q4" |
| T-2 | `/api/v1`, Serilog, Asp.Versioning | (f); antes "Q7" |
| T-3 | B3 [A]: sem tabela de sessões no F2 | (a) |
| T-4 | Identity com PBKDF2 220.000 e Argon2id adiado | (a) |
| T-5 | `LISTEN/NOTIFY` em conexão direta, com fallback por polling | (c) |
| T-6 | Papel `catalog_auth` separado e `catalog_definer` para o aceite de convite | (a), (d) |

## (B) Perguntas ao proprietário
| # | Pergunta | Recomendação | Bloqueia |
|---|---|---|---|
| Q1 | Prazos de retenção de (e); jurídico confirma o art. 15 do Marco Civil, direitos do titular e quem é controlador/operador | Adotar a tabela | Produção |
| Q2 | MFA obrigatório também para `TenantOwner`? | Oferecer no F2; exigir a partir da F3 ou com mais de um membro | Política de login |
| Q3 | Quem é o `PlatformOperator`, quantas contas? | Uma conta, o proprietário | Operação |
| Q5 | Provedor de e-mail transacional (reset, convite, avisos) | Escolher antes do staging | Produção |
| Q6 | Domínio da plataforma, com `admin.` e `api.` no mesmo site | Registrar um domínio próprio | Cookie/CORS definitivos |
| Q8 | Lojas terão subdomínio da plataforma ou **só domínio próprio**? | Só domínio próprio no início | Cookies, PSL, TLS |
| Q9 | Aceita o **auto-grant de emergência** (leitura, ≤ 1 h, com notificação ao owner)? | Aceitar | Fluxo de suporte |
| Q10 | Plano e custo do Neon e do Fly (PITR, compute sem suspender, número de máquinas) | Decidir antes do staging; custos não estimados aqui | Staging |

## Evidências
Documentação apenas. Ambiente: SDK .NET 10.0.400, Docker 20.10.22 com daemon respondendo, sem `psql` local. Fontes externas na tabela do início. **Ainda "verificar":** valor padrão exato de `ValidationInterval` no ASP.NET Core 10; se o Neon aceita criar papel `BYPASSRLS` e se `LISTEN` permanente impede suspensão do compute; opções de Npgsql com PgBouncer; garantia de uso único do token de reset por stamp; aplicação do art. 15 do Marco Civil; maturidade de passkeys no Identity do .NET 10.

## Condição de revisão
Rever com SSO, mais de 10 tenants ou NOTIFY instável, se o provedor inviabilizar `set_config` por transação, se a revogação de sessão individual virar requisito, ou após incidente de auth/tenancy. Mudança em RLS ou no modelo de papéis exige novo ADR.
