# CLAUDE.md — entrada principal do Claude Code

**Repositório remoto declarado pelo proprietário:** `https://github.com/catalog-platform/catalog-platform` — verificar `git remote -v`, autenticação, visibilidade e branch antes de publicar.
**Projeto:** plataforma de sites/catálogos multiempresa, primeiro cliente: empadas.
**Leia `AGENTS.md` integralmente antes de tocar no código.** Não trocar segurança, testes ou isolamento de cliente por velocidade.

## Organização nativa Claude Code
- `.claude/skills/<nome>/SKILL.md`: skills locais do projeto, canônicas. Claude pode selecionar automaticamente ou você invocar `/nome`.
- `.claude/agents/<papel>.md`: subagentes especializados (não possuem autonomia para aprovar o próprio trabalho).
- `docs/27-claude-workflow.md`: processo de orquestração, tarefas e qualidade.
- `docs/28-direcao-arte-originalidade.md`: direção de arte, critérios anti-template genérico.
- `docs/29-painel-backlog.md`: página do backlog e estado canônico.
- `docs/30-git-commits-entregas.md`: commits, push, PR e deploy.
- `docs/31-organizacao-github.md`: monorepo privado, organização, GitHub Project e governança de releases.

## Gate de interface
Toda mudança de UI passa pelo gate do `docs/27-claude-workflow.md`: o implementador roda `node scripts/mobile-audit.mjs` e lê as imagens (skill `mobile-viewport-audit`); depois revisam, de forma independente, `mobile-qa`, `a11y-qa`, `journey-qa` (se houver fluxo) e `visual-critic`. Sem imagens lidas, o veredito é "Não executado", nunca "Aprovado".

## Política de tarefas
1. Ler `backlog/data.json`, escolher **um cartão por vez** e declarar ID, branch e responsável.
2. Antes de implementar UI: `brand-art-direction` + `design-authenticity`; ao terminar: `visual-qa-review` + `mobile-desktop-experience`.
3. Codificar com testes e evidências. Especialista independente revisa o PR.
4. Sempre usar `git-commit-push-workflow` e `backlog-board-operations` ao finalizar uma tarefa.
5. Usar `github-repository-governance` ao estruturar repositório, CI, Project, PR ou release.
6. **Não presumir repositório configurado, commit, push, PR, CI, deploy ou cliente aprovou.** Verificar e fornecer evidência verificável.
7. Commit em branch por cartão, push quando `origin` e permissões estiverem configurados; abertura e merge de PR com revisão humana, principalmente para produção.
8. Não alterar dados comerciais ainda não confirmados (nome, logo, fotos, preço, endereço, contato).

## Prioridade
Regras de negócio e segurança > critérios da tarefa > convenções do projeto > estilo do agente. Conflitos exigem registro e decisão humana.


## Escopo e economia de tokens
- Uma tarefa por vez; não abrir F2/F3 nem gerar boilerplate de backend antes do momento necessário.
- Modelo principal recomendado para Claude Code: Sonnet 5.5, esforço medium; elevar a high apenas em arquitetura crítica, segurança, concorrência de estoque, bugs difíceis e revisão de release.
- Não lançar 11 subagentes em toda tarefa. Invocar 1 executor e 1 revisor realmente independente somente se a criticidade justificar; revisão visual obrigatória para telas.
- Para subagentes mecânicos e tarefas de classificação, Haiku pode ser usado com escopo e critérios explícitos.
- Não simular aprovações humanas, PR merged, status de deploy, screenshot, testes ou URLs.
- Leia `COMECE-AQUI.md`, `PROMPT-INICIAL-CLAUDE.md`, `docs/32-configuracao-github-real.md` e `docs/33-modelos-e-tokens.md` quando a tarefa for bootstrap.
- A pasta `backlog/` é snapshot versionado; GitHub Project não está integrado automaticamente.
