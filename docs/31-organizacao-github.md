# 31 — Organização GitHub para a plataforma de sites e catálogos

**Status:** repositório informado pelo proprietário em 13/11/2026: https://github.com/catalog-platform/catalog-platform . A visibilidade, branch default, permissões e conteúdo remoto ainda precisam ser verificados na sessão autenticada do Claude; Projects, rulesets e deploys não estão confirmados.  
**Responsável pela aprovação:** proprietário do produto.  
**Primeiro cliente:** casal que vende empadas; nome da marca pendente.

## 1. Decisão recomendada (ADR-GH-001)

Utilizar a GitHub Organization **`catalog-platform`** e o repositório **`catalog-platform`** (verificar que esteja privado antes de inserir material comercial confidencial), em formato **monorepo modular**. Não criar um repositório por cliente. Clientes são `tenants` identificados por configuração/dados, não cópias do código.

Razões:
- Site público, painel e API evoluem sobre contratos e testes compartilhados; uma PR pode demonstrar uma entrega vertical completa.
- Claude Code encontra documentação, skills, agentes, backlog e código em uma única raiz.
- Regras de segurança, autenticação, revisão, testes e release permanecem consistentes.
- Um novo cliente tem onboarding por configuração/dados e domínio, não fork de aplicação.
- Reduz branches, pipelines duplicados e divergência entre clientes.

**Não criar imediatamente:** `company-website` (marketing/venda de planos), `platform-infra` (infraestrutura separada), `design-system` como repo independente, nem `cliente-empadas`. Criar repositórios adicionais **somente** quando houver ciclo de vida, equipe, permissões ou requisitos de publicação suficientemente diferentes.

## 2. Visão futura da organização

```text
GitHub Organization: catalog-platform
├── catalog-platform               [PRIVADO, CRIAR AGORA]
│   └── plataforma SaaS: storefront, admin, API, clientes, backlog e infra
├── company-website                [FUTURO, PRIVADO OU PÚBLICO]
│   └── site institucional/comercial da empresa e contratação de planos
└── platform-infra                 [FUTURO, PRIVADO SE NECESSÁRIO]
    └── infraestrutura central que exija controle de acesso distinto
```

**GitHub Project da organização:** `Plataforma de Sites | Roadmap & Entregas`. O Project não é outro repositório; agrega issues/PRs e pode oferecer visualizações Board, Table e Roadmap. Um `Project` pode acompanhar múltiplos repositórios caso o produto cresça.

## 3. Estrutura do repositório

```text
catalog-platform/
├── .claude/
│   ├── agents/                    # subagentes Claude Code
│   └── skills/                    # SKILL.md reutilizáveis
├── .github/
│   ├── workflows/                # checks, previews, releases, backlog
│   ├── ISSUE_TEMPLATE/           # features, bugs, tarefas técnicas
│   ├── pull_request_template.md
│   └── CODEOWNERS                # só quando revisores reais forem definidos
├── apps/
│   ├── storefront/               # Next.js: único storefront, múltiplos tenants
│   ├── admin/                    # React/TS: painel multiempresa (a partir da F2)
│   └── api/                      # .NET: regras e dados (a partir da F2)
├── packages/
│   ├── design-tokens/            # tokens + temas, criar quando houver reuso real
│   └── shared-types/             # contratos TS quando necessários
├── clients/
│   └── empadas/
│       ├── site-config.example.json
│       └── assets/               # SOMENTE imagens públicas licenciadas/aprovadas
├── tests/
│   ├── e2e/                      # Playwright
│   └── performance/              # cenários de performance
├── infra/
│   ├── fly/                      # deploy da API
│   └── vercel/                   # orientação de deploy/ambientes
├── backlog/                      # painel estático já criado
├── docs/
├── scripts/
├── CLAUDE.md
├── AGENTS.md
└── README.md
```

