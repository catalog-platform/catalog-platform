---
name: playwright-acceptance
description: Criar e executar testes E2E desktop/mobile, regressão visual e fluxos críticos Playwright.
---
# Skill — Testes Playwright

## Passos
1. Derivar cenários dos aceites da tarefa e regras `docs/03`.
2. Preferir locators de acessibilidade (`getByRole`, `getByLabel`) em vez de classes CSS.
3. Criar projetos desktop/mobile com viewport fixo, fixtures de 2 tenants e dados determinísticos.
4. Validar fluxo feliz, estados vazios, falha de rede, sessão expirada e conflito.
5. Aplicar `toHaveScreenshot()` onde regressão visual é valiosa; guardar baseline no mesmo ambiente de execução.
6. Não usar `waitForTimeout` arbitrário, não mascarar erro com retries excessivos.
7. Guardar trace/screenshot em falhas e reportar URL, versão, navegador e data.
8. Se ambiente não existe ou dados faltam, marcar teste não executado, não passar artificialmente.

## Cenários essenciais
Home e navegação; filtro categoria; produto; CTA WhatsApp; admin CRUD F2; estoque simultâneo F3; domínio A/B; UI responsiva; toast de sucesso/erro.

## Referência
https://playwright.dev/docs/test-snapshots
