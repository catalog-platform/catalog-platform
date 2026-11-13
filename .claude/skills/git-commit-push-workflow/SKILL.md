---
name: git-commit-push-workflow
description: Operar commits, branches, pushes, PRs e handoffs rastreáveis por tarefa; usar ao iniciar, finalizar ou publicar qualquer item do backlog com Claude Code.
---

# Disciplina Git por tarefa

## Obrigatório
1. Nunca presumir que há remote autenticado. Inspecionar `git status --short`, `git branch --show-current`, `git remote -v` e não prosseguir com push se faltar permissão.
2. Escolher cartão `F*-NN`, criar branch `feat/F1-02-home-hero` (ou `fix`, `docs`, `chore`), confirmar arquivos autorizados.
3. Implementar mudança pequena e testes; não usar `git add .` sem analisar arquivos; nunca adicionar `.env`, tokens e binários indevidos.
4. Atualizar `backlog/data.json`: `in_progress` -> `in_review` e evidências. Só mudar para `done` após PR realmente integrado, checklist concluído e evidências/commit/URL válidos.
5. Antes de commit: `git diff --check`, validação de backlog e gates do escopo. Descrever testes executados e riscos.
6. Commit convencional com referência: `feat(storefront): F1-02 criar hero original e responsivo`.
7. `git push -u origin <branch>` somente depois de permissões autorizadas; conferir retorno e upstream. Nunca alegar push caso falhe.
8. Abrir PR preenchendo template. Revisão independente, CI verde e aprovação humana para produção.
9. Se o remote não existir/sem credenciais: registrar BLOQUEADO, mostrar comandos de configuração e preservar commits locais. Não inventar URLs ou hashes.

## Proibições
Sem `push --force`, commit em `main` protegido, bypass de hook, auto-merge não autorizado, deploy em produção sem aprovação ou rebase destrutivo. Um commit não equivale a entrega publicada.
