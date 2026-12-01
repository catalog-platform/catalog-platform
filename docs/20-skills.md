# 20 — Catálogo de skills úteis para os agentes

## O que é uma skill aqui
Uma pasta com `SKILL.md` que define quando usar, como operar, checklists e evidências. **Esses arquivos são sugestões locais de workflow**, não garantia de que um agente/ferramenta os carregue automaticamente. Adaptar aos formatos suportados pelo ambiente (Claude Code) e manter `AGENTS.md` sempre como instrução global.

## Skills locais fornecidas
| Skill | Agente principal | Invocar quando |
|---|---|---|
| `tenant-isolation` | backend + security | qualquer query, endpoint, cache, domínio ou recurso novo |
| `dotnet-result-pattern` | backend | casos de uso, erros, validadores e APIs |
| `react-a11y-responsive` | frontend + UX | qualquer tela ou componente |
| `playwright-acceptance` | QA | fluxos UI, visual, desktop/mobile |
| `postgres-migration-safety` | backend + DevOps | qualquer alteração de schema/seed |
| `stock-concurrency` | backend + QA | ajuste, disponibilidade e reserva futura |
| `release-readiness` | QA + DevOps | PR/release/staging/produção |
| `content-tenant-onboarding` | frontend + Product | primeira loja, migração estático→DB, novo cliente |

## Ferramentas/ecossistemas que ajudam
- **Playwright** para testes E2E e screenshots de regressão; axe-core para acessibilidade.
- **Testcontainers for .NET** para integração com PostgreSQL real.
- **dotnet format, analyzers, Dependabot/Renovate, CodeQL** para consistência/segurança; instalar somente com decisões de licenças e configuração.
- **Storybook** se a biblioteca de componentes crescer; no F1 pode ser mais esforço que benefício.
- **OpenAPI type generation** para alinhar contratos de API/front na F2.
- **Markdownlint, Vale** opcionais para documentação clara.

## Regras para instalar skills de terceiros
1. Verificar origem, manutenção, licença e permissões.
2. Ler integralmente instruções e scripts; skill de terceiros é **código não confiável** até revisada.
3. Não permitir comando automático com segredo, acesso à produção, exclusões ou mudanças de CI.
4. Fazer version pin e atualizar via PR.
5. Não substituir revisão independente e testes por 'skill executada'.

## Curadoria
Começar pelas 17 skills locais fornecidas conforme a demanda; **não instalar dezenas** ao mesmo tempo. Adicionar especialização quando um gargalo concreto surgir e medir tempo/qualidade.

## Skills adicionais para Claude Code (incluídas)
| Skill | Objetivo |
|---|---|
| `design-authenticity` | Anti-UI genérica de IA; composição autoral e justificativa |
| `brand-art-direction` | Marca, fotografia, tipografia, tokens e duas direções de arte |
| `premium-storefront-ux` | Vitrine moderna e foco comercial honesto |
| `visual-qa-review` | Crítica visual independente por screenshots |
| `brand-copywriting` | Copy específica, humana e mensagens claras |
| `mobile-desktop-experience` | Experiência específica de mobile e desktop |
| `git-commit-push-workflow` | Commits por cartão, push e PR com evidências |
| `backlog-board-operations` | Status, dependências, evidências e página de backlog |
| `github-repository-governance` | Monorepo, GitHub Organization, Project, CI, PR, ambientes e releases |

Instalação neste kit: **nenhuma instalação externa necessária**. Todas estão em `.claude/skills`. O Claude Code as encontra no projeto. Referência oficial: https://code.claude.com/docs/en/skills.
