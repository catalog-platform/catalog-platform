---
name: github-repository-governance
description: Organizar GitHub Organization, monorepo, Issues, Projects, branches, PRs, regras de revisão e releases com Claude Code; usar ao criar repositórios, planejar mudanças cross-app, configurar CI ou publicar entregas.
---

# Governança GitHub do projeto

## Início obrigatório
1. Ler `docs/31-organizacao-github.md`, `docs/30-git-commits-entregas.md`, `CLAUDE.md` e `AGENTS.md`.
2. Não presumir organização GitHub, repositório remoto, Project, issue, status checks, Pages ou pipelines existentes. Verificar com comandos ou logs e reportar o que NÃO foi verificado.
3. Preferir monorepo privado `catalog-platform` para storefront, admin, API, docs, clientes e infra. Não criar repositório, aplicação ou branch exclusiva para cada tenant.

## Ao iniciar tarefa
- Identificar issue/ID, fase, componentes impactados, tenants afetados, branch e critérios de aceite.
- Criar branch curta `feat/F1-02-nome`, `fix/...` ou `chore/...` a partir de `main` sincronizada (se permissões permitirem).
- Prever checks proporcionais ao impacto; mudanças compartilhadas exigem testes cruzados entre aplicações e tenants.

## Ao finalizar
- Rodar validações e capturar evidências reais de desktop/mobile/QA, conforme escopo.
- Fazer commit convencional com ID, push na branch e abrir PR **somente se autorizado e houver acesso real**.
- Não tratar push como merge e não tratar merge como deploy. Verificar cada ação.
- Atualizar GitHub Project quando disponível; enquanto não houver integração real com `backlog/data.json`, declarar que são visões separadas e não afirmar sincronização automática.
- Produção requer aprovação humana explícita e smoke tests.

## Restrições
- Nunca commitar `.env`, tokens, chaves ou dados privados de clientes.
- Nunca desabilitar CI/regras de branch para acelerar tarefa, nem forçar push para `main`.
- Nunca alegar aprovação humana independente feita por outro subagente.
- Quando só houver um humano, não configurar exigência de revisão impossível; registrar risco e exigir aceite humano para publicar.
- Não publicar a página de backlog publicamente se incluir informações privadas de clientes ou do produto.

## Saída esperada
Relatório objetivo: `ID | branch | SHA real | PR URL real | checks | QA | preview | release | status backlog | bloqueios`.
