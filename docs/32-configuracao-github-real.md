# 32 — Configuração real da organização e do repositório

**Repositório informado:** https://github.com/catalog-platform/catalog-platform

## Verificação antes de alterar algo
Executar na pasta clonada:

```bash
git remote -v
git branch --show-current
git status --short
gh auth status
gh repo view catalog-platform/catalog-platform --json name,visibility,url,defaultBranchRef
```

Se `gh` faltar, usar Git e verificar visibilidade pelo navegador. Nunca dizer que verificou sem execução. Se o repo não estiver privado, informar ao responsável antes de inserir configurações comerciais ainda não públicas.

## Primeiro bootstrap
1. Revisar arquivos e conflitos no clone; confirmar que `.claude/skills`, `.claude/agents`, `CLAUDE.md`, `docs`, `backlog` e workflows estão na raiz e não numa subpasta aninhada.
2. Rodar `python scripts/validate_backlog.py` e `python scripts/validate_kit.py`.
3. Criar `chore/bootstrap-claude-kit` a partir da branch default (respeitar trabalho já feito).
4. Primeiro commit **só com kit e ajustes técnicos/documentais pontuais**: `chore(repo): configurar kit Claude Code e backlog inicial`.
5. Fazer push da branch e, se `gh` estiver autenticado, abrir PR com checklist e evidências. Se push falhar, mostrar erro e instruções objetivas, sem inventar URL ou SHA.
6. Não usar push direto na `main` nem autorizar merge automático. Aguardar revisão humana; a revisão visual e o site começam no cartão seguinte.

## Configurações no GitHub (após bootstrap)
- Confirmar visibilidade, acesso da equipe, 2FA das contas e titular do repositório.
- Em Settings -> Rules -> Rulesets (ou Branch protection): proteger `main` contra force-push/deleção, exigir PR e checks obrigatórios **depois que os jobs existirem e estiverem verdes**. Não impor exigência de 2 revisores se só existe 1 humano; preferir configuração realizável.
- Configurar GitHub Project e campos Fase, Prioridade, Status, Tipo, Cliente, Responsável, Bloqueio, PR, Ambiente e Release. Começar com F0 e F1 prioritários; não duplicar trabalho em 31 Issues prematuramente.
- GitHub Pages: fluxo **opt-in**, explicitamente não publicar se backlog tiver dados internos. Para liberar, verificar privacidade do site, habilitar Pages > GitHub Actions e definir a variável do repositório `PUBLISH_BACKLOG_PAGES=true`; o workflow só fará deploy após isso. Uma branch de feature nunca faz deploy de produção.
- Configurar environments/secretos separados para preview, staging e production quando os serviços forem usados; proibir chaves em arquivo comitado.

## Git/PR por tarefa
`Issue/ID → branch curta → commits por marco lógico → testes → QA e revisão → push da branch → PR → checks → aprovação humana → merge → release autorizada → atualização de backlog com evidência`.

Não há obrigação de usar GitHub Actions pago, Projects pago, contratar host ou criar domínio antes de F1; verificar limites/regras da conta real.
