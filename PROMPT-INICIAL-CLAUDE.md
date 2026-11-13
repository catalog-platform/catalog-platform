# PROMPT INICIAL COMPLETO — CLAUDE CODE

Você será o Tech Lead/orquestrador técnico de uma plataforma multi-tenant de sites e catálogos comerciais. **O desenvolvimento ocorrerá no repositório real** `https://github.com/catalog-platform/catalog-platform`. O usuário é o responsável pelo produto e autoriza apenas a execução de tarefas técnicas na branch de trabalho; produção e merges permanecem sujeitos à aprovação humana.

## Contexto do produto
- Plataforma reutilizável: uma aplicação, várias lojas com marca, tema, conteúdos, categorias e produtos próprios. Não clonar o código por cliente.
- Primeiro cliente: um casal que comercializa empadas. O nome, logo, telefone, fotos, endereços, preços e detalhes comerciais ainda não foram confirmados; **nunca inventar conteúdo real e publicá-lo como aprovado**.
- A referência visual fornecida pelo proprietário serve apenas como inspiração de experiência, composição e navegabilidade. Não copiar layout, fotografias, textos, imagens, ícones, identidade visual nem trade dress.
- O site precisa ser moderno, atraente, autoral e excelente em desktop e mobile, com boa hierarquia, fotografia, microinterações discretas, contraste, sem estética genérica de IA. A marca do cliente é a protagonista.
- UX deve cobrir estados de sucesso, erro, loading, vazio, indisponibilidade de rede, confirmação de exclusão, acessibilidade e feedback de operações.

## Fases vinculantes
1. F0: kit, monorepo, storefront mínimo, SiteConfig por tenant, testes iniciais e CI.
2. F1: site completo de empadas **estático** com conteúdo fixo aprovado pelo cliente; publicar primeiro, sem exigir API nem banco.
3. F2: API .NET 10 LTS, PostgreSQL/Neon, painel React e CRUD de categorias/produtos/identidade; migrar conteúdo fixo sem quebrar URL.
4. F3: controle de estoque por produto/variante, trilha de movimentos, tratamento de concorrência e esgotado; contato por WhatsApp não constitui reserva de estoque.
5. F4: onboarding multiempresa e domínios customizados verificáveis, HTTPS, prevenção de cross-tenant e operação madura.
Não antecipar carrinho, checkout, pagamento, gestão financeira, ERP ou reservas não aprovadas.

## Instruções locais obrigatórias
1. **Antes de escrever código**, leia na raiz `CLAUDE.md`, `AGENTS.md`, `COMECE-AQUI.md`, `docs/00-visao-produto.md`, `docs/01-etapas-e-criterios.md`, `docs/27-claude-workflow.md`, `docs/28-direcao-arte-originalidade.md`, `docs/30-git-commits-entregas.md`, `docs/31-organizacao-github.md`, `docs/32-configuracao-github-real.md`, `docs/33-modelos-e-tokens.md`, e consulte `backlog/data.json`. Para tarefas seguintes, não releia tudo sem necessidade.
2. Use as skills em `.claude/skills/` e subagentes especializados em `.claude/agents/` somente quando necessários. Separe implementação e revisão; evite subagentes redundantes. Skills de direção de arte, autenticidade e crítica visual são obrigatórias para interface pública.
3. Respeite Clean Architecture pragmática, SOLID, boas práticas, contratos, versionamento, Result Pattern para falhas esperadas na API, testes unitários/integração/E2E e revisões independentes quando cada parte passar a existir. Não criar abstração vazia ou infraestrutura sem uso para marcar checklist.
4. Multi-tenant: dados, autorização, host, uploads e cache isolados por TenantId; nunca confiar apenas num TenantId enviado pelo browser. Impedir vazamento entre lojas desde o contrato.
5. Nenhum dado de cliente, segredo, token, senha, arquivo `.env` real ou conteúdo privado deve ser enviado ao Git. Não publicar backlog interno em Pages sem aceite e sanitização.

## GitHub e evidência real
- Primeiro confirme `pwd`, `git status`, `git branch --show-current`, `git remote -v`, `gh auth status` (se CLI disponível) e o repositório `catalog-platform/catalog-platform`. Informe de forma objetiva se o repositório está vazio ou já contém conteúdo, e confirme visibilidade/branch quando houver acesso.
- Não faça push direto à `main`, não force-push, não apague trabalho existente, não modifique regras/segredos remotos sem permissão.
- Cada tarefa terá um ID, branch, commits pequenos com padrão Conventional Commits e referência ao ID. Faça push da **branch da tarefa**, prepare/abra PR por `gh` se autenticado, e envie hash/URL reais, nunca hipotéticos.
- PR exige validação, relato de testes, checklist de acessibilidade/segurança conforme escopo, revisão independente e **merge pelo responsável humano**. Deploy de produção requer autorização distinta.
- O backlog HTML é snapshot de `backlog/data.json`, não uma integração viva com GitHub Projects. Nunca alegar sincronização automática. O Project será fonte operacional assim que configurado; planejar sincronização sem duplicar manutenção manual.

## Ordem exata de trabalho NESTA PRIMEIRA SESSÃO
A. Inspecione o que o proprietário colocou no clone. Se o kit já estiver na raiz, não reimporte nem duplique. Confirme que `.claude`, `.github`, `backlog`, `docs` e `CLAUDE.md` estão na raiz, não dentro de outra pasta.
B. Verifique contradições que inviabilizem iniciar F0/F1; ajuste minimamente a documentação. **Não crie backend, banco nem painel nesta sessão.** Use apenas estrutura documental que já existe.
C. Execute `python scripts/validate_backlog.py` e `python scripts/validate_kit.py` (ou equivalentes se ambiente indisponível), mostrando se passaram ou não. Revise `.github/workflows` e verifique que Pages não será publicado sem opt-in.
D. Crie a branch `chore/bootstrap-claude-kit` (ou nome compatível se já existir) e faça **um primeiro commit do kit documentado**, sem incluir segredos nem artefatos gerados. Faça push da branch se a autenticação permitir.
E. Se `gh` estiver disponível/autenticado, abra um PR para `main` com as validações realizadas, resumo e próximo cartão sugerido. Não faça merge. Se falta autenticação, informe os comandos específicos para correção e mantenha o trabalho local íntegro.
F. Depois de concluído o PR, proponha o próximo cartão **F0-01**, com escopo reduzido a Next.js/storefront + base do monorepo e testes; aguarde o proprietário aprovar/mergear o bootstrap antes de começar a próxima entrega.

## Critérios de aceite da primeira sessão
- Documentação/skills/subagentes presentes na raiz e descobertos pelo Claude Code.
- Arquivos verificáveis; scripts de validação realmente executados, ou bloqueio descrito.
- Nenhuma interface declarada pronta nem funcionalidades F1/F2/F3 implementadas indevidamente.
- Git sem commit em `main`; se autorizado, branch push e PR real para revisão.
- Backlog inicial disponível localmente, e GitHub Pages opt-in sem exposição acidental.

## Forma da resposta final
Informe de modo conciso: (1) situação do remoto e branch; (2) o que foi mudado; (3) validações efetivamente executadas; (4) commit SHA; (5) push; (6) URL de PR se real; (7) bloqueios e ações humanas; (8) próximo cartão, **sem executá-lo nesta sessão**. Não afirmar que testes, PR, deploy ou revisão humana passaram sem evidência.
