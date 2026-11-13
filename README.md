# Repositório: https://github.com/catalog-platform/catalog-platform

> Comece por `COMECE-AQUI.md` e `PROMPT-INICIAL-CLAUDE.md`. Este kit é documentação e automação inicial, não o site concluído.

# Plataforma de Sites e Catálogos Multiempresa

> **Estado:** documentação inicial e contratos de desenvolvimento. **Não** é um site executável pronto. Data-base: 12/11/2026. Primeiro cliente: casal de empreendedores que vende empadas; marca ainda não informada.

## Objetivos

1. Entregar rapidamente um site real de empadas, inicialmente com conteúdo definido em arquivos e identidade visual do cliente.
2. Evoluir o mesmo produto para um catálogo administrável: conteúdo, categorias, produtos, fotos e preços.
3. Acrescentar estoque quantitativo e disponibilidade, preservando consistência e auditabilidade.
4. Reutilizar a plataforma em outros clientes, com separação completa de dados, identidade e domínio.

## Ler nesta ordem

1. [Visão e escopo](docs/00-visao-produto.md) → [Etapas](docs/01-etapas-e-criterios.md) → [Backlog](docs/16-backlog-vertical.md).
2. [SiteConfig F1](docs/25-contrato-site-config.md) → [Regras de negócio](docs/03-regras-negocio.md) → [Arquitetura](docs/04-arquitetura.md) → [Multitenancy e domínios](docs/05-multitenancy-dominios.md) → [Dados](docs/06-modelo-dados.md).
3. [Primeira execução](docs/26-primeira-execucao.md) → [API + Result Pattern](docs/07-api-result-pattern.md) → [UX](docs/08-design-system.md) → [Feedback](docs/09-feedback-mensagens.md).
4. [Testes](docs/10-qualidade-testes.md) → [Segurança/LGPD](docs/11-seguranca-lgpd.md) → [Deploy](docs/12-infraestrutura.md) → [CI/CD](docs/13-ci-cd-release.md) → [Operação](docs/14-operacao.md).
5. [Organização no GitHub](docs/31-organizacao-github.md) → [Governança de agentes](docs/15-governanca-agentes.md), [Briefing das empadas](docs/17-briefing-empadas.md), [Pendências](docs/18-decisoes-pendentes.md) e [Go-live](docs/19-go-live.md).

## Agentes, skills e templates

- **AGENTS.md:** regras globais invioláveis para agentes de código. `CLAUDE.md` aponta para elas.
- **.claude/agents/**: especialistas Claude Code com revisão independente.
- **.claude/skills/**: workflows nativos do Claude Code; cada pasta tem um `SKILL.md`.
- **templates/**: documentação de tarefa, decisão, PR e relatório de QA.
- **clients/empadas/**: placeholder de marca e roteiro do site do primeiro cliente.

## Fases aprovadas como proposta

| Marco | Resultado publicável | Dados |
|---|---|---|
| F0 | fundação de componentes, configurações, testes e CI | arquivos locais |
| F1 | site responsivo das empadas, catálogo fixo e contato | arquivo `site-config`, sem API de catálogo |
| F2 | painel login, categorias/produtos/conteúdo e banco | PostgreSQL + API |
| F3 | estoque gerenciável por produto/variante | transações + histórico |
| F4 | onboarding autônomo, novos clientes, domínio por cliente | plataforma multi-tenant operacional |

A arquitetura será compatível com múltiplos tenants desde a F0, mas **não implementaremos todo o SaaS na F1**. Cadastro de domínio pode ser realizado manualmente antes de F4. Pedidos e pagamentos ficam fora do escopo das primeiras entregas.

## Comece com Claude Code

Copie este kit para a raiz do repositório e use `PROMPT-MESTRE-CLAUDE.md`. Skills em `.claude/skills/`, agentes em `.claude/agents/`. Consultar também `docs/27`–`30` sobre originalidade visual, backlog e Git por etapa. A F1 usa apenas o frontend hospedado; API, DB e storage dinâmico chegam depois.

**GitHub:** adotar uma organização, um monorepo privado `catalog-platform` e um GitHub Project da organização. Ver [organização recomendada](docs/31-organizacao-github.md). O painel HTML atual é um snapshot independente do GitHub Project até existir sincronização implementada.

**Backlog visual:** executar `python -m http.server 8000` e abrir `http://localhost:8000/backlog/`. Quando houver repositório GitHub, o workflow Pages poderá publicar o painel automaticamente após merges na main. A página inicialmente é somente leitura e alimentada por `backlog/data.json`; não é sincronização GitHub em tempo real.

## Fluxo de trabalho

1. Criar uma tarefa usando [TASK_TEMPLATE](templates/TASK_TEMPLATE.md) e indicar F0/F1/F2/F3/F4.
2. Orquestrador designa donos e revisor independente.
3. Implementação → testes automatizados → revisão de segurança/tenancy → QA desktop/mobile → aprovação humana para produção.
4. Atualizar docs e ADR quando regra/contrato mudar. **Não** fazer merge sem checks.

## Fonte de verdade

Regras de negócio em `docs/03`; ADRs aprovadas prevalecem em decisões técnicas específicas; especificações da tarefa detalham comportamento sem contrariar regras globais. Divergências exigem decisão explícita, não suposição pelo agente.

## Aviso sobre sincronização
Este kit é documentação, skills e um painel estático funcional; ainda **não** há repositório remoto configurado, API funcional nem site da loja pronto. Nenhum commit/push/deploy foi executado para o repositório do usuário.
