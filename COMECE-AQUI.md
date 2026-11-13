# COMECE AQUI — GitHub + Claude Code — 13/11/2026

## Seu repositório
`https://github.com/catalog-platform/catalog-platform`

Este ZIP é o kit de **instruções, skills, agentes, backlog inicial e documentação**. Ainda não contém a implementação funcional do site público, painel ou API. Não é um instalador e não faz push automaticamente.

## Pré-requisitos do seu computador Windows
- Git instalado e autenticado no GitHub; recomendável GitHub CLI (`gh`), com login (`gh auth login`).
- Claude Code instalado e autenticado. Disponibilidade de modelos depende de plano, conta e ambiente.
- Node.js LTS e npm ou pnpm (para F0/F1). Python 3 se quiser rodar validação e painel local.
- Visual Studio Code recomendado. Docker e .NET SDK apenas quando começarem tarefas que dependam deles.
- Permissões no repositório para criar branches/PRs. Para publicar, a confirmação humana continua obrigatória.

## Passo a passo (PowerShell no Windows)

1. Baixe/extrai este ZIP. Ele contém a pasta `catalog-platform-kit-v4`.
2. Abra o PowerShell na pasta na qual deseja guardar o repositório:

```powershell
git clone https://github.com/catalog-platform/catalog-platform.git
cd catalog-platform
git remote -v
git status
```

3. **Se o repositório já contém arquivos**, leia-os e faça merge consciente com o kit: não sobrescreva trabalho anterior. Se for novo ou apenas README padrão, copie os **conteúdos** de `catalog-platform-kit-v4/` para a raiz do clone, incluindo pastas ocultas `.claude`, `.github` e `.gitignore`:

```powershell
# Atualize para o caminho onde você extraiu o ZIP:
$kit = 'C:\CAMINHO\catalog-platform-kit-v4'
Get-ChildItem -LiteralPath $kit -Force | Copy-Item -Destination (Get-Location) -Recurse -Force
# Revise diferenças e arquivos não rastreados antes de qualquer commit:
git status --short
git diff --stat
```

4. Valide localmente:

```powershell
python scripts/validate_backlog.py
python scripts/validate_kit.py
```

5. Abra Claude Code **dentro da raiz do repositório**:

```powershell
claude
```

No Claude Code, escolha `/model` → Sonnet 5.5 e `/effort medium` (ou selecione os disponíveis equivalentes). Cole **integralmente o conteúdo de `PROMPT-INICIAL-CLAUDE.md`**.

6. Autorize somente as operações adequadas: `git status`, arquivos de código, execução dos testes, criação de branch, commits e push de feature. **Não conceda autorização irrestrita a `main`, produção, recursos pagos ou segredos**.

7. O Claude fará o primeiro PR do bootstrap, caso esteja autenticado e tenha permissão; se não estiver, solicitará somente o acesso estritamente necessário. Você revisa o PR e faz merge. Para a próxima tarefa use `PROMPT-CONTINUAR-ETAPA.md` com o ID de card.

## Github Project + backlog
Crie um GitHub Project privado (se disponível) na organização `catalog-platform`: `Plataforma | Backlog e Releases`. Colunas `Backlog`, `Pronto`, `Em desenvolvimento`, `Em revisão`, `Bloqueado`, `Concluído`. Se GitHub CLI com `project` não tiver autorização, cadastre pelo navegador. **Não importar 31 issues de uma vez no primeiro PR**; priorize os primeiros cartões e normalize antes de automatizar.

O quadro `backlog/index.html` é um snapshot sem sincronização automática com Projects. Use `python -m http.server 8000` na raiz e acesse `http://localhost:8000/backlog/`. O GitHub Pages só publicará se você optar por habilitar a publicação e confirmar ausência de dados sensíveis. Leia `docs/29-painel-backlog.md`.

## Fases
- F0: documentação, estrutura, storefront mínimo, configs por tenant, QA inicial.
- F1: lançamento público do site das empadas com conteúdo fixo **aprovado** pelo cliente.
- F2: API, DB, painel e cadastros.
- F3: controle de estoque e concorrência.
- F4: onboarding de múltiplas empresas e domínios personalizados.

Não tratar a ausência do nome, imagens ou preços reais do primeiro cliente como autorização para inventá-los. Prévia fictícia com aviso somente para desenvolvimento.