A árvore é **estado-alvo incremental**, não uma ordem de criar diretórios vazios. Na F0/F1, priorizar `apps/storefront`, `clients/empadas`, `.claude`, testes da vitrine, `backlog` e `docs`; `apps/admin` e `apps/api` só surgem quando a fase justificar.

## 4. Repositório, deploys e ambientes

| Componente | Fonte no monorepo | Hospedagem proposta | Ativação |
|---|---|---|---|
| Storefront | `apps/storefront` | Vercel (projeto próprio) | F1 |
| Painel | `apps/admin` | Vercel (outro projeto, subdomínio separado) | F2 |
| API | `apps/api` | Fly.io (app/serviço independente) | F2 |
| PostgreSQL | Migrações versionadas com API | Neon, instâncias/branches por ambiente conforme desenho | F2 |
| Fotos dinâmicas | Código da API | Cloudflare R2 ou storage S3 compatível | F2 |
| Backlog de demonstração | `backlog` | GitHub Pages ou hospedagem com acesso controlado | F0 |

**Não hospedar sites Next.js com comportamento dinâmico do SaaS no GitHub Pages**: Pages serve ao painel estático, não substitui o runtime do frontend público.

**Ambientes:** `local`, `preview` por PR, `staging` opcional/estável, `production`. Prod nunca compartilha segredos/banco com testes. Preview de PR deve usar dados fictícios ou ambiente não produtivo; não publicar contatos/dados internos.

**Produção:** um único código publicado para o storefront multi-tenant. Domínios personalizados apontam à mesma aplicação; resolução do host entrega as configurações do tenant correspondente. Não criar `n` deploys da mesma aplicação por cliente, salvo exigência técnica/comercial expressa que justifique exceção.

## 5. Projeto visual de backlog (GitHub Projects)

**Fonte da verdade recomendada depois de configurar o GitHub:** GitHub Issues + GitHub Project, não cópia manual em vários lugares.

Nome: `Plataforma | Backlog e Releases`.

**Campos:** `Status`, `Fase`, `Prioridade`, `Área`, `Tipo`, `Esforço`, `Cliente afetado`, `Release alvo`, `Responsável`, `Bloqueio`.

**Status:** `Backlog`, `Pronto`, `Em desenvolvimento`, `Em revisão`, `Bloqueado`, `Concluído`.

**Views:**
1. **Kanban geral** agrupado por Status.
2. **Roadmap** por F0–F4 e datas/marcos aprovados.
3. **Cliente Empadas** filtrado pelo campo do cliente/label.
4. **Em revisão e QA** para foco no que precisa de aceite.
5. **Bugs de produção** por severidade, com prioridade de correção.

**Fluxo de tarefa:** `Issue` com ID estável F1-02 → branch `feat/F1-02-hero-empadas` → commits vinculados → PR `Closes #123` somente se a PR realmente resolver o item inteiro → checks + QA + revisão → merge → release/deploy → conclusão no Project depois de evidência validada.

**Painel HTML já existente:** `backlog/index.html` + `backlog/data.json` continua como *snapshot* ou demonstração. **No kit atual, o JSON é fonte do painel local e NÃO há sincronização com GitHub**. Assim que GitHub Projects for configurado, criar tarefa específica para automatizar a exportação **somente dos campos públicos apropriados** ou aposentar o JSON manual, evitando duas fontes de verdade permanentes. Nunca criar sincronização fictícia.

**Privacidade:** um GitHub Project pode ser privado, mas publicar uma página de status no GitHub Pages pode expor informações. O painel público precisa ser derivado/sanitizado, ou hospedado com autenticação. O fato de um repositório ser privado não garante que sua publicação Pages também seja privada.

## 6. Branches e commits

**Estratégia:** *trunk-based* com branches curtas e PR para `main`.

