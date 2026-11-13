# 25 — SiteConfig estático de F1 e migração segura

## Objetivo
`SiteConfig` é a fonte de dados temporária do primeiro site. O frontend renderiza componentes compartilhados a partir desta configuração. O conteúdo e a marca não ficam embutidos em JSX. O exemplo está em `clients/empadas/site-config.example.json` e **não está autorizado a produção** (`publishable:false`, `isDemo:true`).

## Contrato mínimo
- `schemaVersion`: inteiro de versão; validar com schema versionado antes do build.
- `tenantKey`: identificador estável para seed/migração, diferente de nome público.
- `identity`, `theme`, `navigation`, `contact`, `categories`, `products`, `seo` compõem o site.
- `categories[].key` e `products[].key` são identificadores estáveis, independentes de slug; permitem importação idempotente para F2.
- `products[].priceCents` é inteiro não negativo **quando publicado**, nulo permitido somente draft em arquivo de demonstração.
- `products[].categoryKeys` deve apontar apenas para categorias da mesma configuração.
- `publishable:true` exige validação de texto, foto autorizada, contato real e SEO aprovado; exigir também pipeline de aprovação comercial antes de deploy.

## Validações do builder
1. Falhar build de produção se `isDemo=true`, `publishable=false`, placeholders `[...]` ou campos públicos obrigatórios ausentes.
2. Rejeitar chaves duplicadas, cores inválidas, links perigosos, uploads remotos não autorizados e IDs de categoria inexistentes.
3. Criar build de preview mesmo com dados incompletos desde que claramente rotulado como **demonstração** e não indexado.
4. Testar caso com duas fixtures distintas para evitar marca fixa dentro do componente.

## Migração F2
Importar com upsert por `tenantKey + product.key/category.key`, comparar preços/ordens/imagens e URLs, habilitar leitura via API por feature flag. Não permitir duas fontes de escrita ativas sem estratégia. Resultado de importação deve conter contagens, alterações, erros e checksum.


## Ambientes do storefront (implementado no F0-01)
- `CATALOG_ENV` deve ser `production` ou `preview` em build/execução de produção do Next; ausente ou desconhecido derruba o build (falha fechado). Em `next dev`/testes assume `preview`.
- `production` roda `publishErrors` e bloqueia demo, placeholders `[...]`, imagens remotas, produtos sem categoria ativa e campos públicos ausentes. `preview` aceita demonstração, rotulada e `noindex`.
- `SITE_CONFIG_PATH` aponta o arquivo; padrão: `clients/empadas/site-config.example.json`.
- Débito conhecido: imagens (logo/hero/produto) ainda não são renderizadas; entram no F1 com fotos autorizadas.
