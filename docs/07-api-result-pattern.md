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
| TENANT_ACCESS_DENIED | 403 | Você não tem permissão para esta operação. (só membro sem a PERMISSÃO da rota, p.ex. editor em gestão de membros; recurso de outro tenant e tenant sem acesso são `TENANT_NOT_FOUND` 404; S4) |
| TENANT_NOT_FOUND | 404 | Não encontrado. (inexistente, de outro tenant, sem membership ativa ou tenant suspenso: sempre a mesma resposta; S4) |
| LAST_OWNER_REQUIRED | 422 | A loja precisa de ao menos um proprietário. (desativar ou rebaixar o último owner ativo; S4) |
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
| CONFLICT | 409 | Já existe um registro com esses dados. (slug de tenant ou hostname já em uso; S5c) |
| STATE_INVALID | 409 | Esta operação não é possível no estado atual. (suspender tenant já suspenso, convidar o primeiro owner de tenant que já tem owner, registrar domínio em tenant suspenso; S5c) |
| LIMIT_REACHED | 422 | Limite atingido. Conclua ou remova itens pendentes e tente novamente. (5 domínios pendentes por tenant; 3 convites de primeiro owner pendentes por operador e tenant; S5c) |
| DOMAIN_VERIFICATION_FAILED | 422 | Não foi possível confirmar o domínio. Confira o código e o prazo. (token errado e pending vencido: a mesma resposta; S5c) |
| SERVICE_UNAVAILABLE | 503 | Serviço temporariamente indisponível. Tente novamente. (extra da S2: snapshot de resolução de tenant ainda não carregado, limpo na reconexão do listener ou vencido; falha fechada. S5a: também o semáforo global do PBKDF2 sem vaga em `Auth:Hashing:QueueTimeout`, antes de contar qualquer falha. Sempre com `Retry-After: 5`) |
| AUTH_INVALID_CREDENTIALS | 401 | E-mail ou senha incorretos. (login: senha errada, e-mail inexistente, conta bloqueada, e-mail não confirmado ou usuário desativado: **a mesma resposta**, sem revelar a causa; S3) |
| AUTH_SESSION_EXPIRED | 401 | Sua sessão expirou. Entre novamente. (sem cookie, ticket ocioso (2 h), limite absoluto (12 h usuário, 4 h operador), stamp rotacionado, ticket de outro ambiente; S3) |
| AUTH_MFA_REQUIRED | 401 | Confirme o segundo fator para continuar. (login com senha certa e 2º fator ativo: grava só o cookie `__Host-cat.2fa`, e o código é verificado em `POST /session/two-factor`; operador sem 2º fator: sem cookie algum; S3/S5a) |
| AUTH_REAUTH_REQUIRED | 401 | Confirme sua senha para continuar. (ação sensível sem reautenticação por senha nos últimos 5 min: mudar papel, remover membro, cadastrar 2º fator; o cliente chama `POST /session/reauth` e repete; S5a) |
| PASSWORD_RESET_INVALID | 422 | Link de redefinição inválido ou expirado. Peça um novo. (token expirado (30 min), usado, adulterado, de outro usuário, usuário inexistente ou conta não confirmada: **o mesmo erro**; S5a) |
| MFA_CODE_INVALID | 401 | Código inválido ou expirado. (2º fator: código errado, TOTP reusado no mesmo passo, código de recuperação já usado, ou 2º fator bloqueado: **a mesma resposta**; S5a) |
| MFA_STATE_INVALID | 422 | Operação indisponível para o estado atual do segundo fator. (cadastrar com o 2º fator já ativo, confirmar sem cadastro pendente, desativar sem estar ativo ou **desativar o de operador**; S5a) |
| AUTH_RATE_LIMITED | 429 | Muitas tentativas. Tente novamente em instantes. (login: 10/min por IP, a 11ª recebe 429 com `Retry-After`; pedido de redefinição 5/h por IP; confirmação 10/h por IP; 2º fator 10/min por IP; S3/S5a) |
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

