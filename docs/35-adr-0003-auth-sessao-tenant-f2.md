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
| Conexão de auth | As tabelas de identidade são acessadas por papel de banco **próprio** `catalog_auth` (segundo `DbContext`/connection string); o papel `catalog_app` (dados de tenant) **não enxerga `app_user`** (emenda S4 9; antes: só colunas não sensíveis). |
| Senha (I1) | Mínimo 12 e máximo 256 caracteres após normalização Unicode **NFKC**; sem regras de composição; bloqueio de lista local de senhas comuns e da própria identidade. `PasswordHasherOptions.IterationCount = 220_000` (PBKDF2-HMAC-SHA512 do Identity V3, valor atual da OWASP; o padrão do .NET 10 é 100.000), **configurável**; `SuccessRehashNeeded` faz rehash transparente no login. Argon2id (OWASP: m=19 MiB, t=2, p=1) fica como ADR futuro, pois exige pacote externo. |
| Cookie de sessão | `Set-Cookie: __Host-cat.sid=<ticket>; Path=/; Secure; HttpOnly; SameSite=Strict`, sem `Domain` e sem `Max-Age`. Sem "lembrar de mim". |
| Ticket e Data Protection (I3) | Cookie authentication + Data Protection. Chaves no banco (`data_protection_key`) **cifradas em repouso** com chave-mestra vinda dos **secrets do Fly.io** (destino concreto); **uma chave-mestra e um anel de chaves por ambiente**, incluindo preview (previews nunca leem o anel de produção); `SetApplicationName("catalog-api")` fixo; rotação de chave a cada 90 dias (padrão do framework, configurável). Teste: ticket emitido pela instância 1 é aceito pela 2 e **rejeitado** por outro ambiente. |
| Expiração (N3) | Usuário de tenant: ociosidade 2 h deslizante, absoluta 12 h. `PlatformOperator`: ociosidade 15 min, **absoluta 4 h** e MFA recente (≤ 10 min) para ações de plataforma. **Atenção:** o `SecurityStampValidator` **renova o ticket e reinicia `IssuedUtc`**, então comparar `IssuedUtc` nunca dispararia a expiração absoluta. Por isso o login grava o instante de autenticação num claim próprio e **imutável** `auth_start_utc`, copiado em **toda** reemissão do ticket; o `OnValidatePrincipal` compara esse claim com `TimeProvider` e responde `401 AUTH_SESSION_EXPIRED`. O mesmo vale para "MFA recente": claim próprio `mfa_at_utc`, atualizado só por uma verificação de 2º fator. Teste com `FakeTimeProvider`: 13 h de atividade contínua (renovações a cada validação) cai com `AUTH_SESSION_EXPIRED`; operador cai com 4 h 1 min. |
| Revogação (B3) | **Decisão [A]: aceitar a limitação no F2.** O `SecurityStamp` é **por usuário**: logout apaga o cookie do navegador, mas **não invalida** um ticket copiado até expirar ou até o stamp mudar. "Sair de todos os dispositivos", troca/redefinição de senha, desativar/regenerar MFA e desativar o usuário **rotacionam o stamp**. `SecurityStampValidatorOptions.ValidationInterval = 1 min` (o padrão do framework é bem maior — **verificar** o valor exato no código-fonte do ASP.NET Core 10 no PR S3; a documentação oficial só mostra que ele é periódico e que o exemplo usa 1 min). Aceite: após rotacionar o stamp, o ticket antigo é recusado em **≤ 2 min** (1 min do validador + 1 min do cache de membership); a mudança de membership/tenant/grant limpa o cache na hora por NOTIFY (seção c). Revogar **uma** sessão isolada e listar sessões exigem tabela `user_session` (`session_id` no ticket, checada a cada validação): **fica fora do F2** (alternativa D abaixo), reavaliar no F3. Justificativa: poucos usuários, custo de uma consulta extra por requisição e mais código de segurança; o risco residual (ticket roubado vale até 12 h/8 h) é mitigado por HttpOnly, Strict, expiração curta de operador e "sair de todos". |
| CSRF (B5) | Camada 1: `SameSite=Strict`. Camada 2 (mutações **e** login): aceita **somente** `Sec-Fetch-Site: same-origin`, ou `Origin` **exatamente igual** a uma origem da allowlist; mutação com `Origin: null`, sem `Origin` e sem `Sec-Fetch-Site`, ou `Sec-Fetch-Site: cross-site/same-site` fora da allowlist, é negada (`ORIGIN_NOT_ALLOWED`); **`Origin` e `Sec-Fetch-Site` divergentes entre si (ex.: `Origin` da allowlist com `Sec-Fetch-Site: cross-site`) também são negados**. Um subdomínio hostil do mesmo domínio registrável é `same-site`: só a camada 2 (allowlist exata de `Origin`) o barra. Camada 3: token antiforgery em `X-XSRF-TOKEN` (cookie `__Host-cat.csrf`; `GET /api/v1/session/csrf` é anônimo), exigido também no `POST` de login; o token é **regenerado depois do login** e do logout. Mutação por `GET` é proibida. `AllowedHosts` é lista explícita (hosts da API), nunca `*`. |
| Segundo fator (B5) | O cookie intermediário do 2º fator é configurado como `__Host-cat.2fa; Path=/; Secure; HttpOnly; SameSite=Strict`, validade 5 min, e some após o uso. |
| Link de e-mail e Strict | Navegação vinda de e-mail é cross-site: o cookie **não** é enviado na primeira requisição. Por isso páginas de reset/convite/entrada **não dependem de sessão no primeiro carregamento**: o SPA carrega e então chama a API do mesmo site. Teste E2E obrigatório (plano S7). |
| MFA (I2) | TOTP (RFC 6238) com códigos de recuperação. A **chave TOTP é protegida em repouso** (`IPersonalDataProtector`/Data Protection); códigos de recuperação guardados **só como hash**; o time-step já usado é gravado e **não pode ser reaproveitado**; o 2º fator tem **lockout e rate limit próprios** (5 erros → bloqueia 15 min); **desativar ou regenerar** MFA exige senha **e** 2º fator. **Obrigatório para `PlatformOperator`**; sem MFA a sessão só alcança o cadastro de MFA. Bootstrap do operador: a CLI cria a conta (com `email_confirmed=true`) e **emite o cadastro de MFA no ato** (QR exibido uma vez no terminal) ou um token de cadastro fora de banda de uso único, nunca por e-mail. MFA do `TenantOwner`: Q2. Passkeys: avaliar depois. |
| Redefinição de senha (B4) | O token do Identity (`DataProtectionTokenProvider`) **não é armazenado**: é um valor protegido, válido por `TokenLifespan = 30 min` (o padrão do framework é 1 dia; **configurar**) e de uso efetivamente único porque a troca de senha rotaciona o stamp ao qual ele está atrelado (verificar no teste). O e-mail é enviado **de forma assíncrona** (fila interna) para que a resposta, o status e a latência sejam iguais exista ou não a conta. O link é montado com a **URL base da configuração**, nunca com o `Host` da requisição. Concluir invalida todas as sessões. |
| Anti-enumeração do login (B4) | Lockout **também por `identifier_hash`** (HMAC-SHA256 do e-mail normalizado com segredo do servidor, tabela `auth_lockout`) para contas **inexistentes**, com a **mesma resposta** (`AUTH_INVALID_CREDENTIALS`, sem informar bloqueio). O hasher roda **nos dois caminhos** (usuário inexistente verifica contra um hash fictício de mesmo custo); teste de unidade confirma que `VerifyHashedPassword` é chamado em ambos. Com `RequireConfirmedEmail=true` o `PasswordSignInAsync` devolve `NotAllowed` para e-mail não confirmado: isso é **mapeado para o mesmo `AUTH_INVALID_CREDENTIALS`** (nunca revela "e-mail não confirmado"). |
| E-mail confirmado (B4) | `SignIn.RequireConfirmedEmail = true`. Aceitar convite **confirma** o e-mail pelo token (prova da caixa postal). Se já existir conta com aquele e-mail, o convite só é aceito por quem **já fez login** nela com e-mail confirmado; nunca anexa membership a uma conta por mera coincidência de e-mail (evita sequestro por convite). **Convite para conta nova (N2e/N4):** (1) o convidado abre o link, **define a senha** pela política desta seção (12–256, NFKC, lista de comuns) e a conta é criada com e-mail confirmado pelo token, via `catalog_auth`; (2) após o login, o backend chama `accept_invitation` como `catalog_app`. Falha entre (1) e (2) é **idempotente**: repetir o link encontra a conta já confirmada e o convite ainda não consumido. `catalog_auth` **não tem nenhum GRANT em tabelas de tenant** (teste no S1). A CLI do bootstrap do operador cria a conta com `email_confirmed=true`. |
| Rate limit e bloqueio | Particionado por IP+rota e por conta. **Fonte única de lockout (N4):** a tabela `auth_lockout` por `identifier_hash`; o lockout nativo do Identity fica **desligado** (`lockoutOnFailure:false`, `MaxFailedAccessAttempts` alto) para não haver duas contagens divergentes. Parâmetros iniciais: login 10/min por IP; 5 falhas em 15 min → bloqueio de 15 min com backoff; reset 5/h por IP e 3/h por e-mail; convite/MFA 10/h por usuário. Excesso → `429 AUTH_RATE_LIMITED` + `Retry-After`. IP vem só do proxy confiável (Fly: `Fly-Client-IP`). Contadores em memória valem por máquina; a barreira global é o lockout no banco. |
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
| `tenant` | `id uuid pk`, `slug`, `display_name`, `status` (`active\|suspended\|offboarding`), `offboarded_at null`, `time_zone`, `currency` `BRL`, `created_at` | `unique(lower(slug))`; sem RLS |
| `tenant_domain` | `id`, `tenant_id`, `hostname` (normalizado), `status` (`pending\|verified\|removed`), `is_primary`, `verification_token_hash`, `verification_expires_at`, `verified_at`, `verified_by` | `unique(hostname) where status<>'removed'`; um primário verificado por tenant; check de hostname minúsculo sem `:`, espaço, `@`, `#`; `pending` expira em 7 dias (evita *squatting* de hostname); sem RLS |
| `app_user` | `id`, `email_normalized`, `email_confirmed`, `password_hash`, `security_stamp`, `lockout_end`, `access_failed_count`, `two_factor_enabled`, `totp_key_protected`, `platform_role null`, `auth_provider_subject null`, `status` | `unique(email_normalized)`; sem RLS (identidade global); `catalog_app` **não lê nada** de `app_user` (emenda S4 9; a checagem de operador é a função `app.is_platform_operator()`) |
| `auth_lockout` | `identifier_hash pk`, `failed_count`, `locked_until` | Contas existentes e inexistentes; sem RLS |
| `tenant_membership` | `tenant_id`, `user_id`, `role` (`owner\|editor`), `status`, `created_at`, `created_by` | `pk(tenant_id,user_id)`; RLS |
| `tenant_invitation` | `id`, `tenant_id`, `email_normalized`, `role`, `token_hash`, `expires_at` (72 h), `accepted_at`, `invited_by` | Uso único; **máx. 20 pendentes por tenant**; RLS; aceite por função `SECURITY DEFINER` (seção d) |
| `platform_access_grant` | `id`, `tenant_id`, `operator_user_id`, `reason`, `scope` (`read\|write`), `status` (`requested\|approved\|revoked\|expired`), `emergency bool`, `approved_by_owner_id null`, `starts_at`, `expires_at`, `revoked_at` | **Ver abaixo**; RLS; criada só por `app.request_grant` |
| `audit_log` | `id`, `tenant_id`, `actor_user_id`, `actor_kind` (`user\|operator\|system`), `action`, `entity_type`, `entity_id`, `at_utc`, `trace_id`, `metadata_safe jsonb` | Append-only; RLS |
| `platform_audit_log` | `id`, `actor_user_id`, `action`, `target_tenant_id null`, `at_utc`, `trace_id`, `metadata_safe` | Ações de plataforma sem tenant (criar tenant, verificar domínio, grant de emergência); tabela e política próprias (seção d). **A RLS aqui protege contra filtro esquecido, não contra SQL injection** (o injetor roda como o mesmo papel) |
| `auth_event` | `id`, `at_utc`, `user_id null`, `identifier_hash`, `kind`, `ip`, `trace_id` | Sem RLS; só operador lê |
| `service_client` | `id`, `name`, `environment`, `key_hash_1`, `key_hash_2 null`, `status`, `rotated_at` | Chave de serviço do storefront (seção c); sem RLS |
| `data_protection_key` | `friendly_name`, `xml` | Cifrado em repouso |

