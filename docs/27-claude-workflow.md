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
| Site público | Frontend | Visual Critic + QA |
| CRUD/estoque | Backend + Frontend | Tech Lead + QA + Security |
| CI/CD | DevSecOps | Tech Lead |
| Board | Orquestrador | QA / Tech Lead |
| Release | DevSecOps | Humano proprietário |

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
- `/git-commit-push-workflow`: fechamento da tarefa
- `/backlog-board-operations`: controle de status
- `/github-repository-governance`: estrutura de repositório, PR, Projects e releases

Skills não substituem CI nem provam, sozinhas, qualidade do software.
