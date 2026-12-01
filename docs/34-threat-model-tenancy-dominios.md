# 34 — Threat model: tenancy e domínios (F0-05)

**Status:** aprovada pelo proprietário em 2026-11-13 (ADR-0002 aceito); decisões abertas ao final continuam pendentes.
**Planejamento F2-01 (2026-11-14):** controles marcados "em F2-01" na seção abaixo estão **planejados** no ADR-0003 (PROPOSTA, `docs/35`) e no plano `docs/36`; nenhum está implementado nem aprovado.
**Escopo:** resolução de tenant por hostname, isolamento entre lojas, cache, sessões, uploads e onboarding de domínios. Decisão correspondente: ADR-0002 em `docs/21-adr-inicial.md`. Base: `docs/05`, `docs/10` e `docs/11`.

## O que existe hoje (F1) e o que é requisito futuro
Não há API, banco, `proxy.ts`, leitura de `Host` nem `TenantDomain` no código. O storefront carrega **um** arquivo `SiteConfig` (`SITE_CONFIG_PATH`, padrão `clients/empadas/site-config.example.json`). Portanto:

- **Implementado (F1):** falha fechado da configuração: `CATALOG_ENV` explícito (`env.ts`), `publishErrors` bloqueando demo, não publicável, placeholders `[...]` e imagens que não sejam arquivo interno (`validate.ts`, `load.ts`). Um deploy = uma loja, então não existe fallback entre lojas: é estrutural, não um controle de código.
- **Controle de F1 para host:** o projeto Vercel só recebe os domínios aprovados; previews e `*.vercel.app` ficam protegidos por Deployment Protection ou `noindex` e fora do go-live. Verificação é manual, no checklist de go-live (`docs/19-go-live.md`).
- **Todo o resto abaixo é requisito de F2 em diante.** A coluna "Estado" diz o que já existe; nada marcado "Requisito" deve ser descrito como entregue.
- **Fragilidade conhecida:** o padrão de `SITE_CONFIG_PATH` aponta para o arquivo de exemplo; um deploy de produção sem a variável só falha porque `isDemo=true`. Follow-up: exigir `SITE_CONFIG_PATH` explícito em produção.

## Ativos
Dados do catálogo; mapeamento hostname → tenant; credenciais e sessões; uploads; caches de página/consulta; dados pessoais (contatos, membros); segredos (chaves de banco e R2 por ambiente, nunca no cliente).

## Fronteiras de confiança
1. Navegador → storefront: hostname e cabeçalhos **não confiáveis**.
2. Storefront → API: contexto de tenant montado no servidor.
3. Admin → API: tenant vem da membership autenticada.
4. API → PostgreSQL / armazenamento de objetos.
5. Plataforma → provedores de domínio, DNS e TLS.

## Ameaças e controles
Fase: quando o controle precisa existir. Estado: **Impl.** (já no código) ou **Req.** (requisito futuro). Quando o teste for manual em F1, vira passo do checklist de go-live.