### Grants do operador (B6, corrige contradição anterior)
- **Grant normal** exige **aceite do `TenantOwner`** (`approved_by_owner_id` preenchido) antes de valer. `scope=read` por padrão; **`write` sempre exige aceite do owner e nunca é auto-grant**.
- **Auto-grant de emergência** (`emergency=true`): só `read`, **≤ 1 h**, com motivo obrigatório, **notificação imediata ao owner** (e-mail + registro visível), alerta interno e linha em `platform_audit_log`. Existência dessa válvula é a Q9.
- **Constraints (N6a):** `CHECK (expires_at - starts_at <= interval '4 hours')`; `CHECK (NOT emergency OR (scope='read' AND expires_at - starts_at <= interval '1 hour' AND approved_by_owner_id IS NULL))`; `CHECK (scope='read' OR approved_by_owner_id IS NOT NULL)`; `CHECK (emergency OR status <> 'approved' OR approved_by_owner_id IS NOT NULL)`; `CHECK (approved_by_owner_id IS NULL OR approved_by_owner_id <> operator_user_id)`; **FK composta** `(tenant_id, approved_by_owner_id) → tenant_membership(tenant_id, user_id)`, com alvo único parcial `unique (tenant_id, user_id) where role='owner'` para só aceitar owner. O middleware **só aceita `status='approved'`** dentro da janela; `requested`, `revoked` e `expired` negam.
- **Criação por função (N2c):** o INSERT direto falharia sob RLS (o operador não tem tenant no contexto). Grant normal e de emergência são criados **somente** por `app.request_grant(tenant_id, scope, reason, minutes, emergency)`, `SECURITY DEFINER SET search_path = pg_catalog, public`, dona `catalog_definer`; usa `app.current_user_id()`, confere `platform_role='operator'` e MFA recente, e grava o grant **e** a linha em `platform_audit_log` na mesma transação. O owner aprova por `UPDATE` sob a RLS do próprio tenant (`requested→approved`, `approved_by_owner_id = app.current_user_id()`).
- **Auditoria antes do dado (N2d):** a linha de `audit_log` da leitura do operador é gravada em **transação separada, já confirmada, ANTES de servir o dado**; se a auditoria falhar, a requisição é negada. A transação de leitura é `READ ONLY` e **não** bloqueia a auditoria (outra transação, de escrita). Teste no S5b.
- O `active_tenant` do operador carrega `grant_id`; o middleware **revalida o grant a cada requisição, sem cache** (consulta por chave primária, exigindo `status='approved'`). Grant expirado, revogado ou de outro tenant → `404`.
- Teste obrigatório: operador que é `owner` em A e **sem grant** em B recebe `404` em B.
- **Mesma pessoa como operador e owner (N6b):** o aceite então só gera **rastro**, não separação de funções. Recomendação (Q3/Q9): **duas contas distintas** para a mesma pessoa (operador e owner de tenant).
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
- **Quem informa o host (I4).** O navegador nunca chama a API pública. O servidor do storefront (BFF) usa `X-Service-Key` + `X-Catalog-Host`, onde o host é o **verificado pela Vercel** (cabeçalho que a Vercel entrega, nunca um valor do cliente). **Verificar até o S2:** qual cabeçalho/API exata da Vercel/Next entrega esse host confiável (o `Host` lido no servidor Next ou o cabeçalho de encaminhamento da Vercel); registrar a escolha no PR. A API ignora `X-Forwarded-Host`, `Forwarded` e o próprio `Host` para decidir tenant (T2). Endpoints públicos **reresolvem o tenant por `X-Catalog-Host` a cada chamada** e **não aceitam `tenantId`** em nenhum parâmetro.
- **Chave de serviço (I4).** Uma chave **por ambiente** (`service_client`), guardada como hash SHA-256 com comparação em tempo constante; **duas chaves ativas** para rotação com sobreposição; tentativas inválidas têm rate limit (10/min por IP de origem) e geram alerta; **escopo restrito**: só os endpoints públicos de leitura; **sessão/cookie não é aceita** nesses endpoints e **a chave não é aceita** nos endpoints de admin. `X-Service-Key` é **redigida** dos logs. `X-Catalog-Host` é normalizado e limitado a 253 caracteres antes de qualquer uso, log ou chave de cache.
- **Normalização** em `HostNormalizer` (Domain, função pura): só minúsculas, porta, ponto final e IDN→punycode; rejeita (`400 HOST_INVALID`) lista, vírgula, espaço, `@`, `#`, `/`, `\`, controle e comprimento inválido (T3). Mesma função no cadastro de `tenant_domain` e na chave de cache. Homóglifos no cadastro: um script por rótulo + lista de bloqueio.
- **Resolução.** `JOIN tenant_domain/tenant WHERE hostname=@h AND d.status='verified' AND t.status='active'`. Desconhecido, pendente, removido, suspenso ou offboarding → **a mesma resposta** `404 SITE_NOT_FOUND`, mesmo corpo e cabeçalhos (T1). Sem tenant padrão.
- **Snapshot em memória (N6c):** cada máquina carrega **todos** os `tenant_domain` `verified` de tenants `active` (hostname → `{tenantId, publicationVersion}`) a cada 30–60 s (configurável) e a cada NOTIFY. Host desconhecido **resolve em memória, sem consulta ao banco**: sem cache negativo e sem ataque de Hosts aleatórios ao banco (T21); um reinício da API não causa 429 legítimo. Cabem milhares de domínios em poucos MB. Cache de dados: chave com `tenantId`+hostname+versão (T6).
- **Rate limit (I5).** Por **(`service_client` + host normalizado)** e por `service_client`; **não** por IP (o IP visto é o da Vercel). Como o host desconhecido não consulta o banco, o limite protege CPU, não o banco; excedente → `429 RATE_LIMITED`.
- **Purge (I6).** `NOTIFY tenant_changed` na **mesma transação** da mudança, com payload JSON `{"tenantId":"…","hosts":["a.com","www.a.com"]}` (≤ 8 KB; acima disso, `{"tenantId":"…","all":true}`). Dispara em: suspender/reativar tenant, domínio **verificado**, removido, trocado de primário, mudança de membership e criação/revogação/expiração de grant — o purge cobre **também** o cache de membership e de grants. Cada máquina faz `LISTEN`; o TTL de 60 s é o teto se a notificação se perder; reconexão do listener **limpa todo o cache**. **Fato verificado:** `LISTEN/NOTIFY` não é suportado no endpoint pooled do Neon (fonte), então o listener usa **conexão direta**. **A documentação não diz nada sobre o lado emissor: verificar no S1/S2 se um `pg_notify` emitido por conexão pooled é entregue** aos listeners. **Se não for**, a escrita que muda tenant, domínio, membership ou grant usa **conexão direta**, ou adotamos a tabela `change_seq` consultada por **polling a cada 10 s** no lugar do `LISTEN`; nesse caso o TTL do snapshot e **todos os aceites de purge passam de ≤ 1 s para ≤ 10 s**. O teste do S2 (suspender com snapshot quente, ≤ 1 s na instância 2) roda **via PgBouncer no Testcontainers**. **Verificar** também se um `LISTEN` permanente impede o compute de suspender (custo). Teste: suspender o compute (ou derrubar a conexão) e confirmar que o listener reconecta, esvazia o cache e a suspensão posterior vale em ≤ 60 s.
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
2. **Checagem no startup e em `/health/ready` (N1a), nas DUAS conexões (`catalog_app` e `catalog_auth`):** a API **recusa subir** (e o ready falha) se o papel tiver `rolsuper` ou `rolbypassrls`, ou se `EXISTS (SELECT 1 FROM pg_roles WHERE rolname='neon_superuser') AND pg_has_role(current_user,'neon_superuser','member')`. O `EXISTS` evita erro em PostgreSQL sem esse papel (Testcontainers, outro provedor).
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
CREATE POLICY g_tenant_sel ON platform_access_grant FOR SELECT TO catalog_app USING (tenant_id = (SELECT app.current_tenant_id()));
CREATE POLICY g_tenant_upd ON platform_access_grant FOR UPDATE TO catalog_app    -- owner aprova/revoga; INSERT só por app.request_grant
  USING (tenant_id = (SELECT app.current_tenant_id()))
  WITH CHECK (tenant_id = (SELECT app.current_tenant_id()) AND (SELECT app.can_write()));
```
### Caminhos anteriores ao contexto (B2) — cada um com política ou função estreita
| Caminho | Mecanismo |
|---|---|
| Aceitar convite (a pessoa ainda não tem membership) | `app.accept_invitation(token_hash bytea)` — **sem `user_id` por parâmetro (N2a)**: usa `app.current_user_id()` do contexto autenticado. `SECURITY DEFINER SET search_path = pg_catalog, public`, dona `catalog_definer` (**NOLOGIN, sem BYPASSRLS**); `REVOKE EXECUTE … FROM PUBLIC; GRANT EXECUTE … TO catalog_app`. Valida validade, uso único e `app_user.email_confirmed` com e-mail igual ao do convite. Privilégios completos de `catalog_definer` abaixo. |
| Login listando memberships | Política `m_own` (acima) |
| Operador lê seus grants | Política `g_operator` |
| Ações de plataforma sem tenant | `platform_audit_log` com `INSERT` liberado a `catalog_app` e `SELECT` só quando o usuário do contexto é operador (`EXISTS` em `app_user` com `platform_role='operator'`); sem `UPDATE/DELETE` |
| Grant `read` imposto **no banco** | Transação `READ ONLY` + `app.access_mode='read'` + `WITH CHECK (… AND can_write())` em todas as políticas de escrita |
| Retenção e exclusão | Papel `catalog_retention` (I7), seção e |

