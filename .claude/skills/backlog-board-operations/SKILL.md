---
name: backlog-board-operations
description: Manter o backlog visual sincronizado com o desenvolvimento, fases, estados e evidências Git; usar ao refinar, assumir ou finalizar qualquer tarefa.
---

# Backlog visível e rastreável

## Fonte da verdade
`backlog/data.json` é a fonte inicial do painel `backlog/index.html` (somente leitura). Cada alteração de estado passa por PR; arquivo editado localmente não aparece online até merge e deploy da página.

## Estados
`todo`, `ready`, `in_progress`, `in_review`, `blocked`, `done`. Não pular revisão. Concluído requer `completedAt`, `commit`, `prUrl`, evidências e critérios aceitos.

## Processo
1. Refinar item: ID imutável, fase, resultado demonstrável, owner, prioridade, dependências, critérios e evidências.
2. Marcar `in_progress` no início com branch/link quando houver; bloquear quando faltar briefing/assinatura/autorização.
3. Atualizar `in_review` com PR, testes e preview.
4. Só marcar `done` após CI, PR aprovado/merge e checklist; usar novo commit do backlog se necessário.
5. Rodar `python scripts/validate_backlog.py` e conferir tela por HTTP, não `file://`.
6. Ao reportar, informar fase, cartões concluídos, bloqueios, último commit, PR e link do preview reais.

## Cautela
O painel não é um banco de dados, não atualiza magicamente do GitHub e não deve expor tickets internos, dados pessoais ou segredos em GitHub Pages público. Quando houver equipe e volume, avaliar GitHub Projects como origem e sincronização via pipeline com token de leitura.