| # | Ameaça | Controle exigido | Fase | Estado | Teste que prova |
|---|---|---|---|---|---|
| T1 | `Host` desconhecido cai em loja padrão | Resolver só `TenantDomain` com `Status=Verified`; sem fallback; resposta única para desconhecido/pendente/removido (404). Suspenso: 404 também, para não revelar existência. | F2 | Req. (F1: estrutural, 1 deploy = 1 loja) | Unidade, integração e E2E (linha "Domínio não verificado" do doc 10) |
| T2 | `X-Forwarded-Host` forjado | Usar apenas o `Host` entregue pela plataforma de hospedagem (Vercel) e ignorar `X-Forwarded-Host` vindo do cliente; documentar o header lido | F2 | Req. | Integração: header forjado não muda o tenant. F1 manual: `curl` com Host forjado ao host Vercel devolve o domínio canônico ou 404 |
| T3 | Variação de Host contorna a lista ou duplica cache | Aceitar só: minúsculas, porta, ponto final e IDN→punycode. Rejeitar (400) múltiplas entradas, vírgula, espaço, `@`, `#` e caracteres de controle. Rejeitar homóglifos mistos no cadastro | F2 | Req. | Unidade: tabela de entradas → tenant ou rejeição |
| T4 | Usuário da loja A lê ou altera recurso da B por ID (BOLA) | Toda consulta/comando escopado por `TenantId` da membership; FK composta **obrigatória** nas tabelas filhas de entidade de tenant (exceção justificada no PR) | F2 | Req. | Unidade, integração, E2E (matriz doc 10). Integração: INSERT cross-tenant falha no banco |
| T5 | `tenantId` no corpo ou URL é aceito | Ignorar; tenant só do contexto autenticado | F2 | Req. | Integração |
| T6 | Cache de consulta serve tenant errado | Chave sempre com `TenantId`, hostname e versão de publicação; tag global de loja proibida | F2 | Req. | Integração: dois tenants com mesmo slug não se misturam |
| T7 | Takeover de domínio (DNS antes da verificação; órfão após remoção) | Cadastro nasce `Pending`; `Verified` só após prova de controle, rota e HTTPS. Token TXT único, expirável e não reutilizável. Ao remover/suspender: remover do projeto Vercel, orientar o cliente a apagar o DNS e conferir periodicamente domínios Vercel × `TenantDomain` | F1 manual / F4 automação | Req. | F1: passos de onboarding e offboarding no go-live. F4: job de inventário |
| T8 | Operador de tenant mapeia domínio de terceiro | Sem prova de controle, nada habilita; na F1 só operador da plataforma | F1/F2 | Req. | Integração |
| T9 | Upload malicioso (MIME falso, imagem gigante, SVG com script) | Validar assinatura real; limite de bytes e pixels; reprocessar; nome aleatório; objeto privado até validado; **SVG proibido** | F2 | Req. | Unidade e integração (linha "Imagem com tipo falso" do doc 10) |
| T10 | Objeto de uma loja acessível por outra | Prefixo por tenant na chave; presigned URL com `Content-Type`, `Content-Length` e chave fixos e expiração curta (minutos); bucket sem listagem pública; domínio de mídia separado do domínio das lojas | F2 | Req. | Integração: presigned de A não grava no prefixo de B |
| T11 | Enumeração por mensagens de erro | Mesma resposta para "não existe" e "sem permissão"; `ProblemDetails` sem detalhe técnico | F2 | Req. | Integração |
| T12 | Falha TLS ou redirect canônico quebrado | Alerta com 21 dias para expirar; smoke pós-deploy: 200 no apex e 301 do `www` | F1 | Req. (manual no go-live) | Passo do checklist de go-live |
| T13 | Logs com PII, tokens ou formulário | Log estruturado só com `tenantId` não pessoal e `traceId`; redação automática de `email`, `phone`, `authorization`, `cookie` | F2 | Req. | Teste automatizado do logger |
| T14 | Conteúdo de demonstração publicado como real | `CATALOG_ENV` falha fechado e `publishErrors` | F1 | **Impl.** | `tests/env-load.test.ts`, `tests/site-config.test.ts` e job `storefront-checks` do CI, parte do check agregado `storefront` (passo "Build de produção deve falhar com dados de demonstração") |
| T15 | Defesa só na aplicação falha silenciosamente | Avaliar RLS como defesa adicional, após testar contexto com pool de conexões. Decisão no início da F2 | F2 | Req. | Integração com Testcontainers |
| T16 | Cache de rota/ISR e da CDN servem página de outro tenant | Não renderizar página por tenant como estática/ISR sem o tenant na rota: `proxy.ts` reescreve o Host verificado para segmento de rota por tenant, de modo que o cache de rota e o da CDN fiquem por tenant. `Cache-Control` público só em conteúdo sem sessão; respostas autenticadas `private, no-store`; `revalidateTag`/`revalidatePath` sempre por tenant | F2 | Req. | E2E: dois hostnames no mesmo deploy, HTML comparado após aquecer o cache e após revalidar um só tenant |
| T17 | Cookie de sessão compartilhado entre tenants | Cookies host-only (sem `Domain`), prefixo `__Host-`, `Secure`, `HttpOnly`, `SameSite=Lax` ou `Strict`. Se houver subdomínios da plataforma por tenant, entrar na Public Suffix List ou usar host separado para o admin | F2 | Req. | Integração/E2E: cookie de A não é enviado a B |
| T18 | CORS permissivo / CSRF no admin | CORS por allowlist exata (hostnames `Verified` + origem do admin), sem `*` e sem refletir `Origin`; mutações por cookie exigem token CSRF ou checagem de `Origin`/`Sec-Fetch-Site` | F2 | Req. | Integração: `Origin` de outro tenant negado |
| T19 | Open redirect e canonical apontando para fora | Redirect canônico e `returnTo` só para hostnames `Verified` do mesmo tenant ou caminho relativo. `seo.canonicalUrl` deve pertencer a domínio verificado do tenant (F1: igual ao domínio do go-live). `publishErrors` deve rejeitar `//host` e `\` | F1 (canonical e `//`) / F2 | **Parcial**: hoje o canonical só exige `https://` e `startsWith("/")` aceita `//host` (bug a corrigir) | Unidade com `//evil.com`, `https://evil.com`, `/\evil.com` |
| T20 | SSRF por upload via URL | Upload só por arquivo (presigned PUT); nenhuma busca de URL do usuário no servidor. Import por URL, se vier: apenas `https`, bloquear IP privado, link-local e metadata, sem redirects, DNS fixado e limite de tamanho/tempo | F2 | Req. | Integração com `http://169.254.169.254`, `localhost` e redirect para IP interno |
| T21 | Enumeração por volume, DoS ao banco por Hosts aleatórios, força bruta | Rate limit por IP+tenant+rota (login, reset, upload, mutações); cache negativo curto para Host desconhecido (TTL máx. 60 s, com purge ativo ao suspender ou remover um domínio); mesma resposta e latência aproximada para tenant inexistente e suspenso | F2 | Req. | Integração: rajada de Hosts aleatórios não gera consultas ilimitadas |
| T22 | Operador da plataforma acessa ou personifica tenant sem rastro | Acesso a dados de tenant só por papel separado, com motivo, tempo limitado, **MFA obrigatório** e auditoria imutável (`tenantId`, ator, ação); sem impersonação silenciosa; o tenant enxerga o acesso | F2 | Req. | Integração: ação de operador gera registro de auditoria |
| T23 | Dados pessoais retidos após saída do cliente; backup reabre tenant excluído | Exportação e exclusão por tenant (dados, objetos R2, caches, logs com `tenantId`) com prazo definido; backups com retenção máxima documentada e registro de exclusões a reaplicar após restauração; chaves e bancos separados por ambiente, **incluindo previews** (nunca banco ou bucket de produção em preview) | F2/F4 | Req. | Runbook de offboarding executado em staging |

