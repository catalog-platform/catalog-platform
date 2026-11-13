# Backlog visual (MVP)

Painel visual *somente leitura* para acompanhar tarefas por fase e por status.

## Visualizar

Na raiz do projeto: `python -m http.server 8000`; acessar `http://localhost:8000/backlog/`.

## Atualizar

Editar `data.json` com ID/status/evidências reais; executar `python scripts/validate_backlog.py`; abrir PR; revisar e publicar. Não marcar concluído antes do merge.

## Publicar

GitHub Pages: Settings → Pages → Build and deployment → Source: GitHub Actions. O workflow `.github/workflows/backlog-pages.yml` publica apenas o diretório `backlog/` após merge na `main`. URL depende da configuração do repositório; ela ainda não existe neste kit.

> ⚠️ O painel não usa API de GitHub nem é atualizado em tempo real. O GitHub Pages pode ser público mesmo com o repositório privado. Não incluir segredos, preços confidenciais, dados de cliente ou incidentes de segurança.
