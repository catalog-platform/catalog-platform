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