## Contrato de redefinição de senha, 2º fator e reautenticação (F2-01 S5a)
Tudo sob `/api/v1`; mutações exigem `Origin` permitida e `X-XSRF-TOKEN` (como o login); respostas com `Cache-Control: private, no-store` (inclusive 202, 4xx e 5xx). Nenhum exemplo de segredo no OpenAPI.
```
POST /api/v1/password/reset          anônimo; {"email"}
                                     -> 202 {"accepted":true}  IGUAL (status, corpo, cabeçalhos, caminho e nº de consultas) para e-mail existente, inexistente,
                                        não confirmado ou desativado; o e-mail é enfileirado e a resposta NÃO espera o envio
                                     -> 429 AUTH_RATE_LIMITED (5/h por IP; por identificador, 3/h, só deixa de enviar, sem mudar a resposta) | 400 VALIDATION_FAILED
POST /api/v1/password/reset/confirm  anônimo; {"userId","token","newPassword"}
                                     -> 204 | 422 PASSWORD_RESET_INVALID | 400 VALIDATION_FAILED (política de senha, só com token válido) | 429 | 503
POST /api/v1/session/two-factor      cookie __Host-cat.2fa; {"code"}   (TOTP de 6 dígitos ou código de recuperação XXXXX-XXXXX)
                                     -> 200 {"userId","requestToken"} + __Host-cat.sid COM mfa_at_utc, apaga __Host-cat.2fa
                                     -> 401 MFA_CODE_INVALID | AUTH_SESSION_EXPIRED (sem cookie intermediário válido) | 429
POST /api/v1/session/reauth          sessão; {"password"} -> 204 (claim reauth_at_utc; vale 5 min) | 401 AUTH_INVALID_CREDENTIALS | 503
GET  /api/v1/mfa                     sessão -> 200 {"enabled","pending","recoveryCodesRemaining"}
POST /api/v1/mfa/setup               sessão + reauth recente -> 200 {"secret","otpAuthUri"}  (segredo base32 e URI para QR: SÓ nesta resposta)
POST /api/v1/mfa/confirm             sessão; {"code"} -> 200 {"recoveryCodes":[10 códigos, SÓ nesta resposta]} | 401 MFA_CODE_INVALID | 422 MFA_STATE_INVALID
POST /api/v1/mfa/disable             sessão; {"password","code"} -> 204 | 401 AUTH_INVALID_CREDENTIALS | 401 MFA_CODE_INVALID | 422 MFA_STATE_INVALID (operador)
POST /api/v1/mfa/recovery-codes      sessão; {"password","code"} -> 200 {"recoveryCodes":[...]} (os antigos deixam de valer)
```
- **Reset:** token protegido (Data Protection), atrelado ao usuário e ao `SecurityStamp`, válido `Auth:Reset:TokenLifespan` (30 min, relógio `TimeProvider`), de **uso único** (a troca de senha rotaciona o stamp e derruba as sessões). O link do e-mail usa **sempre** `Auth:Reset:BaseUrl` (nunca `Host`/`X-Forwarded-Host`) e leva `uid` e `token` no **fragmento** (`#`), que não vai a servidor, log de proxy nem `Referer`. Conta não confirmada ou desativada não recebe link nem aceita token. A redefinição **não** confirma e-mail.
- **2º fator:** TOTP RFC 6238 (SHA-1, 6 dígitos, 30 s, tolerância ±1 passo). O mesmo passo nunca vale duas vezes (`totp_last_step`, UPDATE condicional). 5 erros (TOTP ou recuperação) bloqueiam **por usuário** por 15 min, **independente** do lockout de senha; durante o bloqueio nem o código certo vale e a resposta é a de um código errado. Códigos de recuperação: 10, só em HMAC no banco, uso único. Desativar e regenerar exigem **senha e 2º fator**; ativar, desativar e regenerar rotacionam o `SecurityStamp` (a sessão que agiu segue com ticket novo). Operador não desativa o próprio 2º fator.
- **Operador:** sem 2º fator não recebe sessão **nem** cookie intermediário; o cadastro dele é só pela CLI (`catalog-cli enroll-mfa --email E [--replace]`, ver `services/api/README.md`).
- **Avisos por e-mail** (porta `IEmailSender`, hoje FALSA): link de redefinição, senha alterada, 2º fator ativado/desativado, códigos regenerados, código de recuperação usado, conta bloqueada (no máx. 1/h por conta) e 2º fator bloqueado.

