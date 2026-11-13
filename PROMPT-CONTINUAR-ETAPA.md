# Prompt curto para cada entrega seguinte (Claude Code)

Continue a plataforma `catalog-platform/catalog-platform` usando `CLAUDE.md` e as skills/subagentes pertinentes. **Execute somente o cartão `F0-01`** (substitua o ID por um cartão do backlog após o merge anterior), garantindo que `main` esteja sincronizada e limpa antes de abrir uma branch curta.

1. Leia o cartão e somente os documentos necessários; confirme dependências e critérios de aceite.
2. Faça plano breve (máximo 8 linhas), indique skill(s) necessária(s) e executor/revisor; não crie agentes redundantes.
3. Implemente somente o escopo, com testes automatizados adequados, UX mobile/desktop e revisão independente. Para tela: screenshots e crítica visual; para API: testes de erros, auth/tenant e integração; para estoque: concorrência.
4. Rode lint, typecheck, testes e build que existirem e sejam afetados; corrija falhas reais. Não marque checks como aprovados se não puder executá-los.
5. Atualize documentação e status/evidência do backlog sem declarar `done` antes da aprovação/merge/release aplicável.
6. Faça commits com ID da tarefa; push da branch; abra PR com evidências, desde que a autenticação permita. Sem merge ou produção sem aprovação humana.
7. Encerre informando arquivos, testes reais, SHA, branch, PR, riscos, bloqueios e próximos passos em até 20 linhas.

Não trabalhe em outro cartão, não antecipe F2/F3 e não invente conteúdo do cliente. Use esforço `medium` por padrão; suba para `high` apenas se complexidade comprovar necessidade.