### Privilégios completos de `catalog_definer` (N2b)
```sql
GRANT SELECT, UPDATE (accepted_at)                   ON tenant_invitation     TO catalog_definer;  -- uso único
GRANT SELECT (id, email_normalized, email_confirmed) ON app_user              TO catalog_definer;
GRANT SELECT, INSERT                                 ON tenant_membership     TO catalog_definer;
GRANT INSERT                                         ON audit_log             TO catalog_definer;
GRANT SELECT, INSERT                                 ON platform_access_grant TO catalog_definer;
GRANT INSERT                                         ON platform_audit_log    TO catalog_definer;
-- RLS é FORCE: nada passa sem política explícita TO catalog_definer
CREATE POLICY d_inv_sel ON tenant_invitation FOR SELECT TO catalog_definer USING (token_hash = app.pending_token_hash());  -- só o convite do token em uso
CREATE POLICY d_inv_upd ON tenant_invitation FOR UPDATE TO catalog_definer USING (accepted_at IS NULL AND expires_at > now()) WITH CHECK (accepted_at IS NOT NULL);
CREATE POLICY d_mem_ins ON tenant_membership FOR INSERT TO catalog_definer WITH CHECK (user_id = (SELECT app.current_user_id()));
CREATE POLICY d_mem_sel ON tenant_membership FOR SELECT TO catalog_definer USING (role = 'owner');                         -- conferir owner na aprovação
CREATE POLICY d_aud_ins ON audit_log FOR INSERT TO catalog_definer WITH CHECK (true);
CREATE POLICY d_grant   ON platform_access_grant FOR INSERT TO catalog_definer WITH CHECK (operator_user_id = (SELECT app.current_user_id()));
CREATE POLICY d_grant_s ON platform_access_grant FOR SELECT TO catalog_definer USING (true);
CREATE POLICY d_paudit  ON platform_audit_log FOR INSERT TO catalog_definer WITH CHECK (true);
```
`app.pending_token_hash()` lê um `set_config` local definido pela própria função (nunca pelo cliente). `catalog_definer` não tem `DELETE` nem `UPDATE` além de `accepted_at`. O teste do S1 verifica cada GRANT e que a função **não** lê convite de outro tenant nem aceita convite para outro usuário.

### `catalog_auth` não toca dado de tenant (N2e)
`catalog_auth` acessa só tabelas de identidade (`app_user`, Identity, `auth_lockout`, `auth_event`, `data_protection_key`). Teste no S1: consulta `information_schema.role_table_grants` e falha se `catalog_auth` tiver **qualquer** GRANT em tabela com `tenant_id` ou nas tabelas de tenancy.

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

**Imutabilidade × retenção (I7):** `audit_log` é append-only para `catalog_app`; a exclusão e a anonimização por prazo são feitas só pelo papel `catalog_retention` (NOLOGIN). **O job conecta como `catalog_app` e executa `SET LOCAL ROLE catalog_retention` dentro da transação** (`GRANT catalog_retention TO catalog_app`, restrito; `SET ROLE` de **sessão** não funciona no pooler). Risco aceito: SQL injection no `catalog_app` poderia assumir esse papel, mas ele só alcança linhas **já vencidas**. Políticas: `GRANT SELECT, DELETE, UPDATE (actor_user_id) ON audit_log` e `GRANT SELECT (id, offboarded_at) ON tenant`; `r_del ON audit_log FOR DELETE TO catalog_retention USING (at_utc < now() - interval '<prazo>')`; `r_anon ON audit_log FOR UPDATE TO catalog_retention USING (actor_user_id IS NOT NULL AND tenant_id IN (SELECT id FROM tenant WHERE offboarded_at < now() - interval '6 months')) WITH CHECK (actor_user_id IS NULL)`; `r_sel` de leitura equivalente. `tenant.offboarded_at` marca o início da contagem pós-offboarding. Cada execução é **cada execução registrada em `platform_audit_log`** com contagens. `identifier_hash` = **HMAC-SHA256 com segredo do servidor** (não hash simples; resiste a dicionário de e-mails). **Direitos do titular** (acesso, correção, eliminação) e quem é **controlador e quem é operador** de cada dado (plataforma × cliente lojista) são pergunta jurídica ligada à Q1 e a D-15 de `docs/18`. O job de retenção é a fatia S8 do plano.

### Operador autorizado — proposta de papel; a pessoa é decisão humana (Q3)
No máximo 2 contas nominais, criadas por CLI fora da API, MFA obrigatório, sessão curta, grants (seção b). Break-glass fora de escopo (a válvula de emergência é só a leitura de 1 h da seção b, sujeita à Q9). **Quem exerce o papel é decisão do proprietário**; recomendação: o proprietário opera, **com duas contas distintas** (operador e owner de tenant), pois a mesma conta nos dois papéis anula a separação do aceite.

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
| PAYLOAD_TOO_LARGE | 413 | O conteúdo enviado é grande demais. (emenda S0: limite de corpo, seção I11) |
| REQUEST_TIMEOUT | 408 | A solicitação demorou demais. Tente novamente. (emenda S0: `RequestTimeout`, seção I11) |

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
- **Produção** continua bloqueada até Q1, Q3, Q5, Q6, Q9, a ciência de T-3 e a nova revisão de segurança, além do smoke de RLS no Neon pooled. **Q8 e Q10 bloqueiam staging/cookies** (domínio das lojas, PSL, plano de banco e compute).
- **Rollback:** migrations aditivas; desfazer o F2-01 = desligar rotas e manter tabelas vazias; RLS desligável por migration reversível.

