# ADR-0001 — Monólito modular, multi-tenant compartilhado e entrega por fases

- **Status:** proposta para aprovação humana
- **Data:** 2026-11-12
- **Contexto:** criar catálogo reutilizável rapidamente, primeira loja de empadas, depois administração e estoque.

## Decisão proposta
- `storefront` Next.js, `admin` React+Vite, `api` .NET 10 LTS modular, PostgreSQL único com TenantId obrigatório, R2 para mídia.
- Deploy principal Vercel Pro + Fly.io + Neon, submetido à revisão de custo e requisitos operacionais.
- F1 usa `SiteConfig` em arquivo, componentes genéricos e conteúdo real do cliente; F2 adiciona backend persistente; F3 estoque; F4 onboarding/domínios automatizados.
- Domínios próprios são previstos na arquitetura desde o início, inicialmente configurados manualmente.

## Alternativas consideradas
1. WordPress com plugins: entrega rápida, mas personalização multi-tenant e governança de código menos alinhadas ao objetivo de plataforma própria.
2. Vite SPA para storefront: simples, mas exige planejamento adicional para SEO/SSR em catálogo público.
3. Microserviços por catálogo/estoque: custos e coordenação desnecessários no início.
4. Banco por cliente: isolamento forte, mas maior custo/complexidade de migração e operação para pequenos clientes.

## Consequências
- Exige rigor em controle de tenant e cache.
- Vercel oferece domínios e SSL, mas há lock-in e plano comercial.
- F1 sai sem painel/estoque, evitando bloqueio da venda real do cliente.
- Uma falha global pode afetar mais de um tenant; monitoramento, versões e rollback tornam-se obrigatórios.

## Critério de revisão
Revisar quando atingir 10+ tenants, exigências regulatórias específicas, custo alto por domínio ou problema operacional comprovado. Número de tenants não implica migração automática.


---

# ADR-0002 — Resolução de tenant por hostname verificado, falha fechado

- **Status:** aceita (2026-11-13)
- **Data:** 2026-11-13
- **Autor:** Claude (Tech Lead)
- **Revisor técnico:** agente de segurança independente, commit revisado 10a75a7; achados respondidos em docs/34, seção Revisão técnica
- **Aprovador:** proprietário do projeto, aprovação registrada no chat da sessão em 2026-11-13. As decisões abertas do doc 34 (operador autorizado, retenção de logs, RLS) seguem pendentes e não foram decididas por esta aprovação.

## Contexto
Uma base de código atende várias lojas e domínios. O maior risco é servir ou alterar dados da loja errada, por Host forjado, cache misturado ou domínio habilitado sem prova de controle. Detalhes em `docs/34-threat-model-tenancy-dominios.md`.

## Decisão
1. O tenant da requisição pública é resolvido **somente** por hostname normalizado que exista como `TenantDomain` com status `Verified`. Não há tenant padrão: host desconhecido, pendente ou suspenso recebe 404/503 seguro.
2. O hostname é normalizado (minúsculas, sem porta, sem ponto final, punycode) antes da resolução e antes de qualquer chave de cache. Cabeçalhos de encaminhamento só são aceitos quando vierem da camada confiável do provedor.
3. Em operações autenticadas, o tenant vem da membership do usuário; um `tenantId` no corpo ou na URL nunca define o escopo. Todo acesso por ID inclui o tenant na consulta.
4. Toda chave de cache de consulta inclui `TenantId`, hostname e versão de publicação, e páginas por tenant nunca são estáticas/ISR sem o tenant na rota (o `proxy.ts` reescreve o host verificado para um segmento por tenant), para que o cache de rota e o da CDN fiquem por tenant. A resolução de host usa cache de TTL máximo de 60 s, com purge ativo ao suspender ou remover um domínio.
5. Domínio só passa a `Verified` após prova de controle, rota e HTTPS. Na F1 isso é feito manualmente por operador da plataforma, com registro de quem, quando e como reverter.
6. **Estado em F1:** não há resolução por Host no código. A falha fechado cobre apenas a configuração (`CATALOG_ENV` explícito, `isDemo`/`publishable`, placeholders e imagens internas, implementado no F0-01). A ausência de fallback entre lojas é estrutural: um deploy atende uma loja, e o projeto Vercel só tem os domínios aprovados; `*.vercel.app` e previews ficam protegidos ou `noindex` e fora do go-live. As decisões 1 a 5 são requisitos de F2 em diante.

## Alternativas analisadas
- **Fallback para a loja padrão em host desconhecido:** simples, mas serve dados da loja errada e esconde erros de DNS. Rejeitada.
- **Tenant por subpath ou parâmetro:** não atende domínio próprio e facilita confundir tenant. Rejeitada.
- **Banco por cliente:** já descartada no ADR-0001.
- **Confiar em RLS como única barreira:** rejeitada; fica como defesa adicional após testes com pool (T15).

## Consequências
- Todo novo recurso precisa de testes adversariais cross-tenant (matriz do doc 10).
- Onboarding de domínio tem etapa manual na F1; automação só na F4.
- Erros de configuração de DNS resultam em 404 visível em vez de loja errada, o que é o comportamento desejado.
- Custo: normalização e resolução com cache curto por hostname, sem consulta pesada no `proxy.ts`.

## Evidências
- F0-01 (PR 1) e F0-03 (PR 3): falha fechado de configuração e testes com duas fixtures de tenants.
- Threat model: `docs/34-threat-model-tenancy-dominios.md`.

## Condição de revisão
Ao introduzir a API (F2), ao automatizar domínios (F4) ou se surgir exigência regulatória de isolamento mais forte.

---

# ADR-0003 — proposta

Autenticação, sessão, papéis, contexto de tenant, RLS e esqueleto da API da F2: **PROPOSTA**, texto completo em `docs/35-adr-0003-auth-sessao-tenant-f2.md`; plano do F2-01 em `docs/36-plano-f2-01.md`. Ainda não aprovada pelo proprietário.