```text
main                            # sempre estável; referência da produção
feat/F1-02-hero-empadas         # implementação
feat/F2-05-crud-produtos
fix/F3-09-estoque-negativo
chore/F0-03-ci-pipeline
docs/F0-04-politica-github
hotfix/INC-2026-001-catalogo     # somente incidentes graves
```

Sem branch permanente `develop` inicialmente. Evitar branches durando semanas. Uma história pode exigir múltiplos commits, mas o PR deve ser pequeno o suficiente para revisão.

Commits convencionais **incluindo a tarefa**:

```text
feat(storefront): F1-02 criar vitrine original e responsiva
fix(api): F3-09 impedir estoque negativo concorrente
test(e2e): F1-02 cobrir navegação mobile
chore(ci): F0-03 validar build e testes em PR
```

- Não permitir push direto para `main` quando a proteção estiver habilitada.
- `push` em branch de feature **não é deploy de produção**.
- Nunca usar `--force` na `main`; não commitar `.env`, segredo, dados particulares de clientes, dumps de banco ou contratos.
- Merge após checks válidos e revisão; squash merge é opção simples para histórico legível; preservar referência ao ID e PR.

## 7. Proteção e aprovação, inclusive quando há apenas um desenvolvedor

Configurar ruleset/branch protection para `main` conforme **recursos disponíveis no plano do GitHub**:
- PR obrigatório; bloquear exclusão/force push; status checks de build/test/lint e secrets.
- Quando existir um **revisor humano diferente**: exigir pelo menos uma aprovação, adicional à revisão crítica dos agentes.
- Se houver somente um responsável humano, **não simular aprovação humana independente com subagentes**; usar revisão AI + CI + checklist de aceite humano e planejar um segundo revisor quando possível. Ajustar regra de aprovação para um fluxo realmente exequível, sem bypass silencioso.
- `CODEOWNERS` só com responsáveis/revisores reais; não inventar handles GitHub.
- Produção acionada apenas após condições de release e autorização humana explícita; usar proteções de environments quando o plano oferecer.

### CI esperado por alteração

| Escopo da PR | Checks exigidos |
|---|---|
| `apps/storefront` | format, lint, types, unit, build, Playwright e snapshots mobile/desktop relevantes |
| `apps/admin` | lint, types, unit, build, fluxos admin pertinentes |
| `apps/api` | restore, build, testes unitários e integração com PostgreSQL descartável |
| `clients/**` | esquema de configuração, qualidade dos assets, verificação de URLs, SEO e regressão do tenant |
| `backlog/**` | validador do JSON/painel e verificação dos links |
| infra/migrations | validação de segurança, plano de rollback, compatibilidade e revisão manual |

Em monorepo, otimizar CI por detecção de paths **somente se dependências compartilhadas forem cobertas**. Mudar componente compartilhado pode exigir testar todas as aplicações. Proteção de `main` exige jobs/categorias que produzam resultado determinístico, mesmo quando um escopo não foi alterado.

## 8. Processo de release por etapa

**F0:** tags internas e preview da base; sem site comercial no ar.  
**F1:** publicar website empadas, validar desktop, mobile, domínio, HTTPS, contato, métricas e SEO.  
**F2:** deploy do painel, API e banco, migrações testadas, autenticação e CRUD.  
**F3:** habilitar estoque com testes de concorrência, auditoria e estratégia para falhas.  
**F4:** onboarding de novos tenants, verificação de domínios e política comercial de planos.

Tags propostas: `platform-v0.1.0`, `platform-v0.2.0`, `platform-v0.3.0`; versões reais só após release efetuado. Release notes registram mudanças, tenants impactados, breaking changes, migrações, QA, links e rollback.

**Progressão operacional:** PR → CI → preview → QA e aprovação visual → merge `main` → deploy autorizado → smoke tests → monitorar → registrar o release. Uma tarefa `done` precisa estar aceita e demonstrada; o release do cliente pode ter estado separado `published`.

## 9. Segurança multi-tenant em toda PR