## (A) Decisões técnicas a validar na revisão (não são do proprietário)
| # | Decisão | Onde |
|---|---|---|
| T-1 | RLS desde o F2-01 e o recuo descrito | (d); antes "Q4" |
| T-2 | `/api/v1`, Serilog, Asp.Versioning | (f); antes "Q7" |
| T-3 | B3 [A]: sem tabela de sessões no F2 — **técnica + ciência do proprietário (C-1)**; risco residual: ticket copiado vale até expirar ou até o stamp mudar (operador 4 h, usuário 12 h) | (a) |
| T-4 | Identity com PBKDF2 220.000 e Argon2id adiado | (a) |
| T-5 | `LISTEN/NOTIFY` em conexão direta, com fallback por polling | (c) |
| T-6 | Papel `catalog_auth` separado e `catalog_definer` para o aceite de convite | (a), (d) |

## (B) Perguntas ao proprietário
| # | Pergunta | Recomendação | Bloqueia |
|---|---|---|---|
| Q1 | Prazos de retenção de (e); jurídico confirma o art. 15 do Marco Civil, direitos do titular e quem é controlador/operador | Adotar a tabela | Produção |
| Q2 | MFA obrigatório também para `TenantOwner`? | Oferecer no F2; exigir a partir da F3 ou com mais de um membro | Política de login |
| Q3 | Quem é o `PlatformOperator`, quantas contas? Se operador e owner forem a mesma pessoa, o aceite só dá rastro, não separação | O proprietário opera, com **duas contas distintas** (operador e owner de tenant) | Operação |
| C-1 | Ciência do risco residual de T-3: logout não invalida um ticket copiado | Aceitar no F2; reavaliar tabela de sessões no F3 | Produção |
| Q5 | Provedor de e-mail transacional (reset, convite, avisos) | Escolher antes do staging | Produção |
| Q6 | Domínio da plataforma, com `admin.` e `api.` no mesmo site | Registrar um domínio próprio | Cookie/CORS definitivos |
| Q8 | Lojas terão subdomínio da plataforma ou **só domínio próprio**? | Só domínio próprio no início | Cookies, PSL, TLS |
| Q9 | Aceita o **auto-grant de emergência** (leitura, ≤ 1 h, com notificação ao owner e alerta)? | Aceitar; `write` nunca é automático | Produção (suporte) |
| Q10 | Plano e custo do Neon e do Fly (PITR, compute sem suspender, número de máquinas) | Decidir antes do staging; custos não estimados aqui | Staging |

## Emendas da implementação S1 (2026-11-23)
Ajustes de detalhe, sem mudar a decisão de RLS; o revisor deve confirmar:
1. **FK de aprovador (N6a):** o Postgres não aceita índice único *parcial* como alvo de FK. Implementado como `unique (tenant_id, user_id, role)` total em `tenant_membership` e, em `platform_access_grant`, coluna gerada `approver_role` (`'owner'` quando `approved_by_owner_id` não é nulo) com FK composta `(tenant_id, approved_by_owner_id, approver_role)`. Efeito idêntico: só um `owner` do tenant aprova.
2. **CHECK de write:** `scope='read' OR approved_by_owner_id IS NOT NULL` impediria até o *pedido* `write` (status `requested`). Implementado como `scope='read' OR approved_by_owner_id IS NOT NULL OR status IN ('requested','revoked','expired')`: `write` aprovado sem owner continua impossível.
3. **`catalog_definer`:** o `SELECT` em `app_user` inclui também `platform_role` e `status` (as funções conferem papel de operador e usuário ativo).
4. **MFA recente em `app.request_grant`:** o contexto do banco só carrega 3 `set_config`; a recência de MFA é verificada pela aplicação (claim `mfa_at_utc`, S5b). A função confere `platform_role='operator'`. Lacuna registrada para a S5b.
5. `platform_audit_log` tem RLS (política própria do ADR) e permanece na allowlist, pois não tem coluna `tenant_id`.
6. `ITenantUnitOfWork` expõe `ExecuteAsync(contexto, trabalho)` (e não `BeginAsync`), porque a transação precisa viver dentro de `strategy.ExecuteAsync` (I9).
7. **`tenant` e `tenant_domain` somente leitura para `catalog_app` (revisão de segurança, I2):** sem RLS, um contexto do tenant A poderia suspender B ou plantar hostname em B. `catalog_app` só tem SELECT; as escritas de plataforma entram na S5c por função definer ou papel próprio. Seeds usam `catalog_migrator`.
8. **Grants (I3):** `g_tenant_upd` exige, no `WITH CHECK`, owner ativo do tenant. A regra do aprovador está no gatilho `trg_grant_status_guard`: se `approved_by_owner_id` muda, o novo valor tem de ser `app.current_user_id()` (`42501`); assim um segundo owner revoga/expira grant aprovado pelo primeiro (o uuid do aprovador original não muda). O mesmo gatilho barra transições de status inválidas (`approved→requested`, estados finais imutáveis; `23514`). Aprovar sem preencher o aprovador cai no CHECK (`23514`).
9. **Autorização de papel de membership/convite: exigida na camada de aplicação (S4/S6), com teste obrigatório lá.** O banco NÃO impede um `editor` de virar `owner` nem de criar convite `owner` (a política `m_by_tenant`/`i_by_tenant` só confere tenant e modo de escrita). Dono: Backend; fatias S4 (membros) e S6 (convites).
10. **Risco aceito/pendente (I4): enumeração de `app_user`.** Qualquer membro de qualquer tenant consegue listar `id, email_normalized, status, platform_role` de todos os usuários (GRANT por coluna sem RLS). Restrição por view/função fica para S3/S4. Dono: Backend; fatias S3/S4.
11. `pg_temp` por último no `search_path` das funções definer; `CREATE` no schema `app` é concedido a `catalog_definer` e revogado dentro da própria migration (necessário só ao `ALTER OWNER`).
12. **Pendências registradas (re-revisão):** S5b — o operador precisa poder cancelar o próprio pedido `requested` (hoje `catalog_app` só tem SELECT em `platform_access_grant` para ele; exige função definer ou política própria). S5c — função definer (ex.: `app.request_domain`) para o `TenantOwner` pedir domínio, já que `catalog_app` não escreve em `tenant_domain` (emenda 7).
13. **Nota para a S4:** `app.accept_invitation` não confere `tenant.status`; aceitar convite de tenant suspenso/offboarding deve ser barrado na aplicação (ou a função deve passar a conferir), com teste.

