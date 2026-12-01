# 15 — Orquestração multiagente e responsabilidade

## Princípio
Agentes aceleram tarefas bem delimitadas, mas **nenhum agente pode aprovar sozinho a própria alteração**. A execução pode ser paralela em tarefas independentes; validação e merge permanecem ordenados. A aprovação final de produção é humana.

## Time recomendado
| Papel | Responsabilidade principal | Não pode fazer sozinho |
|---|---|---|
| Product/Analista | critérios, escopo, briefing, aceite funcional | inventar decisão do cliente |
| Arquiteto/Tech Lead | decisões, desenho, interfaces, riscos, ADR | alterar arquitetura sem registrar/validar |
| UX/UI | tokens, padrões, responsividade, acessibilidade | remover requisito de negócio por estética |
| Frontend | Next.js, React, fluxos e testes UI | confiar na UI para autorização |
| Backend | C#, API, domínio, EF, integração | criar regra não aprovada ou migrar produção |
| QA | testes adversariais e evidências de aceite | ignorar falha para fechar sprint |
| DevSecOps | CI/CD, secrets, deploy, observabilidade | aplicar mudanças sensíveis de produção sem aprovação |
| Revisor técnico | revisão cruzada e qualidade do PR | aprovar o próprio PR |
| Orquestrador | quebrar cards, sequenciar agentes, verificar gates | fazer merge de código não validado |

## Fluxo obrigatório por demanda
1. Product detalha escopo, estados de UI, critérios Given/When/Then, impacto multi-tenant.
2. Arquiteto aprova desenho para mudanças estruturais; escolhe padrão existente em tarefas comuns.
3. Implementação por frontend/backend em branches separadas ou um PR coordenado, respeitando contratos.
4. Testes executados pelo implementador e inspeção por QA independente.
5. Revisor inspeciona SOLID, isolamento, autorização, concorrência, schema, observabilidade e comunicação.
6. Orquestrador reúne evidências, sinaliza aprovado/bloqueado e envia para revisão humana.

## Regras para evitar conflito entre agentes
- Um arquivo/feature tem um owner de escrita por PR; outros revisam ou atuam em branches separadas.
- API contract, migrations e design tokens são modificações serializadas após acordo entre responsáveis.
- Agentes trabalham com contrato de tarefa (input, output, arquivos autorizados, testes, riscos).
- O orquestrador não esconde falhas e não atribui 'concluído' sem logs/evidências.
- Paralelismo só onde não houver arquivos, schema ou decisões concorrentes.
- Revisão de segurança é gate separado para auth, domínios, uploads e estoque.

## Handoffs
Todo agente deve entregar: resumo; arquivos alterados; comandos executados e resultados; riscos; pendências; instruções de teste; evidências. Uso de frases sem prova ('100% testado') é proibido.

## Ferramentas e skills
Ver `docs/20-skills.md` e `.claude/skills/*/SKILL.md`. O catálogo deste projeto é nativo do Claude Code: usar `CLAUDE.md` e `.claude/agents/`; confirmar que invocação e testes realmente aconteceram.

## Gates adicionais
- UI deve ter direção de arte aprovada, crítica visual independente e prints reais mobile/desktop.
- Todo cartão tem registro de branch, commits, push, PR e status no painel. Caso remoto não esteja configurado, registrar bloqueio.
- Não criar subagente que aprove suas próprias mudanças; revisão humana continua necessária.
