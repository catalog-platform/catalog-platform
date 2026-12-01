# 10 — Estratégia de QA, testes e gates

## Pirâmide prática
1. **Unidade:** domínio/validators/mappers, regras de preço, slug, permissões e estado de estoque; mocks somente para dependências externas.
2. **Integração:** ASP.NET Core `WebApplicationFactory`, PostgreSQL real via Testcontainers, EF migrations, auth/RBAC, DTOs/ProblemDetails, uploads assinados e comandos concorrentes.
3. **Contratos:** OpenAPI gerado comparado ao cliente, detecção de breaking changes e schema do arquivo fixo.
4. **E2E:** Playwright (Chromium/Firefox/WebKit quando justificado), projetos mobile e desktop, navegação de catálogo, login, CRUD e estoque.
5. **Visual/a11y:** screenshots baseline e axe; conferir também manualmente zoom, teclado, touch e leituras de tela prioritárias.
6. **Performance/segurança:** orçamento de bundle, auditoria de dependências, análise estática, testes de carga pequenos em staging e revisão OWASP.

## Matriz de cobertura obrigatória
| Cenário | Unidade | Integração | E2E |
|---|---|---|---|
| Categoria duplicada por tenant | x | x | x |
| Produto com categoria de outro tenant | x | x | x |
| Usuário A lê/edita produto B | x | x | x |
| Domínio não verificado / desconhecido | x | x | x |
| Vitrine e filtro (mobile/desktop) | x |  | x |
| Product CRUD com preço inválido | x | x | x |
| Erro de rede com feedback |  |  | x |
| Dois ajustes simultâneos no mesmo estoque | x | x concorrente | x fluxo |
| Cache não mistura empresas |  | x | x |
| Slug antigo / canonical | x | x | x |
| Imagem com tipo falso/tamanho excedido | x | x | x |

## Gate por estágio
- **PR:** format/lint, typecheck, build, unit, integração relevante, testes de contrato, secret scanning, dependências, review distinto.
- **Staging:** migrações, smoke E2E mobile/desktop, verificação de conteúdo/SEO, teste de auth/tenancy; regressão visual controlada.
- **Produção:** aprovação humana, plano de rollback, deploy progressivo onde possível, smoke pós-deploy, health/erro monitorado.

## Critérios mínimos sugeridos
- 100% dos fluxos críticos mapeados cobertos por testes automatizados relevantes; coverage de linha isoladamente não substitui cenários. Target inicial de cobertura de unidade >=80% nas regras críticas, revisável após baseline.
- Zero falhas em testes obrigatórios; zero alertas de vulnerabilidade crítica conhecidos sem mitigação aprovada.
- Zero defeitos conhecidos de severidade bloqueadora ou alta no escopo da entrega.
- Registro de evidência QA com navegador, viewport, URL de staging, casos, resultado, screenshots e problemas.

## Dados
Fixtures separadas por tenant e nunca usar dados pessoais reais em CI. Cenários A e B devem ter slugs/produtos similares para revelar filtros incorretos. Reset determinístico dos ambientes de teste.

## Instrumentos
- `dotnet test` e Testcontainers (PostgreSQL); testes de integração para queries, concurrency e constraints.
- `pnpm lint && pnpm typecheck && pnpm test && pnpm build` (ajustar aos scripts criados).
- `pnpm exec playwright test` em runner consistente para screenshots.

Fonte: https://playwright.dev/docs/test-projects