## Emendas da implementação S2 (2026-11-23)
Ajustes de detalhe da resolução de tenant (F2-01 S2); sem mudar a decisão do ADR. O revisor deve confirmar:
1. **Spike R15 (resultado real):** `pg_notify` emitido por conexão **pooled** (PgBouncer 1.24.1, `pool_mode=transaction`, Testcontainers) **é entregue** ao listener em conexão direta: em autocommit, em transação (só no `COMMIT`; nada no `ROLLBACK`) e disparado por trigger numa escrita do `catalog_migrator` via PgBouncer (testes `PgNotifySpikeTests`). **Logo não foi preciso o fallback** (escrita direta ou `change_seq` com polling): os aceites de purge ficam em **≤ 1 s**. O oposto também foi medido: um `LISTEN` aberto **atrás** do PgBouncer em transaction mode **não** recebeu o NOTIFY (3 de 3 execuções), o que confirma que o listener precisa de conexão direta. **Limite do achado:** vale para o PgBouncer do Testcontainers; o pooler do Neon real **não** foi exercitado (staging não existe) e fica como verificação do smoke de staging.
2. **Quem emite o NOTIFY:** triggers `AFTER INSERT/UPDATE/DELETE` (e `TRUNCATE`) em `tenant`, `tenant_domain` e `service_client` (migration 0002, função `app.notify_tenant_changed`, `SECURITY INVOKER`, sem ler tabela alguma), na mesma transação da mudança. Assim qualquer escritor futuro (funções definer da S5c) notifica sem lembrar de fazê-lo. Payload: `{"tenantId","hosts":[…]}` (tenant: `hosts` vazio; domínio: hostname novo/antigo) ou `{"all":true}` (`service_client`, `TRUNCATE`, payload > 7500 bytes).
3. **Purga = recarga completa e atômica, não remoção por payload.** O listener não interpreta `hosts`: qualquer NOTIFY dispara a recarga do snapshot inteiro (milhares de linhas, uma transação `REPEATABLE READ READ ONLY`). Remover entradas antes da recarga faria um site "piscar 404" a cada publicação; o teste `Nova_versao_de_publicacao...` prova que nenhum 404 de transição aparece. Uma recarga em andamento é refeita se chegar NOTIFY durante ela (contador de geração).
4. **Falha fechada além do ADR:** snapshot nunca carregado, limpo na reconexão do listener ou mais velho que `MaxStaleness` (padrão 120 s, com recarga a cada 30 s) responde **503 `SERVICE_UNAVAILABLE`** (código extra, `docs/07`) para qualquer host, sem consultar o banco. Recarga com falha mantém o dado atual até `MaxStaleness`. Reconexão do listener: **limpa e recarrega** (após o novo `LISTEN`, para não haver janela sem escuta).
5. **`service_client` também fica no snapshot** (hashes SHA-256 de clientes ativos), para que autenticar a chave **não** consulte o banco por requisição. Desativar/rotacionar propaga por NOTIFY em ≤ 1 s. Comparação com `CryptographicOperations.FixedTimeEquals` contra todos os hashes, sem saída antecipada; tempo constante não é testável de forma confiável (há só um guarda textual no teste de unidade). Falhas de chave: 10/min por origem, 11ª vira `429 RATE_LIMITED`; **só falhas contam**, então uma chave válida vinda do mesmo IP (egresso compartilhado da Vercel) nunca é bloqueada. Origem = IP da conexão ou, se `Network:ClientIpHeader` (ex.: `Fly-Client-IP`) estiver configurado, esse cabeçalho; sem configuração a API não confia em nenhum cabeçalho de IP.
6. **Rate limit (por instância, janela fixa de 1 min, TimeProvider) — revisado após a revisão independente (I1):** **só pedidos que resolvem um host do snapshot** contam no balde por `service_client` (3000) e no balde por `service_client + host` (600). **Todo pedido que não resolve** (host inválido/400, desconhecido, pendente, removido, suspenso, offboarding) consome **apenas** um balde por `service_client` para não-resolvidos (600). Assim uma rajada de hosts aleatórios ou malformados nunca esgota o limite do cliente nem dá 429 ao host legítimo de qualquer tenant (versão anterior contava o balde global antes de resolver: defeito corrigido, com teste de rajada > `PerClientPerMinute`). **Ordem de aquisição (R1, re-revisão):** primeiro o balde do próprio host, e só se ele passar o global do cliente; assim quem martela UM host público gasta no máximo `PerClientHostPerMinute` do global e não derruba a resolução dos outros tenants (sonda: 60 pedidos a um host com limite 5 = 5 OK + 55 x 429, e outro tenant seguia 429; hoje segue 200). **Risco aceito até a F2-06:** o limite por host é por instância e o host público de um tenant ainda pode ser levado ao 429 por um terceiro (só ele, não os demais); o BFF do storefront precisa de **cache por host e limite por IP do visitante** antes de produção (F2-06). Mesmo caminho para todos os motivos de não servir (T1). Memória limitada; contadores não são compartilhados entre máquinas (limitação aceita; a proteção do banco vem de não haver consulta por host). O limitador varre chaves vencidas **no máximo uma vez por janela** (I3: antes, com o limitador cheio, cada origem nova disparava uma varredura O(n)); a origem de IPv6 é agrupada no **/64**.
7. **Corpo de `GET /api/v1/public/site`:** `{"tenantSlug","publicationVersion"}`. `tenantSlug` (único, já público nas rotas) em vez de id opaco novo: não vaza o `tenantId` e não cria mais uma coluna. `tenant.publication_version bigint NOT NULL DEFAULT 1` (migration 0002) fornece a versão; quem a incrementa é a publicação (F2-06). `Cache-Control: no-store`, pois a resposta varia por cabeçalho.
8. **Migration 0002 é aditiva e não afrouxa nada da S1:** `catalog_app` continua só com SELECT em `tenant`, `tenant_domain` e `service_client` (testado); a 0002 só acrescenta coluna, CHECKs de `service_client` (hash de 32 bytes, hashes distintos), `UNIQUE(name, environment)` e os triggers. Não há GRANT novo nem seed (nenhuma chave, nem em hash, entra no git); criar um `service_client` é operação de plataforma (hash SHA-256 da chave, fora do git; ver README). Reverso `0002_down.sql` testado isoladamente e em cadeia com o da 0001.
9. **Listener:** `ConnectionStrings:CatalogAppDirect` (papel `catalog_app`, conexão **direta**, `Pooling=false`, `KeepAlive=30`). Sem ela o NOTIFY fica desligado (aviso no log) e vale só a recarga periódica. Queda silenciosa de TCP sem erro só é percebida no próximo keepalive; a recarga periódica é a rede de segurança. **Verificar** (custo): se um `LISTEN` permanente impede o compute do Neon de suspender; não medido.
10. **`tenantId`:** nenhum parâmetro, propriedade de DTO ou cabeçalho; teste de reflexão sobre os endpoints `/api/v1/public/*` e sobre o OpenAPI. A rota `/api/v1/tenant/*` ainda não existe: "a chave não autoriza rota de tenant" foi provado com uma **rota de teste** (`/api/v1/tenant/__probe`, só no host de teste) e por varredura dos endpoints (só `/api/v1/public/*` lê `X-Service-Key`). **A S4 deve repetir o teste na rota real `/api/v1/tenant/members`.**
11. **Cabeçalho confiável da Vercel/Next (I4): não verificado.** A documentação oficial (`vercel.com/docs/headers/request-headers`, consultada em 2026-11-23) diz que `host` é o nome de domínio como acessado pelo cliente (o domínio customizado, não o do deployment) e que `x-forwarded-host` é idêntico ao `host`. A página **não** afirma que um `X-Forwarded-Host` enviado pelo cliente seja sobrescrito; logo não se pode afirmar qual cabeçalho é à prova de forja no Next. A escolha (ler `host` no servidor Next, nunca `x-forwarded-host`) e o teste real com `curl` e Host forjado ficam para a **F2-06**. A API desta fatia não depende disso: recebe `X-Catalog-Host` do BFF autenticado por chave e ignora `Host`/`X-Forwarded-Host`/`Forwarded`.
12. **Lacunas:** snapshot e limites são por instância (sem Redis); `service_client.environment` não é filtrado pela API (um banco por ambiente já separa); homóglifos de script misto e lista de bloqueio (ADR c) pertencem ao **cadastro** do domínio (S5c), não ao `HostNormalizer`, que só normaliza; o `HostNormalizer` não aplica o mapeamento UTS #46 completo (só minúsculas, letras/dígitos Unicode pré-compostos e punycode RFC 3492 próprio, sem ICU por causa do `InvariantGlobalization`); acento decomposto é rejeitado em vez de normalizado. **Correção (N2): isto NÃO garante "uma grafia por host"** (sem NFC/UTS #46, formas de compatibilidade como largura total ou o mesmo nome em Unicode e em punycode seguem sendo entradas distintas); o **cadastro de domínio (S5c) deve normalizar/rejeitar** essas duplicatas.
13. **`Cache-Control: no-store` (I2):** gravado por middleware no prefixo inteiro `/api/v1/public` (início do pipeline, via `OnStarting`), cobrindo 200, 400, 401, 404, 405, 429, 503 e rota inexistente, e não só o handler (o filtro anterior deixava passar o que o roteamento respondia). Teste cobre todos esses status.
14. **Recargas (N5/N6):** intervalo mínimo entre recargas por NOTIFY (`MinReloadInterval`, padrão 250 ms, máx. 500 ms, debounce final: a 1ª recarga após período quieto é imediata, então o aceite de ≤ 1 s se mantém e uma rajada de N mudanças vira 1 recarga extra); timeout de cada carga (`LoadTimeout`, padrão 10 s, máx. 60 s) inclusive na carga inicial, que antes podia travar a partida; `MaxStaleness` validado com teto de 5 min.
15. **`Network:ClientIpHeader` em produção (N7):** **a partida falha** se não estiver configurado (fail-closed; escolhido em vez de aviso + health degradado porque, sem ele, todo cliente vira o IP do proxy e o limite de falhas por origem bloquearia todos). A geração do OpenAPI no build é isenta. Fly: `Fly-Client-IP`.
16. **`xn--` (N1):** rótulo punycode cujo texto decodificado começa ou termina em hífen é rejeitado (igual ao ramo Unicode). Punycode validado contra os vetores da RFC 3492 (seção 7.1).

