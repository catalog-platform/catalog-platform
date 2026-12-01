# 04 — Arquitetura e padrões técnicos

## Stack aprovada (proposta v1)
- `apps/storefront`: Next.js (App Router), TypeScript strict, SSR/ISR com cache por tenant e invalidação.
- `apps/admin`: React + Vite + TypeScript, separado por build e autenticação, compartilhando tokens/components seguros quando útil.
- `services/api`: ASP.NET Core **.NET 10 LTS**, OpenAPI, EF Core 10, PostgreSQL; container Docker.
- `packages/ui`: biblioteca mínima de tokens, componentes e feedback. Não criar design system completo prematuramente.
- Infra: Vercel Pro (web), Fly.io (API), Neon (PostgreSQL), Cloudflare R2 (uploads), GitHub Actions (CI/CD).

## Monorepo sugerido
```
apps/
  storefront/              # site público
  admin/                   # painel de clientes
services/
  api/
    src/
      Catalog.Api/
      Catalog.Application/
      Catalog.Domain/
      Catalog.Infrastructure/
    tests/
      Catalog.UnitTests/
      Catalog.IntegrationTests/
packages/
  ui/
  shared-contracts/        # somente tipos/contratos gerados quando houver necessidade
docs/ agents/ skills/ templates/ clients/
.github/workflows/
```

## Dependências
`Api → Application → Domain` e `Infrastructure → Application/Domain`, com infraestrutura conectada por DI. Domínio não depende de EF, HTTP nem UI. `Application` contém casos de uso/ports, `Domain` invariantes e objetos de valor, `Infrastructure` EF/repositórios reais/R2, `Api` endpoints, auth, mapeamento Result→HTTP.

## Princípios
- SOLID sem excesso de interfaces; favorecer interfaces nos limites externos e serviços que mudam por implementação. Evitar `GenericRepository` redundante sobre DbContext.
- Organização interna por feature (`Tenants`, `Categories`, `Products`, `Inventory`, `Branding`); use case/command/query com validação e testes.
- CQRS leve opcional se melhorar leitura; **não** exigir MediatR nem event sourcing.
- Domínio lança exceções para bugs/invariantes absolutamente inesperados, não para erros de negócio previstos. Result Pattern em aplicações.
- `ProblemDetails` para erro HTTP; erros de negócio têm códigos estáveis; desconhecidos logados sem detalhe técnico público.
- DTOs e schema de API versionáveis; nunca serializar entidades EF.
- Build/deploy único para todos os tenants; nenhuma personalização altera código compartilhado. Feature flags por tenant quando necessário.

## Cache
- Cache de HTML/consulta sempre inclui `TenantId`, hostname/locale quando relevante e versão de publicação.
- Não reutilizar tag/chave global para dados de lojas. Invalidar caches após CRUD F2.
- Estoque F3 tem política de atualização/TTL/invalidação apropriada; em caso de incerteza, indicar disponibilidade a confirmar.

## Observabilidade
- `traceId` propagado entre frontend/API; logs estruturados com `tenantId` não pessoal; métricas por fluxo; health endpoints distintos liveness/readiness.

## ADRs
Registrar decisões em `docs/21-adr-inicial.md` e template `templates/ADR_TEMPLATE.md`. Mudanças em auth, bancos, tenancy, deploy e cache exigem ADR.