Controles gerais de F2: CSP e cabeçalhos de segurança (doc 11) como barreira contra XSS entre tenants.

## Estado planejado em F2-01 (ADR-0003 e plano `docs/36`)
Nada abaixo é entregue: a coluna "Estado" da tabela de ameaças continua **Req.** até haver código, teste verde e revisão. "Em F2-01" quer dizer que o cartão F2-01 deve entregar e provar o controle; a fatia é a do plano.

| # | Situação no planejamento | Fatia do plano | Observação |
|---|---|---|---|
| T1, T2, T3 | **Em F2-01** | S2 | Resolução na API por `X-Catalog-Host` + chave de serviço; `X-Forwarded-Host` ignorado; normalizador com tabela de entradas |
| T4 | **Em F2-01** (parcial) | S1, S4 | FK composta e RLS nas tabelas de tenancy; o padrão vale para o catálogo (F2-03+), que ainda não existe |
| T5 | **Em F2-01** | S4 | Tenant só do contexto da sessão |
| T6 | **Em F2-01** (parcial) | S2 | Chave do cache de resolução; cache de dados do catálogo fica para F2-03/F2-06 |
| T7, T8 | **Em F2-01** (parcial; S5c implementada, aguardando revisão) | S5c | Verificação por operador com MFA e auditoria (`app.verify_domain`, token de DNS de uso único com hash no banco, `pending` de 7 dias, cadastro sem rótulo único/IP/escrita mista); prova de controle de DNS segue manual (F1) e automática na F4. Notas para a F4: a verificação automática precisa tratar SSRF (resolver/consultar só hosts públicos, sem redirects, DNS fixado) e *squatting* de hostname (`pending` expira em 7 dias; hostname único entre domínios não removidos) |
| T11 | **Em F2-01** | S0, S3–S6 | 404 idêntico entre inexistente e sem acesso; login/reset sem diferença |
| T13 | **Em F2-01** | S0 | Redação de log com teste de sentinelas |
| T15 | **Em F2-01** (decisão proposta: SIM) | S1, S4 | RLS com `set_config(..., true)` por transação; teste de pool |
| T17 | **Em F2-01** | S3, S7 | Cookie `__Host-cat.sid` com `SameSite=Strict` (proposta: refina o "Lax ou Strict" da tabela); domínios de lojas fora do domínio registrável do admin/API; teste de cabeçalho cru e de navegador |
| T18 | **Em F2-01** | S3 | Allowlist exata, CSRF em três camadas |
| T21 | **Em F2-01** | S2, S3, S5a | Rate limit, lockout, cache negativo ≤30 s, purge por NOTIFY |
| T22 | **Em F2-01** | S5b | `platform_access_grant` com aceite do owner (emergência só leitura ≤ 1 h), MFA obrigatório, auditoria imutável |
| T9, T10, T20 | Fora de F2-01 (F2-05) | — | Upload; T20 também cobre SSRF da verificação automática de domínio (F4) |
| T16 | Fora de F2-01 (F2-06) | — | Depende do `proxy.ts` e do storefront |
| T19 | Parcial/fora | — | `returnTo` e canonical de F2 entram quando houver redirect no admin; bug `//host` segue o follow-up |
| T12, T14 | Sem mudança | — | F1 |
| T23 | Fora de F2-01 (parcial em S8, job de retenção) | — | Offboarding e runbook ficam para F2/F4 |