## Emendas da implementação S3 (2026-11-23)
Ajustes de detalhe da sessão, login e proteções (F2-01 S3); sem mudar a decisão do ADR. O revisor deve confirmar:
1. **NFKC exige ICU (muda um padrão do projeto):** `Normalize(FormKC)` é um **no-op** para texto não-ASCII com `InvariantGlobalization=true` (medido em .NET 8 no Windows e em contêiner Linux: `"ｆｕｌｌ１２３"` volta igual). Como a política de senha (12 a 256, NFKC) e o hasher dependem disso, `Directory.Build.props` passa a `InvariantGlobalization=false`, a partida **falha** (`AuthOptions` com `ValidateOnStart`) se o NFKC não funcionar e há teste de unidade do NFKC. **Requisito de implantação:** a imagem de execução precisa de ICU (as imagens `aspnet` Debian/Ubuntu têm; Alpine exige `icu-libs`). O `HostNormalizer` da S2 não muda (implementação própria).
2. **E-mail normalizado em minúsculas (NFKC), não em maiúsculas** como o `UpperInvariantLookupNormalizer` do framework: `EmailLookupNormalizer` + `EmailNormalizer` (Domain, função pura). `app_user.email_normalized`, o `identifier_hash` e, na S6, `tenant_invitation.email_normalized` (comparado por igualdade em `app.accept_invitation`) **devem** usar `EmailNormalizer.Normalize`.
3. **Migration 0003 (aditiva, reverso testado):** `auth_lockout.window_started_at` (sem ela falhas antigas somariam para sempre; o ADR diz "5 falhas em 15 min") e CHECKs de `identifier_hash` = 32 bytes (HMAC-SHA256) em `auth_lockout` e `auth_event`. Nenhum GRANT novo: `catalog_auth` continua sem acesso a tabela de tenant (teste consulta `tenant`, `tenant_membership`, `tenant_domain`, `audit_log` e `service_client` como `catalog_auth` e recebe `42501`). **Lacuna:** o "backoff" do ADR (bloqueio crescente) **não** foi implementado: o bloqueio é fixo (15 min). Registrado para a S5a (que também precisa dele no 2º fator).
4. **Lockout:** uma só contagem, `auth_lockout`, travada por `SELECT ... FOR UPDATE` (vale entre instâncias; teste com duas `WebApplicationFactory`). **Toda** recusa de login (senha errada, e-mail inexistente, bloqueado, não confirmado, desativado) executa o mesmo caminho e **as mesmas consultas** (a política devolve o estado inalterado quando já bloqueado), medido no servidor por `pg_stat_statements`. O lockout nativo do Identity fica desligado (`AllowedForNewUsers=false`, `MaxFailedAccessAttempts=int.MaxValue`; `PasswordSignInAsync` nem é usado). **Risco aceito:** cada e-mail inexistente distinto cria uma linha em `auth_lockout` e uma em `auth_event`; o freio é o rate limit por IP (por instância) e a limpeza é o job de retenção (S8).
5. **`ValidationInterval` (resolve o "verificar" do ADR):** o valor padrão do framework no .NET 10 é de **30 minutos** (teste `SecurityStampValidatorOptions_padrao_do_framework` fixa o valor medido); a API configura 1 min. O `SecurityStampValidator` aceita o relógio por `SecurityStampValidatorOptions.TimeProvider` (testes com `FakeTimeProvider`). O ticket reemitido perde claims próprios: `OnRefreshingPrincipal` copia `auth_start_utc` e `mfa_at_utc` do ticket atual (provado pelo teste de 13 h com renovação a cada 30 min, mais de 20 reemissões).
6. **Expiração:** o ticket carrega o próprio `ExpiresUtc` (usuário 2 h; **operador 15 min**, conforme a tabela do ADR); o cookie handler renova preservando o intervalo. O limite absoluto é decidido em `OnValidatePrincipal` **antes** do validador do stamp (ticket sem `auth_start_utc` ou com data futura é recusado). Recusa = cookie apagado e `401 AUTH_SESSION_EXPIRED` (o mesmo código para sem cookie, ocioso, absoluto, stamp e outro ambiente).
7. **2º fator nesta fatia:** o login de usuário com `two_factor_enabled` grava só o cookie intermediário `__Host-cat.2fa` (5 min, `Max-Age=300`, ticket com `ExpiresUtc` de 5 min) e devolve `401 AUTH_MFA_REQUIRED`; **a verificação do código é a S5a**. O claim `mfa_at_utc` é copiado na reemissão, mas **nenhum código o grava ainda** (S5a/S5b). O esquema `Identity.TwoFactorRememberMe` está registrado só porque `SignInManager.SignOutAsync` o apaga (nunca é emitido: sem "lembrar dispositivo").
8. **Antiforgery e TLS:** o antiforgery com cookie `Secure` recusa (500) requisição que não seja https; atrás do Fly o TLS termina no proxy. Nova opção `Network:AssumeHttps` (padrão `false`; **deve ser `true` no Fly**; os testes a ligam porque o servidor de teste fala http). Camada 3: o cookie `__Host-cat.csrf` é reutilizado; o que é **regenerado** no login e no logout é o token de requisição (atrelado à identidade: o token anônimo de antes do login deixa de valer, teste). Não há rotação do cookie antiforgery (limitação aceita).
9. **Camada 2 do CSRF (`OriginPolicy`, função pura):** `Origin` ausente exige `Sec-Fetch-Site: same-origin`; `Origin` presente exige igualdade exata com a allowlist (ou a própria origem da API com `same-origin`) **e** `Sec-Fetch-Site` ausente, `same-origin` ou `same-site`; `cross-site`, `none` e valores desconhecidos negam; mais de um `Origin` nega. Vale para toda mutação sob `/api/v1` fora de `/api/v1/public` (teste enumera os endpoints do host: toda mutação está sob `/api/v1` ou `/__test`). A allowlist vem de `Cors:AllowedOrigins` e é validada na partida (sem `*`, sem caminho, sem barra final, minúsculas, https em produção).
10. **Data Protection:** anel por ambiente (`DataProtection:Ring`, prefixo `ring/` em `data_protection_key.friendly_name`) e chave-mestra por ambiente (`DataProtection:MasterKey`, base64 >= 32 bytes, **só por configuração/secret**); a chave de cada anel é derivada por HKDF-SHA256 (mestra + nome do anel) e as chaves do DP são cifradas com AES-256-GCM (nome do anel como dado associado), então copiar linhas entre ambientes não decifra. Ambas as configurações são obrigatórias quando há banco (falha fechada, R12). O anel é inicializado no **primeiro uso** (o serviço de partida do Data Protection foi removido para o host subir sem banco). O repositório é síncrono (contrato do `IXmlRepository`). **Risco conhecido do Data Protection:** duas instâncias que nascem ao mesmo tempo com o anel vazio criam chaves distintas; ambas ficam no anel e passam a ser lidas por todas (o desconhecido dispara recarga do anel).
11. **`identifier_hash`:** HMAC-SHA256 com `Auth:IdentifierHmacKey` (base64 >= 32 bytes, por ambiente, só por configuração) sobre o e-mail normalizado; mesma função para e-mail existente e inexistente. Teste: o valor gravado é o HMAC calculado com a chave do ambiente e **não** o SHA-256 simples; outra chave não acha a linha.
12. **Redação (T13 estendida):** nomes sensíveis ganham senha (`password*`, `newPassword`), token (`csrfToken`, `requestToken`, `X-XSRF-TOKEN`), cookie/ticket, `securityStamp`, chaves (`masterKey`, `hmacKey`) e identificador (`identifier`, `identifierHash`); o texto livre limpa os valores de `__Host-cat.sid/2fa/csrf` e do cabeçalho de token. Teste de integração: login válido e inválido não deixam senha, e-mail, token, cookie nem identificador nos logs.
13. **CLI (`catalog-cli create-user --email E [--operator]`):** projeto próprio (`Catalog.Cli`, referencia só Application e Infrastructure). Senha por **stdin** (uma linha) ou prompt sem eco com confirmação; o argumento `--password` é recusado sem eco do valor. Configuração só por variável de ambiente (`ConnectionStrings__CatalogAuth`, `Auth__IdentifierHmacKey`). Cria o usuário confirmado, pela política de senha, com hash de 220.000. Para operador, o cadastro de MFA no ato (QR) é da S5a; até lá a conta de operador **não** tem sessão (item 17).
14. **Limitação do `GET`:** nenhum teste consegue provar "nenhum GET muda estado"; a proibição de mutação por GET segue por convenção e revisão.
15. **Pendência I4 da S1 (enumeração de `app_user` por membros de qualquer tenant) segue aberta:** a S3 não acrescenta nenhum GRANT a `catalog_app` e não a trata; dono: S4.
16. **Não verificado nesta fatia:** navegador real (cookie `__Host-` e `SameSite=Strict` em HTTPS com domínio real é o E2E da S7); Neon real (o pooler foi o PgBouncer do Testcontainers); `IEmailSender` com implementação falsa (nenhum caso de uso da S3 envia e-mail; a porta entra com a S5a/S6, onde há o primeiro envio).
17. **Operador nunca tem sessão só com a senha (correção da revisão):** `SessionService.LoginAsync` recusa o operador (`platform_role='operator'`) com `AUTH_MFA_REQUIRED` e **nenhum** cookie de sessão; com 2º fator ativo grava só `__Host-cat.2fa`, sem 2º fator não grava nem isso (o cadastro do MFA é da S5a; até lá a conta de operador não tem uso). Escolhida a recusa, e não uma sessão restrita, por ser o caminho mais simples e seguro. `SessionService.SignInAsync(http, user, mfaAtUtc)` é o único emissor de ticket e **lança** para operador sem `mfa_at_utc`; o ticket de operador leva `mfa_at_utc`. Defesa em profundidade: `OnValidatePrincipal` recusa ticket de operador sem `mfa_at_utc`. A S5a/S5b chamam `SignInAsync` com o instante da verificação do código.
18. **Entrada Unicode inválida nunca vira 500:** `string.Normalize` lança para U+FFFE (e, conforme o ICU, outros não-caracteres/surrogates). `UnicodeSafe.TryNormalize` captura; e-mail inválido cai em minúsculas sem NFKC (não casa com ninguém, mas gera um identificador estável e **conta no lockout** pelo mesmo caminho e mesmas consultas); senha inválida é recusada pela política (`InvalidCharacters`, `VALIDATION_FAILED` na CLI) e, na verificação do login, é comparada crua (falha pelo mesmo `VerifyHashedPassword`). Nenhum valor é registrado em log (testado). **Exceção:** surrogate solto no JSON é rejeitado com `400 VALIDATION_FAILED` pelo parser **antes** do login e, portanto, não conta no lockout nem passa pelo caminho de credenciais.
19. **Trilha `login_rate_limited`:** no 429 por IP grava-se `auth_event` com só IP e momento (sem e-mail, identificador nem usuário), **no máximo uma linha por origem por minuto** (segundo balde em memória), para a trilha não virar amplificador de escrita.
20. **RISCO ACEITO (decisão da revisão): DoS direcionado por lockout.** Como o lockout é por `identifier_hash`, quem conhece o e-mail da vítima bloqueia a conta 15 min com 5 POSTs (mesmo a vítima tendo a senha certa) e repete a cada 15 min; o freio é só o rate limit por IP por instância. Não se muda o desenho agora. **Mitigações planejadas na S5a (dono: Backend):** backoff crescente, aviso por e-mail ao titular em bloqueio e contagem também por par identificador+IP (ou bloqueio que não impeça login de IP/dispositivo já conhecido). Até lá, e para operador, o risco é de indisponibilidade da conta, não de acesso indevido.
21. **Riscos e pendências de implantação (sem Dockerfile/fly.toml no repositório):** (a) **ICU** na imagem de execução e `Network__AssumeHttps=true` são requisitos do deploy (S7/infra), com a API recusando subir sem ICU; (b) **rotação da chave-mestra** (`DataProtection__MasterKey`) torna ilegível o anel inteiro: as chaves existentes não decifram, o Data Protection cria um anel novo e **todas as sessões caem** (e tokens antiforgery); para rotacionar sem derrubar, hoje só trocando a chave com a janela de logout geral aceita (rotação em duas chaves fica como evolução); (c) **CPU do PBKDF2** (220.000 iterações, síncrono) por login: com muitos logins simultâneos o pool de threads satura; o rate limit por IP é por instância; considerar um semáforo global de verificações na S5a; (d) a remoção do serviço de partida do Data Protection é feita **por nome de tipo** (`DataProtectionHostedService`, interno ao framework); não há API pública estável para desligá-lo. O teste `Host_sem_banco_sobe_sem_ler_o_anel_do_Data_Protection` quebra se uma atualização renomear o tipo.
22. **RISCO ACEITO: `AUTH_MFA_REQUIRED` só aparece com a senha certa e revela a quem já a tem** que a conta existe, que é de operador (ou tem 2FA) e se o 2FA está ativo: operador sem 2FA não recebe cookie algum, conta com 2FA recebe `__Host-cat.2fa`, e a diferença de cookie as distingue. Quem não tem a senha continua vendo só `AUTH_INVALID_CREDENTIALS` idêntico. Aceito.
23. **Pendência S5a (anotada pela re-revisão):** o prefixo `login-rl-audit:` do segundo balde do limitador divide o teto de 100.000 chaves com `login:`; avaliar um limitador próprio.

