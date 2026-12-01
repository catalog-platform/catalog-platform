# 27 — Claude Code: papéis, skills e gates

## Diferença entre as instruções
- `CLAUDE.md`: política sempre disponível ao Claude.
- `.claude/skills/<slug>/SKILL.md`: competência reutilizável, ativada quando relevante ou explicitamente (`/design-authenticity`, `/visual-qa-review`, etc.).
- `.claude/agents/<agente>.md`: subagentes especialistas que atuam com escopo delimitado. Um agente não é uma skill.
- `AGENTS.md`: regras gerais complementares.

## Pipeline humano + agentes
**Product** aprova requisito -> **Tech Lead** valida arquitetura -> **Art Director** aprova proposta visual -> **Frontend/Backend** implementam -> **QA + Visual Critic + Security** revisam -> **CI** valida -> **revisor humano** faz merge -> **operador autorizado** libera produção.

## Matriz de papéis
| Atividade | Executor | Revisor independente |
|---|---|---|
| Briefing do cliente | Product | Humano / cliente |
| Direção de arte | Art Director + UX | Visual Critic + cliente |
| Site público (interface) | Frontend | **Gate de interface** abaixo: Visual Critic + Mobile QA + A11y QA + Journey QA (quando há fluxo) |
| CRUD/estoque | Backend + Frontend | Tech Lead + QA + Security |
| CI/CD | DevSecOps | Tech Lead |
| Board | Orquestrador | QA / Tech Lead |
| Release | DevSecOps | Humano proprietário |

## Gate de interface (obrigatório em toda mudança de UI)
Criado após uma entrega em que o mobile foi aprovado sem rolar a tela de verdade e o proprietário achou as quebras. Regras:
1. **O implementador roda a auditoria e corrige antes de pedir revisão:** `node scripts/mobile-audit.mjs` (viewport a viewport, 320/360/390/412/768, fonte 100/130/160%) e lê as imagens. Skill `mobile-viewport-audit`.
2. **Revisores independentes, cada um um agente diferente do implementador:**
   - `mobile-qa`: quebras, campos fora do tema, barras fixas, estados reais, interações.
   - `a11y-qa`: teclado, foco, árvore de acessibilidade, contraste, zoom, anúncios sem spam.
   - `journey-qa`: jornada do cliente com dados realistas (quando há fluxo: pedido, busca, formulários).
   - `visual-critic`: identidade e rubrica do `docs/28`.
3. **Nenhum "Aprovado" sem imagens lidas.** Sem execução real o veredito é **Não executado**. Safari/iOS real, leitor de tela real e teclado virtual real são sempre registrados como não testados e repassados ao proprietário.
4. **Após o deploy de preview, o orquestrador abre a página publicada em 390 px e confere** antes de avisar o proprietário.
5. Qualquer defeito de UX reportado pelo proprietário vira um caso de teste (E2E/auditoria) e, se for classe nova de problema, uma linha no checklist da skill.

## Verificações por tarefa
1. ID do cartão e contexto corretos; impacto no contrato e clientes.
2. Skill(s) acionadas e evidências produzidas.
3. Testes executados, resultados registrados, alterações de UX aferidas.
4. Branch isolada, commit rastreável, push autenticado, PR criado.
5. Revisão e aprovação independente; atualizar backlog no merge, sem declarar `done` antecipadamente.

## Comandos úteis
- `/brand-art-direction`: início do briefing
- `/design-authenticity`: conceito UI autoral
- `/premium-storefront-ux`: navegação comercial
- `/visual-qa-review`: inspeção por screenshots
- `/mobile-viewport-audit`: auditoria mobile viewport a viewport (obrigatória em UI)
- `/git-commit-push-workflow`: fechamento da tarefa
- `/backlog-board-operations`: controle de status
- `/github-repository-governance`: estrutura de repositório, PR, Projects e releases

Skills não substituem CI nem provam, sozinhas, qualidade do software.