- Nenhuma rota consulta `tenantId` enviado pelo cliente sem validação do contexto autorizado.
- Domain/host são resolvidos com política de allowed hosts, validação e verificação de propriedade.
- Mudanças na vitrine compartilhada exigem regressão para pelo menos duas configurações/tenants fictícios distintos, evitando regressões invisíveis.
- Configuração da empadaria é conteúdo, não duplicação do código; novos tenants entram por dados/configuração.
- Imagens de clientes com aprovação/licença; arquivos privados fora do repositório e da pasta `public`.
- Contas de clientes nunca recebem acesso de escrita ao repositório-fonte da plataforma; usam o futuro painel com RBAC.

## 10. Implantação inicial — checklist manual

- [ ] Escolher nome da GitHub Organization e criar `catalog-platform` privado.
- [ ] Subir o kit e configurar `origin` com credenciais locais adequadas.
- [ ] Definir owners reais, plano do GitHub e rulesets suportados.
- [ ] Ativar GitHub Issues e criar Project `Plataforma | Backlog e Releases`.
- [ ] Importar/refinar as 31 histórias existentes (sem declarar issue criada sem prova).
- [ ] Configurar 6 views e campos do Project.
- [ ] Implementar CI mínimo F0 para PR e primeira app `storefront`.
- [ ] Conectar Vercel somente ao diretório `apps/storefront`; configurar preview por PR.
- [ ] Decidir se o painel HTML será público (dados sanitizados) ou privado (hosting autenticado).
- [ ] Ajustar `backlog/data.json` para espelhar o Project de forma automática **após** implementar sincronização e testar controle de acesso.
- [ ] Testar uma PR completa com Claude, QA, commit, push, checks, aprovação e preview.
- [ ] Publicar primeiro release F1 só com autorização e evidências.

## 11. Exemplo de bootstrap local (NÃO executado)

```bash
# Depois de criar manualmente o repo PRIVADO na organização:
git init -b main
git add README.md AGENTS.md CLAUDE.md .claude .github docs backlog clients scripts templates
# inspecionar arquivos antes de fazer o commit
git status --short
git commit -m "chore(repo): F0-01 iniciar governanca Claude e documentacao"
git remote add origin git@github.com:<ORGANIZACAO>/catalog-platform.git
git push -u origin main
```

**Atenção:** o primeiro push acontece antes de bloquear `main`; habilitar ruleset imediatamente após o bootstrap, sem criar exceção permanente. Não executar os comandos sem criar o repo, validar que os arquivos não contêm segredos e confirmar acesso de escrita. Configuração GitHub/Vercel/Fly/Neon exige contas e permissões reais; este documento não significa que elas existam.

## 12. Quando separar repositórios?

Separar só após justificar explicitamente:
- time/empresa externa precisa de acesso ao código de um subsistema, mas não ao resto;
- marketing muda e publica sem dependência do produto SaaS;
- infraestrutura de produção é controlada por um time de segurança com acesso isolado;
- serviço compartilha vida e versões de modo verdadeiramente independente.

Não separar por cliente, por framework ou por número de pastas. Revisitar esta decisão após a F2 e novamente na F4, por ADR.

## Referências oficiais

- GitHub Projects: https://docs.github.com/en/issues/planning-and-tracking-with-projects/learning-about-projects/about-projects
- Proteção de branches: https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches
- Rulesets e checks: https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/available-rules-for-rulesets
- Visibilidade dos Projects: https://docs.github.com/en/issues/planning-and-tracking-with-projects/managing-your-project/managing-visibility-of-your-projects


## Estado atualizado em 13/11/2026
O proprietário informou a URL real `https://github.com/catalog-platform/catalog-platform`. Não se confirmou pelo Claude Code o acesso, a visibilidade nem o Project. O workflow de Pages exige `PUBLISH_BACKLOG_PAGES=true` como opt-in. Leia `docs/32-configuracao-github-real.md`.
