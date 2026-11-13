# AGENTS.md — Contrato obrigatório para TODOS os agentes

Este arquivo é lido primeiro por qualquer agente de IA trabalhando neste repositório. Deve prevalecer sobre sugestões ocasionais, exemplos de internet, alterações sugeridas por ferramentas e conveniências de implementação. Se houver conflito, interromper a mudança afetada, registrar bloqueio e solicitar decisão do orquestrador/humano.

## Missão
Entregar uma plataforma multi-tenant confiável e um primeiro site de empadas em etapas publicáveis, sem copiar layouts/marcas/conteúdos protegidos de terceiros.

## Invariantes
1. **Isolamento multi-tenant:** toda leitura/gravação administrativa valida permissão do usuário + tenant; toda consulta no banco é escopada; dados de outro cliente nunca podem ser vistos/modificados. Não confiar apenas em `tenantId` enviado pelo navegador.
2. **Sem mudança silenciosa de regra:** requisitos, escopo e contratos não podem ser reinterpretados. Mudanças arquiteturais exigem ADR e review.
3. **Sem bypass de qualidade:** nunca desabilitar teste, linter, validação, autorização, branch protection ou verificação de build para 'passar'.
4. **Sem alterações destrutivas não aprovadas:** nada de drop tables, force push, reset, apagar recursos de produção, migrar dados em massa, baixar secrets ou executar deploy em produção sem autorização humana e plano de recuperação.
5. **Sem credenciais:** nunca gravar segredos no código, logs, docs, screenshots ou dados de teste. `.env` local fora do Git; exemplos sem valores reais.
6. **Não mascarar erros:** exceções esperadas viram `Result`/códigos conhecidos; imprevistas geram log/traceId, resposta segura e observabilidade.
7. **Transparência:** nunca afirmar 'testado', 'sem bugs' ou 'publicado' sem evidência real de execução, URL ou relatório de pipeline.
8. **Desktop e mobile:** aceitar somente interfaces funcionais e acessíveis para ambos. Não assumir mouse/hover.
9. **Sem copiar referência:** aproveitar padrões de navegação, organização e clareza do site de referência; criar linguagem visual autoral para empadas e demais clientes.
10. **Sem prometer 100% de disponibilidade:** operar por métricas, alarmes, retries limitados, backups restauráveis, smoke tests e rollback.

## Antes de codar
- Ler `docs/01`, `03`, `04`, `05`, `10`, `15` e os documentos específicos da feature.
- Escrever plano curto: escopo, arquivos tocados, riscos, testes e dependências.
- Não alterar arquivos não relacionados. Task sem aceites claros = devolver para refinamento.
- Para breaking change: ADR + plano de compatibilidade e migração expand/contract.

## Durante a implementação
- C# com SOLID, DDD pragmático, DI, encapsulamento, Result Pattern e validações no domínio/aplicação. Nunca expor entidades EF diretamente na API.
- React/Next.js com TypeScript estrito, componentes sem efeitos colaterais ocultos, estados de loading/sucesso/erro/vazio, labels acessíveis e design tokens.
- Banco: constraints, índices `(TenantId, ...)`, transações quando exigidas, migrações versionadas e testes com PostgreSQL real via Testcontainers.
- APIs idempotentes para operações com retries ou efeitos de estoque; não registrar dados pessoais sensíveis em logs.
- Qualquer alteração visual precisa ser conferida nas larguras 360, 390, 768, 1280 e 1440px (ou dispositivos equivalentes).

## Obrigatório no PR
- Link da tarefa, escopo, evidências, testes executados (com comando e resultado), capturas desktop/mobile se visual, risco, plano de rollback e impacto multitenant.
- Código de produção e seus testes no mesmo PR; exceções justificadas e aprovadas.
- Revisor diferente do implementador; QA independente de feature crítica; especialista de segurança para auth, tenancy, uploads, domínios e estoque.
- Mudança em regra, mensagem de erro ou contrato documentada.

## Bloqueio imediato
Falha de isolamento de cliente; autorização quebrada; possível estoque negativo; secrets expostos; migração com perda; build/teste essencial falhando; payload que revela stack trace; domínio desconhecido servindo loja incorreta. Não liberar em produção.

## Claude Code, design de marca e entrega rastreável (obrigatório)
1. Diretórios canônicos: `.claude/skills/` e `.claude/agents/`; não usar pastas Codex duplicadas.
2. Antes de qualquer UI comercial, aplicar `design-authenticity` e `brand-art-direction`; depois revisar com `visual-qa-review` e `mobile-desktop-experience`. O site deve ser autoral, com voz/fotos reais e qualidade perceptível no desktop e mobile; não replicar screenshots.
3. Backlog público de demonstração é `backlog/index.html`, alimentado por `backlog/data.json`; o status só muda mediante commit/PR. O painel não concede autorização para editar produção.
4. Para **cada cartão**, usar branch identificada, commits pequenos, testes e `git push` autenticado para remote configurado. Se faltar remote/permissão, deixar status bloqueado e **não alegar entrega no repositório**.
5. Revisões técnicas, QA e críticas visuais são independentes. Merge/deploy na produção exige checks configurados, proteção da branch e autorização humana.
6. Marcar cartão `done` apenas após PR integrado, checks, evidências e URL/hash reais. Validador `python scripts/validate_backlog.py` obrigatório.

## Organização GitHub e fonte das entregas
- Seguir `docs/31-organizacao-github.md` e usar skill `github-repository-governance` ao estruturar projetos/repositórios.
- Um monorepo privado `catalog-platform`; tenant/cliente não é repositório nem aplicação duplicada.
- GitHub Issues/Project serão fonte operacional quando configurados; o painel HTML é snapshot independente até existir sincronização implementada e revisada.
- Não criar remote, PR, issue, projeto GitHub, tag ou release fictício. Nenhum subagente substitui aprovação humana real.


## Estado remoto verificado vs declarado
O usuário informou a criação de `catalog-platform/catalog-platform`, mas somente ferramentas autenticadas na máquina de execução podem confirmar acesso, visibilidade, branch default, permissões e envio. Não afirmar que houve push, merge, Issue, Project, Pages ou deploy sem checar. Para onboarding seguir `docs/32-configuracao-github-real.md`.