## Contrato de operador, grants e auditoria de plataforma (F2-01 S5b)
Tudo sob `/api/v1`; mutações exigem `Origin` permitida e `X-XSRF-TOKEN`; respostas com `Cache-Control: private, no-store`. **Operador** = ticket com `platform_role=operator`; ação de plataforma exige o 2º fator **recente** (`mfa_at_utc` ≤ 10 min, senão `401 AUTH_MFA_REQUIRED`).
```
POST /api/v1/platform/mfa/verify            operador; {"code"} -> 204 (renova mfa_at_utc) | 401 MFA_CODE_INVALID | 429
POST /api/v1/platform/grants                operador + 2º fator recente; {"tenantSlug","scope":"read|write","reason","minutes","emergency"}
                                            -> 201 {"id","tenantSlug","scope","status","emergency","reason","startsAt","expiresAt"}
                                               normal: status=requested (owner avisado); emergência (só read, <= 60 min): status=approved, owner avisado + alerta
                                               emergência: 429 RATE_LIMITED também no cooldown após o owner revogar uma emergência do mesmo (operador, tenant) e no teto diário por operador/tenant
                                            -> 400 VALIDATION_FAILED | 404 TENANT_NOT_FOUND | 403 (não é operador) | 429 RATE_LIMITED
GET  /api/v1/platform/grants                os PRÓPRIOS grants -> 200 {"items":[...]}
POST /api/v1/platform/grants/{id}/cancel    cancela o PRÓPRIO pedido ainda requested -> 204 | 404 (qualquer outro caso)
POST /api/v1/platform/grants/{id}/activate  passa a operar no tenant do grant (aprovado, dentro da janela, do operador) -> 200 | 404 (o mesmo para todo caso)

GET  /api/v1/tenant/grants                  owner (grants.manage) -> 200 {"items":[...]}
POST /api/v1/tenant/grants/{id}/approve     owner + reautenticação recente -> 200 | 404 (outro tenant, emergência, vencido, não pedido)
POST /api/v1/tenant/grants/{id}/revoke      owner + reautenticação recente -> 204 | 404
```
- **Contrato de ciclo de vida do tenant e domínios (S5c).** Operador (todas com 2º fator recente e limite de mutações; fora disso `401 AUTH_MFA_REQUIRED`/`429`; não operador `403`):
```
GET  /api/v1/platform/tenants                          -> 200 {"items":[{id,slug,displayName,status,createdAt}]}   (até 200)
POST /api/v1/platform/tenants                          {slug,displayName} -> 201 | 400 VALIDATION_FAILED | 409 CONFLICT (slug)
POST /api/v1/platform/tenants/{id}/suspend             -> 200 | 404 | 409 STATE_INVALID      (active -> suspended; o host passa a dar 404)
POST /api/v1/platform/tenants/{id}/reactivate          -> 200 | 404 | 409 STATE_INVALID      (suspended -> active)
POST /api/v1/platform/tenants/{id}/owner-invitations   {email} -> 202 {invitationId} (o link vai SÓ por e-mail) | 400 | 404 | 409 STATE_INVALID (já tem owner/suspenso) | 422 LIMIT_REACHED (3 pendentes)
GET  /api/v1/platform/tenants/{id}/domains             -> 200 {"items":[{id,hostname,status,isPrimary,expiresAt,verifiedAt}]}
POST /api/v1/platform/tenants/{id}/domains             {hostname} -> 201 {id,hostname,status:"pending",expiresAt,txtName,txtValue} (txtValue = token, SÓ aqui)
                                                       | 400 VALIDATION_FAILED (host proibido) | 404 | 409 CONFLICT (hostname em uso) | 409 STATE_INVALID | 422 LIMIT_REACHED (5 pendentes)
POST /api/v1/platform/domains/{id}/verify              {token,primary?} -> 200 | 400 | 404 (não é pending) | 409 STATE_INVALID | 422 DOMAIN_VERIFICATION_FAILED (token errado = vencido)
POST /api/v1/platform/domains/{id}/remove              -> 204 | 404
```
  Owner (permissão `domains.manage`, só owner; mutações exigem reautenticação recente e têm limite): `GET /api/v1/tenant/domains` (sem removidos e sem token), `POST /api/v1/tenant/domains {hostname}` (mesmas respostas do registro, pending de 7 dias, 5 pendentes) e `POST /api/v1/tenant/domains/{id}/cancel` (só pending do PRÓPRIO tenant: `204` | `404` igual ao inexistente). O owner nunca verifica. Nenhum corpo carrega `tenantId` ou papel.