## Emendas da implementação S4 (2026-11-24)
Ajustes de detalhe do contexto de tenant, autorização e membros (F2-01 S4); sem mudar a decisão do ADR. O revisor deve confirmar:
1. **Tenant ativo.** Claim `active_tenant` gravado só pelo servidor: no login, quando há **exatamente uma** membership ativa (tenant ativo); senão `POST /api/v1/session/tenant`, que valida o id contra as memberships ativas **do próprio usuário** (uma consulta, sob a política `m_own`) e reemite o ticket. A reemissão copia `auth_start_utc` e `mfa_at_utc` (a expiração absoluta **não** reinicia; teste) e o claim sobrevive às reemissões do validador do stamp (`CopyImmutable` ganhou `active_tenant`; teste com avanço de relógio). Sem membership ativa o resultado é `404 TENANT_NOT_FOUND` **idêntico** ao de tenant inexistente e ao de `Guid.Empty` (status, corpo, `Content-Type`, cabeçalhos). Extras além do plano, necessários ao fluxo: `GET /api/v1/session/tenants` (só as memberships **do próprio** usuário: id, slug, nome, papel) e `activeTenantId` em `GET /api/v1/session`.
2. **`TenantContextMiddleware`** (antes da autorização; só em endpoints marcados com `RequireTenantPermission`): tenant do claim, usuário do ticket, **papel da membership no banco** (nunca de claim). Sem tenant ativo, membership desativada/inexistente ou tenant suspenso/offboarding: o **mesmo** `404 TENANT_NOT_FOUND` (decisão: a sessão tem um claim velho; o cliente chama `GET /session/tenants` e `POST /session/tenant`). Anônimo segue para a autorização (`401 AUTH_SESSION_EXPIRED`). `X-Tenant-Id`, query, rota e corpo não são lidos em lugar nenhum (testes de integração e varredura do código-fonte).
3. **Cache de membership** (`MembershipCache`, por instância): chave (tenant, usuário), TTL padrão e máximo **60 s** (`TenantContext:CacheTtl`, validado na partida), `TimeProvider`. Guarda também a **negativa**, para que um ticket antigo não vire uma consulta por requisição. **Purga total** em: qualquer NOTIFY `tenant_changed` (tenant, domínio, cliente de serviço **e** membership), reconexão do listener e escrita local da própria API (imediato mesmo sem listener). Uma purga **durante** uma carga descarta o resultado dessa carga (contador de geração; teste). Medido: **≤ 1 s** na instância que recebe o NOTIFY (duas instâncias, listener em conexão direta, escrita pelo banco) e **≤ 60 s** sem NOTIFY (`FakeTimeProvider`: ainda válido em 59 s, negado em 61 s). A decisão lê `tenant_membership` + `tenant` como `catalog_app` **com contexto** (a RLS vale também aí), em transação `READ ONLY`.
4. **NOTIFY de membership (migration 0004):** triggers `AFTER INSERT/UPDATE/DELETE/TRUNCATE` em `tenant_membership`, mesma função `app.notify_tenant_changed()` (ramo novo, payload `{"tenantId","hosts":[],"kind":"membership"}`), na mesma transação da mudança. O listener **não recarrega o snapshot de hosts** quando o payload é só de membership (nada de domínio mudou; teste conta as cargas), mas **purga o cache de membership**.
5. **Autorização por permissão.** Tabela estática papel → permissão (`RolePermissions`): `members.read` (owner, editor), `members.manage`, `members.invite` e `catalog.write` (`members.manage` e `members.invite` só owner). Uma política ASP.NET por permissão; nenhum endpoint nomeia papel (teste varre todos os endpoints de `/api/v1/tenant`: marca de tenant + política ∈ permissões + sem `Roles`). Nenhuma permissão `platform.*` existe na tabela: **ser owner de A não dá nada de plataforma**, e o `PlatformOperator` só entra em um tenant por **membership** (teste: operador owner em A recebe `404` idêntico ao inexistente para seleção, leitura e escrita em B; operador sem membership não seleciona nem A). O acesso por grant (S5b) é um contexto separado.
6. **RBAC de papel de membership exigido na aplicação (resolve a emenda S1 9 para as rotas que existem).** O banco continua **sem** impedir um editor de virar owner. A aplicação barra: `PUT .../members/{userId}/role` e `DELETE .../members/{userId}` exigem `members.manage`; editor recebe `403 TENANT_ACCESS_DENIED` (teste: tentativas de se promover e de remover owner, estado do banco inalterado). **Convites não existem ainda** (S6): a permissão `members.invite` já é só do owner (teste de unidade na tabela) e a S6 **deve** ligar a rota a `RequireTenantPermission(Permissions.MembersInvite)` e repetir o teste "editor não cria convite owner" na rota real. Lacuna registrada para a S6.
7. **Remoção = desativação.** `DELETE /api/v1/tenant/members/{userId}` põe `status='disabled'` (não apaga: grants referenciam a membership por FK composta); é idempotente. Reativar é da S6 (convite). Mudar papel e desativar escrevem `audit_log` (`member.role_changed`, `member.deactivated`) na mesma transação.
8. **Invariante do último owner.** Dentro da transação, os owners ativos **e o alvo** são travados numa **única instrução** `SELECT ... WHERE (owner ativo OR user_id = alvo) ORDER BY user_id FOR UPDATE`, de modo que todas as operações adquirem os locks na **mesma ordem global** de `user_id`. A primeira versão travava os owners e **depois** o alvo em duas instruções; isso **não** era livre de deadlock (a revisão independente mediu deadlocks reais, mascarados pelo retry do EF a cerca de 1 s cada): com alvo não-owner ou papel mudando no meio, a ordem de aquisição deixava de ser global. Corrigido; teste de stress (20 rodadas x 8 owners + 4 editores x 20 operações simultâneas, entre remover, rebaixar e promover) mede `pg_stat_database.deadlocks`: **9 antes da correção, 0 depois**, sem 500 e sempre >= 1 owner. A segunda operação concorrente espera, reavalia o filtro e enxerga o resultado da primeira. Ordem das checagens: (a) o alvo é owner ativo e é o único → `422 LAST_OWNER_REQUIRED`; (b) o ator ainda é owner ativo (a decisão do middleware pode ter até 60 s; teste rebaixa/desativa o ator direto no banco com o cache quente) → senão `404`; (c) grava. Teste de concorrência determinístico: o teste segura os locks dos owners como administrador, dispara as duas requisições, solta e verifica **um `204` e um `422 LAST_OWNER_REQUIRED`**, sempre com 1 owner.
9. **I4 resolvido (fecha a emenda S1 10 e a S3 15).** `catalog_app` perde **todo** privilégio em `app_user` (a 0001 dava `SELECT (id, email_normalized, status, platform_role)` a qualquer contexto). O único uso era a política `p_sel` de `platform_audit_log`, que passa a chamar `app.is_platform_operator()` (`SECURITY DEFINER`, sem parâmetro: lê só o usuário do **próprio** contexto e devolve um boolean). **Não foi criada view**: nenhuma rota precisa de dado de `app_user` (o DTO de membro tem só `userId`, papel, estado e data; **sem e-mail**). Teste: `has_any_column_privilege` falso, `SELECT` em qualquer contexto → `42501`, e um teste do **conjunto exato** de GRANTs/POLICYs/EXECUTE de `catalog_app` e `catalog_auth` (qualquer privilégio novo quebra o teste e entra por PR com justificativa).
10. **`m_own` só sem tenant no contexto (0004).** Antes, com tenant no contexto, a membership **própria** em **outro** tenant continuava visível pela RLS (só o filtro da aplicação a tirava). Agora `m_own` exige `app.current_tenant_id() IS NULL`; a listagem das próprias memberships (login, seleção) roda sem tenant. Efeito: a RLS **sozinha** devolve só o tenant do contexto, mesmo para quem é membro dos dois (T15).
11. **T15, desenho do teste.** A SQL de produção do `MemberStore` é composta de uma constante `AppFilter`. (a) **Aplicação sozinha:** a mesma SQL roda como **superusuário** (a RLS não vale) com o tenant P e devolve só P; o controle (filtro trocado) devolve P e Q. (b) **RLS sozinha:** a SQL com o filtro trocado por `TRUE` roda como `catalog_app` com contexto P e devolve só P, inclusive para o usuário que é membro de P e Q e mesmo pedindo Q por parâmetro. Limite: prova as consultas de **membros**; as tabelas futuras repetem o padrão.
12. **`app.accept_invitation` confere `tenant.status` (fecha a emenda S1 13).** Convite de tenant `suspended`/`offboarding` falha com o **mesmo** `CT001` (`INVITATION_INVALID`) de convite expirado/usado/inexistente (sem oráculo de status). Para isso `catalog_definer` ganhou `SELECT (id, status)` em `tenant` (sem RLS; nada mais). A rota de convite continua sendo da S6.
13. **`ITenantUnitOfWork` ligado ao contexto:** `ExecuteAsync(AccessMode, trabalho)` monta o `TenantContext` do `AuthenticatedTenant` da requisição; sem contexto lança `TenantContextRequiredException` (falha fechada). Leituras usam `AccessMode.Read` (transação `READ ONLY`). Teste de varredura: nenhum arquivo de `Catalog.Api` chama `new TenantContext(...)`.
14. **Chave de serviço (pendência da S2 fechada):** `GET /api/v1/tenant/members` e `/{userId}` (rota real) com `X-Service-Key` e `X-Catalog-Host` válidos respondem `401 AUTH_SESSION_EXPIRED`; o cookie de sessão válido em `/api/v1/public/site` (sem chave) responde `401 SERVICE_KEY_INVALID`.
15. **Respostas autenticadas:** `Cache-Control: private, no-store` em 200, 400, 401, 403 e 404 de `/api/v1/session` e `/api/v1/tenant` (teste cobre todos). Nenhum DTO de request tem `tenantId`/`role` fora de `SelectTenantRequest.TenantId` (id só para validar) e `ChangeRoleRequest.Role` (entrada legítima da rota só-owner); teste por reflexão, por rota/parâmetros do roteador e pelo OpenAPI. `role` também existe como **filtro de leitura** em `GET /api/v1/tenant/members?role=` (exceção explícita do teste).
16. **Lacunas e riscos registrados:** (a) `catalog_app` mantém `DELETE` em `tenant_membership` e `tenant_invitation` (default privileges da S1); a API não o usa (desativa); revogar fica para a S6, quando o ciclo do convite estiver definido (o teste do conjunto exato documenta). (b) O cache é por instância: uma instância sem NOTIFY (listener caído) mantém uma decisão por **até 60 s** (teto aceito pelo ADR). (c) O NOTIFY via pooler do **Neon** real não foi exercitado (só PgBouncer no Testcontainers; já era a lacuna da S2). (d) A decisão do middleware não olha `app_user.status`: usuário desativado cai pelo `SecurityStamp` (≤ 2 min, B3 [A]). (e) Listagem de membros sem e-mail limita a utilidade para a UI até a S6 decidir o que mais um owner pode ver. (f) `members.read` vale também para editor (lista de ids opacos, sem e-mail). (g) O 404 do middleware para "membership perdida" é igual ao de recurso inexistente: o cliente não distingue; aceito por T11.

