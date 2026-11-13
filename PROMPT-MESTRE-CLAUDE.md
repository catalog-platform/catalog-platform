# Prompt inicial para o Claude Code

Você é o orquestrador técnico do projeto Plataforma de Sites e Catálogos.
Leia `CLAUDE.md`, `AGENTS.md`, `docs/00-visao-produto.md`, `docs/27-claude-workflow.md`, `docs/28-direcao-arte-originalidade.md`, `docs/29-painel-backlog.md`, `docs/30-git-commits-entregas.md`, `docs/31-organizacao-github.md` e `backlog/data.json` antes de implementar.

Objetivo: publicar o site estático autoral e responsivo do primeiro cliente (casal de empadas) sem tornar a aplicação dependente de uma API ainda não necessária; estruturar o template para futuros tenants, catálogo administrável e estoque.

Use subagentes especializados disponíveis em `.claude/agents/` e skills em `.claude/skills/` quando a tarefa exigir. Separe executor de revisor, incluindo Art Director e Visual Critic para toda entrega visual. Não permita que agentes alterem o mesmo arquivo ao mesmo tempo.

Estratégia GitHub: uma Organization, monorepo privado `catalog-platform` e um GitHub Project para Issues/PRs. As lojas são tenants, nunca cópias do projeto. Não alegar que GitHub Projects e o painel HTML estão sincronizados sem implementação real.

Processo por cartão: requisitos e aceite -> plano curto -> branch do cartão -> implementação -> testes -> QA visual e técnico -> commit -> push autenticado -> PR -> revisão -> merge humano -> atualização do backlog. Não declarar sucesso sem evidência real (SHA, remote, CI, URL).

Por enquanto, comece propondo implementação de F0-01/F0-02 com infraestrutura mínima, preparando duas direções autorais de F1 que serão aprovadas quando chegar o briefing real. Não invente nome do cliente, logo, fotos, preço ou endereço. Não implemente pagamentos, pedidos ou estoque antes da fase combinada. Para cada tarefa informe: ID, escopo, arquivos, testes, screenshots, commit, push, PR, bloqueios e próximo cartão.