## Casos adversos para a suíte (F2–F4)
Os de `docs/05` mais: `Host` duplicado ou com `@`/`#`/controle, IDN homógrafo, requisição direta ao IP do origin, `Host` diferente do SNI, previews `*.vercel.app`, cookie de A enviado a B, `Origin` de outro tenant, redirect aberto, URL de upload para `169.254.169.254`, tenant suspenso com cache quente, domínio removido com cache quente, dois tenants com mesmo slug, CNAME de domínio alheio, mudança concorrente do domínio primário.

## Riscos residuais aceitos na F1
- Domínio configurado manualmente: risco de erro humano. Mitigação: checklist de go-live com os passos de T7, T12 e do controle de host.
- Dependência do provedor (Vercel) para domínios e TLS; revisão prevista no ADR-0001.

## Decisões a tomar antes da F2 (com dono)
| Decisão | Dono | Quando |
|---|---|---|
| Quem é o operador autorizado a habilitar domínios e acessar dados de tenant | Proprietário | Antes de iniciar a F2 — **proposta de papel no ADR-0003 (Q3); a pessoa segue pendente** |
| Retenção de logs (prazo) | Proprietário + orientação jurídica | Antes de iniciar a F2 — **prazos propostos no ADR-0003 (Q1); pendente** |
| Adotar RLS (T15) | Tech Lead, com ADR | Início da F2 — **proposta SIM no ADR-0003 (Q4); aguarda aprovação** |

## Revisão técnica
- **Revisor:** agente de segurança independente (não autor do documento). **Commit revisado:** `10a75a7`.
- **Resultado:** não aprovado na primeira rodada (4 bloqueadores, 8 importantes).
- **Resposta:** esta versão (a) explicita o escopo real de F1 versus requisito futuro; (b) acrescenta fase e estado por ameaça; (c) acrescenta T16–T23 (cache ISR/CDN, cookies, CORS/CSRF, open redirect, SSRF, rate limit, operador, LGPD e previews); (d) define 404 único para host desconhecido ou suspenso, TTL de cache e tabela de normalização de Host; (e) corrige o bug de `//host` em `publishErrors`.
- **Aprovação humana do ADR-0002:** concedida pelo proprietário no chat da sessão em 2026-11-13.