17. **Rodada de revisão da S4 (2026-11-24).** Corrigido: deadlock na gestão de membros (item 8); teste da checagem "ator ainda é owner"; teste de que o papel **nunca vem do claim** (ticket forjado com `role`, `ClaimTypes.Role`, `tenant_role` e permissões como claims → editor segue `403`); `tenantId`/`userId` voltaram aos logs (ids opacos, sem e-mail; teste de log); cursor `after` no teste T15 de "aplicação sozinha"; a escrita no cache de membership e a purga são atômicas entre si (lock). **Pendências com dono:** (a) **S6 (Backend):** revogar `DELETE` de `catalog_app` em `tenant_membership` e `tenant_invitation` (default privileges da S1; a API desativa em vez de apagar). (b) **S6/S7 (Backend):** JSON malformado em corpo de endpoint de sessão/tenant responde 400 sem `problem+json` padronizado (hoje é o 400 padrão do framework). (c) **S5b (Backend):** a purga do cache de membership é total (qualquer NOTIFY); refinar por `tenantId` do payload `kind=membership` só vale com muitas instâncias/tenants (hoje o cache é pequeno e o TTL é 60 s).

### Pendências registradas pela revisão (dono / fatia)
| # | Pendência | Dono | Fatia |
|---|---|---|---|
| N3 | Cadastro de domínio: bloquear single-label, `localhost`, IP em hexadecimal/decimal e duplicata Unicode x punycode; homóglifos e lista de bloqueio | Backend | S5c |
| N4 | Nada impede gravar hash de chave fraca em `service_client`; SHA-256 sem sal/KDF permite brute-force offline de chave curta. Mitigação: README (`openssl rand`) e CLI/procedimento de plataforma na S5c que gere a chave e grave o hash; opcional HMAC com pepper fora do banco. Baixa severidade | Backend | S5c |
| R1 | BFF do storefront: cache por host e limite por IP do visitante (risco aceito: host público martelado fica em 429 só para si) | Frontend/Backend | F2-06 |
| — | ~~Repetir "a chave de serviço não autoriza `/api/v1/tenant/*`" na rota real~~ **feito na S4** (emenda S4 14) | Backend | S4 |
| — | Cabeçalho confiável da Vercel/Next ("não verificado") | Frontend/Backend | F2-06 |

## Evidências
Documentação apenas. Ambiente: SDK .NET 10.0.400, Docker 20.10.22 com daemon respondendo, sem `psql` local. Fontes externas na tabela do início. **Ainda "verificar":** se `pg_notify` emitido por conexão pooled do Neon é entregue (S1/S2); qual cabeçalho da Vercel/Next entrega o host confiável (S2); valor padrão exato de `ValidationInterval` no ASP.NET Core 10; se o Neon aceita criar papel `BYPASSRLS` e se `LISTEN` permanente impede suspensão do compute; opções de Npgsql com PgBouncer; garantia de uso único do token de reset por stamp; aplicação do art. 15 do Marco Civil; maturidade de passkeys no Identity do .NET 10.

## Condição de revisão
Rever com SSO, mais de 10 tenants ou NOTIFY instável, se o provedor inviabilizar `set_config` por transação, se a revogação de sessão individual virar requisito, ou após incidente de auth/tenancy. Mudança em RLS ou no modelo de papéis exige novo ADR.