- **Sem grant vigente** o operador não alcança nada do tenant (`404 TENANT_NOT_FOUND` igual ao de inexistente), mesmo sendo owner de outro tenant. Com `activate`, as rotas de tenant que o papel `platform_read` permite (hoje só `GET /api/v1/tenant/members` e `/{userId}`) valem **enquanto o grant estiver `approved` e dentro da janela**: o grant é relido a cada requisição, sem cache (revogar/vencer vale na seguinte).
- **Cada** requisição de operador a um tenant grava `audit_log` (`actor_kind='operator'`) em transação própria, confirmada **antes** do dado; falha da auditoria = `503 SERVICE_UNAVAILABLE` e nenhum dado.
- Operador com grant **não** gerencia membros nem grants (`403 TENANT_ACCESS_DENIED`); grant `read` roda em transação `READ ONLY`.
- Mutações administrativas (papel, remoção, aprovar/revogar, pedir/cancelar/ativar): `Auth:Mutations:PerUserPerMinute` (60) por usuário, excedente `429 RATE_LIMITED` + `Retry-After`.

## Contrato de tenant ativo e membros (F2-01 S4)
Tudo sob `/api/v1`, com cookie de sessão; respostas com `Cache-Control: private, no-store`. O tenant **nunca** é parâmetro: vem do claim `active_tenant` do ticket (gravado pelo servidor) e da membership no banco. `tenantId` em rota, query ou corpo e `X-Tenant-Id` não existem no contrato e são ignorados.
```
GET  /api/v1/session/tenants     sessão -> 200 {"items":[{"tenantId","slug","displayName","role"}]}   (só as memberships ATIVAS do próprio usuário)
POST /api/v1/session/tenant      sessão + X-XSRF-TOKEN + Origin; {"tenantId"}
                                 -> 200 {"tenantId","slug","displayName","role"} + novo Set-Cookie __Host-cat.sid
                                 -> 404 TENANT_NOT_FOUND (sem membership ativa = tenant inexistente = Guid vazio: resposta idêntica) | 400 VALIDATION_FAILED (sem tenantId)
GET  /api/v1/session             -> 200 {"userId","authStartUtc","isOperator","activeTenantId"}

GET    /api/v1/tenant/members?limit=&after=&role=&status=   members.read
         -> 200 {"items":[{"userId","role","status","joinedAt","isSelf"}],"nextCursor"}   (limit 1-200, padrão 50; cursor = nextCursor)
GET    /api/v1/tenant/members/{userId}                      members.read   -> 200 {...} | 404 TENANT_NOT_FOUND
DELETE /api/v1/tenant/members/{userId}                      members.manage -> 204 (status='disabled'; idempotente) | 422 LAST_OWNER_REQUIRED | 401 AUTH_REAUTH_REQUIRED (S5a)
PUT    /api/v1/tenant/members/{userId}/role  {"role":"owner|editor"}  members.manage -> 200 {...} | 422 LAST_OWNER_REQUIRED | 401 AUTH_REAUTH_REQUIRED (S5a)
```
- **Sem tenant ativo, membership desativada, tenant suspenso ou membership de outro tenant** → `404 TENANT_NOT_FOUND` (o mesmo corpo do recurso inexistente). O cliente chama `GET /session/tenants` e `POST /session/tenant`.
- **Membro de outro tenant e id inexistente** em `/members/{userId}` → `404 TENANT_NOT_FOUND` **idêntico** (status, corpo, `Content-Type`, cabeçalhos exceto `traceId`; mesmo número de consultas). `userId` que não é GUID → `400 VALIDATION_FAILED`.
- **Papéis → permissões:** owner: `members.read`, `members.manage`, `members.invite`, `catalog.write`; editor: `members.read`, `catalog.write`. Editor chamando gestão de membros → `403 TENANT_ACCESS_DENIED`. Papel de plataforma (`PlatformOperator`) não concede permissão de tenant.
- O DTO de membro não traz e-mail, hash nem dado de outro tenant. O último owner ativo não sai nem é rebaixado (`422 LAST_OWNER_REQUIRED`), inclusive sob concorrência.
- A chave de serviço (`X-Service-Key`) **não** autoriza estas rotas (`401 AUTH_SESSION_EXPIRED`), e o cookie de sessão não autoriza `/api/v1/public/*`.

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
