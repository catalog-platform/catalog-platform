# 29 — Página para acompanhar o backlog

## MVP entregue
`backlog/index.html` é um painel responsivo, **somente leitura**, com busca, filtros por fase/status, cards, progresso e links para PR/evidências quando existirem. Ele consome `backlog/data.json` versionado no repositório.

## Fonte de verdade e atualização
- Cada cartão possui ID estável, fase, status, prioridade, owner, resumo, dependências, critérios e links de evidência.
- O agente registra andamento por commit e PR. O painel publicado só reflete o JSON **depois do merge/deploy**.
- Estados: `todo`, `ready`, `in_progress`, `in_review`, `blocked`, `done`.
- `done` exige `commit`, `prUrl`, `completedAt` e evidências verificáveis, validados em `scripts/validate_backlog.py`.
- `backlog/data.json` não equivale a integração em tempo real com Issues/Projects. Isso fica como evolução quando necessário.

## Rodar localmente
Na raiz do projeto, executar `python -m http.server 8000` e abrir `http://localhost:8000/backlog/`. Abrir com `file://` pode bloquear o `fetch` do JSON.

## Publicar
O workflow `.github/workflows/backlog-pages.yml` valida alterações e **somente publica** `backlog/` no GitHub Pages quando o proprietário habilitar Pages > Source = GitHub Actions e definir a variável do repositório `PUBLISH_BACKLOG_PAGES=true`. Sem esse opt-in, o deploy é ignorado. Como Pages tende a ser público, **não** publicar tickets confidenciais ou dados de clientes. Caso backlog seja privado, usar hosting com autenticação — não pressupor que repo privado torna Pages privado.

## Decisão do proprietário (2026-11-13)
O backlog **não** será publicado no GitHub Pages. O painel é consultado localmente. O workflow de Pages continua opt-in e desabilitado; mudar isso exige nova decisão do proprietário.

## Evolução futura
Painel autenticado dentro do Admin + dados sincronizados de Issues/Projects ou do próprio backend, com permissões e histórico. Não implementar antes de necessidade real.

## Organização no GitHub
Ver `docs/31-organizacao-github.md` para o Project da organização, views, campos e estratégia de não duplicar fontes de verdade. Quando o Project estiver configurado, ele será a fonte operacional recomendada; o JSON não muda de status automaticamente até a integração ser construída.
