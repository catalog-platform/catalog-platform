# 13 — Pipeline de CI/CD, releases e rollback

## Branching
`main` protegida; branches pequenas `feat/F2-123-products` ou `fix/...`; PR obrigatório; code owners por caminho. Sem commits diretos a main. Versão/tag por release e registro de mudanças.

## CI de pull request
1. Checar formatação, lint, TypeScript strict, testes unitários e build de apps.
2. API restore/build/analyzers/testes unitários.
3. Banco Testcontainers + integração/contratos/isolamento.
4. Audit de dependências e secret scan; checar migração para produção quanto a operações destrutivas.
5. Preview efêmero quando houver frontend; screenshots e testes Playwright em rotas críticas.
6. PR aponta TASK, ADR aplicável e evidências de teste. Approval de quem não implementou.

## Deploy staging → produção
1. Merge protegido e artefatos reproduzíveis com versionamento.
2. Migração **expand** compatível com app atual; não remover coluna na mesma release que consumidores usam.
3. Deploy API e frontend com ordem planejada, verificação de health e smoke em staging.
4. Revisão QA + líder técnico, aprovação humana para produção.
5. Deploy produção controlado, smoke por host/tenant, observar métricas e erros.
6. Finalizar mudança em migração **contract** apenas release posterior e com evidência de que consumidores antigos já não dependem dela.

## Rollback
- Frontend: reverter deployment para versão anterior aprovada.
- API: reverter imagem/tag. Rollback deve ser compatível com esquema **expandido**; nunca assumir `dotnet ef database update` reverso seguro em produção.
- Banco: recuperar por backup/PITR **somente com plano de incidente**, considerando perda de escritas e custo de paralisação. Preferir forward-fix em migrações aditivas.
- Conteúdo: manter histórico de publicação e versão recuperável por tenant.
- Após rollback, executar smoke em URLs reais e rever dados críticos.

## Bloqueadores
Falha em testes de isolamento, auth, segurança, estoque, E2E crítico ou health; sem plano de rollback; migration destrutiva; segredos em PR; resultado de QA ausente.

## Feature flags
Para ativar F2 sobre F1, manter flag por tenant, rollout inicial só no cliente de teste, observar e depois ativar demais. Flags devem ter dono e data de remoção.
