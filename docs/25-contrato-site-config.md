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

## Extensão F1-02: família visual "caixa-carimbo" (direção A)
`schemaVersion` continua `1`: todos os campos abaixo são **opcionais com default**; configs antigas seguem válidas e renderizam o layout genérico.

| Campo | Default | Uso |
|---|---|---|
| `theme.family` | `generic` | `generic` ou `caixa-carimbo` (escolhe o conjunto de componentes; sem fork por cliente) |
| `theme.colors.accent/surfaceDark/paper/highlight` | `null` | carimbo, interior escuro do cardápio, papel de talão, faixa de tamanhos (fallback no CSS) |
| `theme.colors.fillings[]` | `[]` | até 8 cores de recheio/sabor, usadas nas marcas das ilustrações (vazio = paleta neutra do componente) |
| `theme.fontHeading/fontBody` | obrigatórios | `"Big Shoulders Display"` e `"Bitter"` mapeiam para fontes **auto-hospedadas** via `next/font/local` (WOFF2 em `src/fonts`, licença OFL); outros nomes passam como família CSS |
| `hero` | `{}` | `kicker`, `titleLines[]` (vazio = nome), `lede`, `ctaLabel`, `ctaDisabledNote`, `secondaryLabel`, `illustrationCaption`, `ribbon` (fita), `stamp {arcText,centerText,footText}` (carimbo decorativo), `tray {cells[],emptyLabel,ariaLabel}` (bandeja 4 colunas; `cells` = índice em `fillings`, `-1` = casa vazia) |
| `sections.menu/sizes/order/contact` | títulos padrão | `heading` (use `\n` para quebrar linha), `intro`, `note` |
| `order` | `{}` | `comandaLabel`, `steps[{title,text}]` (comanda "como encomendar"), `messageHeading`, `messageLines[]` (mensagem pré-montada; também é o texto do link de WhatsApp do CTA), `caption` |
| `boxSizes[]` | `[]` | `{key,label,count}`: tamanhos de caixa desenhados em pontos (um por unidade) |
| `categories[].layout` | `lista` | `talao`, `etiquetas`, `bandeja`, `prosa` (talão curto); `lista` cai no talão na família nova |
| `categories[].description`, `products[].fillingColor`, `contact.deliveryInfo` | `null` | texto da categoria, cor da marca do sabor, retirada/entrega/área |

Validações novas: `boxSizes[].key` único; `hero.tray.cells[i]` precisa apontar para uma cor existente (`fillings`, ou a paleta padrão de 4). `publishErrors` não mudou: demo, `publishable=false` e placeholders `[...]` (inclusive nos campos novos) continuam bloqueando `CATALOG_ENV=production`.

Regras de renderização: em demonstração aparecem banner, selo "exemplo" (kicker e mensagem) e "Pendente de aprovação" nos contatos ausentes; fora dela, linhas de contato sem dado são omitidas. Sem número de WhatsApp o CTA é um botão `aria-disabled` com rótulo, sem `href`. O contato nunca promete reserva de estoque.

E2E: `e2e/fixtures/loja-gama.json` (marca fictícia, produtos e WhatsApp) é buildada em `NEXT_DIST_DIR=.next-gama` e servida em `:3102`, ao lado do demo das empadas em `:3101`.

### Regras adicionais (revisão F1-02)
- **Contraste de recheio:** `products[].fillingColor` e `theme.colors.fillings[]` precisam permitir texto legível (razão >= 4.5:1) com a tinta (`theme.colors.primary`) **ou** com o papel (`theme.colors.paper`, padrão `#EBD7B0`). `validateSiteConfig` rejeita cores que falham nas duas opções. Nas etiquetas de caixa o componente escolhe, por luminância, a cor de texto com maior contraste.
- **Texto vira mensagem de WhatsApp:** `order.messageLines` é enviado como texto do CTA principal e o nome de cada produto entra na mensagem do link do produto. Não coloque nesses campos dados que não possam ir para a conversa (e lembre que placeholders `[...]` bloqueiam produção).
- **Bandeja (`layout: bandeja`):** peças em faixa única com legenda curta (nome do produto), preço e link; a descrição do produto não é exibida nesse layout.
- **Ilustração:** todas as empadas são fechadas (forminha de papel branca plissada e tampa dourada lisa); sabores se distinguem só pela marca de cor (`fillingColor`).
- **Logo:** `theme.logoUrl` é um arquivo estático interno em `apps/storefront/public/` (ex.: `/brand/lena-logo.webp`, servido em `/brand/lena-logo.webp`). Aparece no cabeçalho (`next/image`, 64x64 fixos, `alt` = `identity.displayName`, link para `/`) e vira o ícone do site; com `null` o nome fica em texto. URL `https://` é aceita em preview, mas `publishErrors` bloqueia logo remota em produção.
- **Nota do cardápio:** `sections.menu.note` é um aviso curto exibido sob o título do cardápio (usado no demo: "Valores de exemplo, só para visualizar..."). Preços de exemplo no demo não afrouxam `publishErrors`: `isDemo`, `publishable` e placeholders continuam bloqueando produção.
