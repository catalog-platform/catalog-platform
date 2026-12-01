# 30 — Git por etapa, commit, push, PR e publicação

## Regra
Toda história implementada precisa ser uma entrega rastreável; **commit e push são feitos somente quando remote, credenciais e permissão estiverem disponíveis**. Não prometer automação que não existe. Qualquer publicação em produção requer autorização humana.

## Fluxo
1. Escolher cartão e confirmar critérios, dependências e owner.
2. `git status --short`, `git remote -v`, `git branch --show-current`.
3. Criar branch `feat/F1-02-hero-empadas` a partir da branch base atualizada.
4. Alterar somente arquivos da história, acrescentar testes e imagens de evidência (sem informação sensível).
5. Atualizar `backlog/data.json` para `in_review` no PR; vincular PR, preview e testes.
6. `python scripts/validate_backlog.py` + lint/test/build específicos + `git diff --check`.
7. `git add <arquivos>`; `git commit -m 'feat(storefront): F1-02 criar hero responsivo'`.
8. `git push -u origin feat/F1-02-hero-empadas`, conferir exit code e upstream. Se falhar, registrar bloqueio e não alegar entrega remota.
9. Abrir PR; passar checks, revisão técnica, visual/QA e merge humano.
10. Finalizar o status `done` em PR adicional ou atualização de backlog pós-merge, com URL, SHA real, data e evidências. O site de backlog é republicado após merge.

## Gates
- Commits pequenos, nome claro, ID da história obrigatório.
- Proteção de `main` com PR obrigatório + status checks + revisão por pessoa diferente do executor.
- Sem force push, alteração direta na main, secrets, deploy silencioso, bypass de teste, `--no-verify` ou reescrita destrutiva.
- PR é entrega de código; release é entrega operacional distinta. O painel mostra ambos quando disponíveis.

## Observação sobre Claude Code
A skill `git-commit-push-workflow` fornece instruções; **não garante** que push foi realizado. A permissão do ambiente, a configuração do remote e as regras do repositório são controles adicionais. Hooks e CI ajudam, mas exigem ativação real.

## Organização do repositório
Consultar `docs/31-organizacao-github.md`: começar com monorepo `catalog-platform`, branches curtas, PR para `main`, GitHub Projects e deploy independente por aplicação; clientes não exigem repositório próprio.
