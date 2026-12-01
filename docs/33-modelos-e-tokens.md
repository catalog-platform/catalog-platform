# 33 — Claude Code: modelo, esforço e eficiência de tokens

As opções reais dependem dos modelos disponíveis na sua conta. A recomendação é **Sonnet 5.5 / medium** como default para construir histórias bem definidas. Para arquitetura crítica, multitenancy, segurança, concorrência de estoque e bugs difíceis: **Sonnet 5.5 / high**; se continuar sem solução confiável, avaliação pontual com **Opus 5.5 / medium ou high**. Para classificação de backlog, ajustes mecânicos de docs e checagem simples: **Haiku 5.5 / low ou medium**, desde que o critério esteja claro e o resultado seja revisado.

| Tarefa | Modelo / esforço | Observações |
|---|---|---|
| Implementação ordinária de F0/F1/F2 | Sonnet 5.5 / medium | Valor padrão |
| Arquitetura, auth, cache por tenant, migração sensível | Sonnet 5.5 / high | Analisar falhas e testes negativos |
| Corrida de estoque ou defeito crítico persistente | Opus 5.5 / medium → high | Escalar se falhar após tentativa séria |
| Design de alto impacto e crítica visual | Sonnet 5.5 / high | Usar screenshots reais e briefing, não só autoavaliação |
| Tarefas repetitivas de documentação/triagem | Haiku 5.5 / low | Não deixar sozinho em decisão de produto/segurança |

`/model` escolhe o modelo; `/effort medium` escolhe esforço no Claude Code (conforme versão e conta). Confirmar no `/status`.

## Contenção de tokens
- Uma história/cartão por vez, com escopo e critérios explícitos. Não pedir execução de F0–F4 em um turno.
- Não ler todos os arquivos a cada nova tarefa: CLAUDE.md + AGENTS.md + docs diretamente relevantes. Na primeira sessão de bootstrap, ler a documentação fundacional uma vez.
- Evitar 11 subagentes simultâneos, duplicação de pesquisas, reescrita de docs integrais sem necessidade, screenshots repetidas e refactors não solicitados.
- Um executor e revisor independente focados; adicione QA/Visual Critic somente quando é relevante ao código alterado. Não usar três agentes revisando o mesmo diff para tarefas simples.
- Paralelizar apenas arquivos/escopos independentes. Agentes não devem editar o mesmo arquivo simultaneamente.
- Reportar **somente** mudanças, checks, arquivos, SHA, PR, bloqueios e próximo passo; nada de relatos longos de raciocínio.
- Se testes falharem, corrigir a causa e repetir. Se o ambiente não tem Node/Python/gh, mostrar o bloqueio, não afirmar que a validação passou.
- `max` e `xhigh` não são padrão; justificá-los com falha concreta de qualidade.

Fontes de referência (revalidar quando trocar de modelo):
- https://platform.claude.com/docs/en/build-with-claude/effort
- https://code.claude.com/docs/en/model-config
- https://academy.claude.com/tutorials/choosing-the-right-effort-level-in-claude-code
