# 25 — SiteConfig estático de F1 e migração segura

## Objetivo
`SiteConfig` é a fonte de dados temporária do primeiro site. O frontend renderiza componentes compartilhados a partir desta configuração. O conteúdo e a marca não ficam embutidos em JSX. O exemplo está em `clients/empadas/site-config.example.json` e **não está autorizado a produção** (`publishable:false`, `isDemo:true`).

## Contrato mínimo
- `schemaVersion`: inteiro de versão; validar com schema versionado antes do build.
- `tenantKey`: identificador estável para seed/migração, diferente de nome público.
- `identity`, `theme`, `navigation`, `contact`, `categories`, `products`, `seo` compõem o site.
- `categories[].key` e `products[].key` são identificadores estáveis, independentes de slug; permitem importação idempotente para F2.
- `products[].priceCents` é inteiro não negativo **quando publicado e sem `variants`**, nulo permitido somente draft em arquivo de demonstração. Com `variants`, `priceCents` do produto deve ser `null` e o preço mora em `variants[].priceCents` (ver "Variantes, fotos e ficha pública").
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
| `theme.colors.accent/surfaceDark/paper/highlight/sand` | `null` | `accent`: títulos e ênfase (carimbo); `surfaceDark`: cabeçalho, interior escuro do cardápio, contato, rodapé e barra do pedido (texto em `paper`); `paper`: cartões e talões; `highlight`: seleção, foco e faixa de tamanhos (texto em `primary`); `sand`: areia, fundo de bandejas e faixas (campo novo da paleta de nov/2026, opcional: sem ele o CSS deriva do fundo). Fallbacks no CSS |
| `theme.colors.fillings[]` | `[]` | até 8 cores de recheio/sabor, usadas nas marcas das ilustrações (vazio = paleta padrão de 4 recheios do componente: oliva, mel, castanha e oliva escuro) |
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
- **Contraste de recheio:** `products[].fillingColor` e `theme.colors.fillings[]` precisam permitir texto legível (razão >= 4.5:1) com a tinta (`theme.colors.primary`) **ou** com o papel (`theme.colors.paper`, padrão `#FBF6EA`). `validateSiteConfig` rejeita cores que falham nas duas opções. Nas etiquetas de caixa o componente escolhe, por luminância, a cor de texto com maior contraste.
- **Texto vira mensagem de WhatsApp:** `order.messageLines` é enviado como texto do CTA principal e o nome de cada produto entra na mensagem do link do produto. Não coloque nesses campos dados que não possam ir para a conversa (e lembre que placeholders `[...]` bloqueiam produção).
- **Bandeja (`layout: bandeja`):** peças em faixa única com legenda curta (nome do produto), preço e link; a descrição do produto não é exibida nesse layout.
- **Ilustração:** todas as empadas são fechadas (forminha de papel branca plissada e tampa dourada lisa); sabores se distinguem só pela marca de cor (`fillingColor`).
- **Logo:** `theme.logoUrl` é um arquivo estático interno em `apps/storefront/public/` (ex.: `/brand/lena-logo.webp`, servido em `/brand/lena-logo.webp`). Aparece no cabeçalho (`next/image`, 64x64 fixos, `alt` = `identity.displayName`, link para `/`) e vira o ícone do site; com `null` o nome fica em texto. URL `https://` é aceita em preview, mas `publishErrors` bloqueia logo remota em produção.
- **Nota do cardápio:** `sections.menu.note` é um aviso curto exibido sob o título do cardápio (usado no demo: "Valores de exemplo, só para visualizar..."). Preços de exemplo no demo não afrouxam `publishErrors`: `isDemo`, `publishable` e placeholders continuam bloqueando produção.

## Extensão F1-03: páginas e montador de pedido
`schemaVersion` continua `1`; tudo abaixo é opcional com default (configs antigas seguem válidas).

### Rotas estáveis
| Rota | Conteúdo | `<title>` / description |
|---|---|---|
| `/` | hero com bandeja e CTAs (sem bloco de destaques: o "Doces para começar" saiu a pedido do proprietário), "Encomendar" (`hero.ctaLabel`, vai a `/encomendar`) e "Ver cardápio" (`hero.secondaryLabel`) | `seo.title` / `seo.description` |
| `/cardapio` | categorias (talão, etiquetas, bandeja, prosa) e tamanhos de caixa | `seo.pages.cardapio` ou "Cardápio · {marca}" |
| `/encomendar` | montador de pedido (client component, ver abaixo) | `seo.pages.encomendar` ou "Encomendar · {marca}" |
| `/contato` | remetente, horário, retirada/entrega, WhatsApp e "como encomendar" (comanda) | `seo.pages.contato` ou "Contato · {marca}" |

Todas têm um único `h1`, skip-link, `noindex` em demonstração (prefixo `[Demonstração]` no título) e `canonical` = `seo.canonicalUrl` + rota quando existe. `navigation[].href` deve apontar para essas rotas; o item da página atual recebe `aria-current="page"` (comparação sem barra final e sem hash). A família `generic` usa as mesmas rotas com marcação simples.

### Novos campos
| Campo | Default | Uso |
|---|---|---|
| `sections.builder {heading,intro}` | "Monte sua\nencomenda" | título (h1) e introdução de `/encomendar` |
| `seo.pages.{cardapio,encomendar,contato} {title,description}` | `null` | SEO por página |
| `order.minLeadHours` | `0` | antecedência mínima entre agora e a data/hora do pedido |
| `order.blockedWeekdays[]` | `[]` | dias sem encomenda (0 = domingo ... 6 = sábado). A data sugerida pula esses dias e a validação mostra "Não aceitamos encomendas para <dia>" antes de olhar a antecedência. Lena: `[1, 4]` (segunda e quinta), pedido do proprietário em 03/12/2026 |
| `order.timeStepMinutes` | `30` | intervalo entre horários gerados (5 a 120; divisor de 60 ou múltiplo de 60) |
| `order.timeRange {start,end}` | `08:00`–`20:00` | faixa gerada a cada `timeStepMinutes`, fim inclusivo. **Valores técnicos padrão, a confirmar com o horário real da Lena** (o demo os usa como exemplo e mostra a dica "Horários de exemplo") |
| `order.timeSlots[]` ("15:00") | `[]` | horários fixos; se houver, **têm prioridade** sobre `timeRange`/`timeStepMinutes` |
| `order.fulfillmentOptions[{key,label,messageLabel,requiresAddress}]` | `[]` | rádios retirada/entrega; vazio = não pergunta. `label` é o texto da tela (pode ter "(exemplo)"); `messageLabel` é o que entra na mensagem (padrão: `label`). A linha da mensagem é "Retirada/entrega: ...". `requiresAddress` (default `false`) pede endereço ou CEP ao escolher a opção (ver "Endereço de entrega") |
| `order.messageTemplate` | `null` (modelo padrão: a linha de entrega é `Como receber: {entrega}`, não mais "Retirada/entrega: Retirada") | marcadores `{marca} {itens} {quando} {data} {hora} {entrega} {endereco} {complemento} {nome} {observacoes} {total}` (`{endereco}` e `{complemento}` só têm valor quando a opção escolhida tem `requiresAddress`); linha cujos marcadores ficam vazios é omitida |
| `order.unitNoun {singular,plural,oneText}` | empada/empadas/"uma empada" | substantivo em totais e validação |
| `order.whatsappLabel` | "Enviar pelo WhatsApp" | rótulo do botão do montador |

`hero.ctaLabel` agora é o rótulo do CTA principal (link interno para `/encomendar`; default "Encomendar"). O WhatsApp direto ficou em `/contato` e no montador. Validações novas: marcador desconhecido no template, horários e chaves de entrega duplicados, `highlightKeys` inexistentes. `publishErrors` não mudou.

### Montador de pedido (`/encomendar`)
- Estado no navegador e **guardado em `sessionStorage`** (chave `catalog-order:<tenantKey>`, só neste aparelho e nesta aba, apagado ao fechar a aba): nada é enviado a servidor nem guardado em `localStorage`; não há estoque, reserva, carrinho em servidor ou pagamento. Se o armazenamento estiver bloqueado, o montador funciona sem guardar. Texto fixo: "Nada é enviado a servidor. O pedido fica só neste aparelho, nesta aba, até você fechar a aba ou limpar o pedido." e "O pedido não reserva produtos: a disponibilidade é confirmada na conversa."
- Itens: todos os produtos `PUBLISHED` de categorias ativas (0 a 999 por produto). Total em R$ só quando todos os itens escolhidos têm preço, sempre rotulado "estimado".
- Atalhos de caixa (`boxSizes`) apenas somam `count` ao sabor escolhido; não há regra de preço ou de mistura.
- Mensagem: `buildOrderMessage(config, state)` em `src/site-config/order.ts` (função pura). Datas são tratadas como data local de calendário (sem conversão de fuso), formato "sex, 20/11".
- Validação ao enviar/copiar (`validateOrder`): "Escolha a data.", "Escolha o horário.", "Escolha retirada ou entrega.", "Escolha ao menos uma empada." etc.; mensagens ligadas por `aria-describedby`, foco no primeiro erro; a pré-visualização nunca é bloqueada.
- "Enviar pelo WhatsApp" é link `wa.me` com texto codificado; sem `contact.whatsappE164` vira botão `aria-disabled` com a nota `hero.ctaDisabledNote`. "Copiar mensagem" usa a Clipboard API e cai para cópia por seleção.

## Exportação estática (GitHub Pages)
`npm run build:static` (em `apps/storefront`) gera `apps/storefront/out` com `output: "export"`, `trailingSlash`, `images.unoptimized` e `basePath` vindo de `NEXT_PUBLIC_BASE_PATH` (padrão `/empadas-previews/lena`; sem barra final). Também lê `CATALOG_ENV` (padrão `preview`, então a demo exporta noindex e rotulada) e `SITE_CONFIG_PATH`. `CATALOG_ENV=production` continua falhando com a demo. Links (`next/link`), scripts, fontes `.woff2`, logo e ícone respeitam o `basePath` (arquivos de `public/` usados fora de `next/link` passam por `publicUrl()` em `src/site-config/base-path.ts`). O build normal (`npm run build`) não muda. Publicar o conteúdo de `out/` na pasta `empadas-previews/lena` do site de GitHub Pages.
O script também duplica `__next.<rota>/__PAGE__.txt` como `__next.<rota>.__PAGE__.txt` (nome que o prefetch do Next 16 pede), evitando 404 em hospedagem estática. `npm run check:static` confere os arquivos, o basePath e a navegação sem 404 nem erro de console.

Link do WhatsApp acima de 1800 caracteres (`WA_LINK_MAX`): o botão fica desabilitado com "Pedido muito grande, use Copiar mensagem."; a mensagem continua completa para copiar. No mobile há barra fixa com o resumo e "Ver mensagem"; o resumo para leitor de tela é um `role=status` curto, atualizado após 800 ms sem mudanças.

Horário do montador: sempre um `select` nativo (label "Horário", opção inicial "Escolha o horário"). Para hoje, e para qualquer horário dentro da antecedência `minLeadHours`, os slots que já passaram saem da lista (relógio local do navegador, sem conversão de fuso); sem slot sobrando aparece "Sem horários disponíveis hoje, escolha outra data.". Validação: o horário precisa ser um slot da lista ("Escolha um dos horários da lista.") e não pode já ter passado ("Esse horário já passou. Escolha outro horário."). Trocar a data descarta um horário que deixou de ser válido. `timeStepMinutes`/`timeRange` inválidos (passo que não divide 60, start >= end) são recusados pela validação do config.

## Endereço de entrega no montador
`order.fulfillmentOptions[].requiresAddress` (boolean, default `false`, retrocompatível). Ao escolher uma opção com `true` (ex.: "Entrega"), `/encomendar` mostra, sem recarregar, "Endereço ou CEP" (textarea de 2 linhas, `autocomplete="street-address"`, até 200 caracteres) e "Complemento / ponto de referência" (opcional, até 120). A animação de entrada some com `prefers-reduced-motion`.
- Aceita qualquer texto. Se o valor for só 8 dígitos (com ou sem hífen, pontos e espaços), é CEP e vai na mensagem como `CEP 89010-000`.
- Validação ao enviar/copiar: obrigatório ("Informe o endereço de entrega ou o CEP."); texto livre com ao menos 6 letras/números e pelo menos 1 letra ("Rua A, 12" passa; "123456789" não) ou CEP válido ("Esse endereço está muito curto: informe rua e número ou o CEP."). Erros por `aria-describedby`, foco no primeiro erro, prévia nunca bloqueada.
- Mensagem: linhas `Endereço: ...` e `Complemento: ...` logo após `Como receber:` (marcadores `{endereco}` e `{complemento}` no `messageTemplate`), **só quando a opção escolhida exige endereço**; ao trocar para retirada o campo some, o texto digitado fica só no estado do navegador e não entra na mensagem. Quebras de linha viram vírgulas.
- Privacidade: não há consulta a API de CEP (nenhum dado vai a terceiros) e nada é enviado a servidor (fica só no `sessionStorage` desta aba); a UI avisa "O endereço só vai na mensagem do WhatsApp. Fica só neste aparelho, nesta aba, até você fechar ou limpar o pedido.". O limite de 1800 caracteres do link wa.me continua valendo.

## Demo das empadas (dado de exemplo)
`clients/empadas/site-config.example.json` segue `isDemo=true` e `publishable=false` (produção continua bloqueada). Os sabores de salgado (Tradicionais, Especiais, Mini) e suas descrições são **dados fictícios de demonstração**, autorizados pelo proprietário só para visualizar o cardápio; Limão, Maracujá e Morango são reais. O WhatsApp da Lena (`5547992730459`, exibido como `(47) 99273-0459`) é real; preços, horário, entrega e remetente seguem de exemplo ou pendentes. Fixtures de teste nunca usam esse número: `e2e/fixtures/loja-gama.json` tem número fictício e `e2e/fixtures/loja-sem-whatsapp.json` não tem número (cobre o estado desabilitado).

### Nota de migração (horário do montador)
Tenants que não configuram `order.timeSlots` passavam a ter um `input time` livre; agora recebem um `select` com horários de 30 em 30 minutos entre 08:00 e 20:00 (`timeStepMinutes`/`timeRange` padrão, a confirmar com o horário real). Para voltar a faixas próprias, configure `timeRange`/`timeStepMinutes`; para horários fixos, `timeSlots`. Se hoje não restar horário (noite ou antecedência), a data mínima do campo avança para o próximo dia com horário disponível. Um horário escolhido que deixa de estar disponível porque o relógio avançou volta a "Escolha o horário" e sai da prévia.

## Refinos do montador (home sem destaques, pedido na aba)
- **Home:** sem bloco de destaques. O campo `home` (`highlightHeading`/`highlightKeys`) foi **removido do schema**; configs antigas que ainda o tenham seguem válidas (a chave desconhecida é ignorada, inclusive com produto inexistente). Removido do demo e das fixtures.
- **Pedido guardado na aba:** `sessionStorage`, restaurado ao recarregar ou voltar do cardápio (aviso "Seu pedido anterior foi restaurado..."); só campos conhecidos, produtos que ainda existem, quantidades limitadas a 999 e data que já passou é descartada. **Decisão:** copiar ou abrir o WhatsApp **não** limpa o pedido automaticamente; há o botão "Limpar pedido" (confirmação "Sim, limpar"/"Manter"). Pura: `serializeOrderState`/`parseOrderState` em `src/site-config/order.ts`.
- **`?sabor=`:** soma 1 ao pedido guardado e a chave sai da URL (`history.replaceState`, outros parâmetros ficam), então recarregar não soma de novo. Sabor inexistente: "Não encontramos esse sabor. Escolha abaixo." (`role=status`). A leitura acontece depois de montar (na navegação do Next a página renderiza antes de a URL mudar).
- **Limites com aviso (regiões `role=status`):** observações coladas acima de 280 são cortadas com "Texto cortado em 280 caracteres"; quantidade acima de 999 vira 999 com "Máximo de 999 por sabor"; a partir de 500 unidades no total, "Pedido grande: combine prazo e entrega na conversa" (só aviso, sem regra de negócio, os botões continuam).
- **Erros:** além dos erros em cada campo, o resumo `role=alert` "Faltam: data, horário, ..." com links que focam cada campo fica junto dos botões (os erros inline não são alertas, para não duplicar o anúncio). Sem horário nenhum na data, só vale a orientação da data ("Sem horários disponíveis..."): não aparece "Escolha o horário.".
- **Sem JavaScript:** `<noscript>` no topo de `/encomendar`: "O montador precisa de JavaScript. Chame no WhatsApp: (número do config)" (link wa.me), ou texto neutro se não há número; o formulário fica oculto (`scripting: none`).

## Regra: nenhuma palavra é partida no meio
Botões, fichas, rótulos e títulos nunca quebram uma palavra (sem `overflow-wrap: anywhere` nem hífen automático; se faltar largura, o conteúdo passa para a linha de baixo: a etiqueta "PEDIDO" fica acima do texto, as fichas vão a 1 por linha, os tamanhos de caixa quebram em linhas). A verificação automática é `scripts/broken-words.mjs` (detecta palavra com mais de uma linha), usada em `e2e/palavra-partida.spec.ts` (320 e 360 px, fonte 130% e 160%, todas as rotas e estados) e em `scripts/mobile-audit.mjs` (achado `palavra-partida`). A legenda da ilustração do hero (`hero.illustrationCaption`, texto de demonstração) é discreta e opcional: use `null` em produção.

## Pedir um sabor do cardápio (`/encomendar?sabor=<chave>`)
No cardápio cada item tem um link discreto "Pedir" para `/encomendar?sabor=<chave-do-produto>` e cada categoria tem um único CTA "Encomendar estes sabores" (`/encomendar`); o "Perguntar pelo WhatsApp" repetido por item foi removido (o WhatsApp direto continua no hero e em `/contato`). O montador lê `window.location.search` no cliente com `useSyncExternalStore` (sem `Suspense`, então funciona no export estático): no HTML estático vale a busca vazia e, depois da hidratação, a chave do sabor remonta o montador com 1 unidade pré-selecionada e o aviso "<sabor> já está no seu pedido (1 unidade)". Chave que não é de um produto publicado é ignorada. No export com `trailingSlash` o link vira `/encomendar/?sabor=<chave>`.

## Busca e filtro do cardápio (F1-03, `/cardapio`)
Sem campos novos no `SiteConfig` (`schemaVersion` segue 1): a barra usa só `categories` ativas e `products` publicados. Vale para a família `caixa-carimbo`; a família `generic` mantém a lista simples sem busca (débito).
- **Filtro puro:** `filterMenu(config, {q, category})` em `src/site-config/menu-filter.ts` devolve as seções visíveis, as chaves visíveis, `count`, `total` e as contagens por categoria (com a busca aplicada e sem a categoria escolhida, para as fichas não zerarem). Busca por **nome, descrição e nome da categoria**, normalizada em NFD (sem acento, sem maiúscula), singular/plural simples ("doces"/"doce", "minis"/"mini"), em **todas as palavras** (AND), a partir de **1 caractere**. Palavras vazias são ignoradas (`empada(s)`, `de`, `da`, `do`, `das`, `dos`, `com`, `e`, `sabor(es)`, `a`, `o`): "empada de frango" busca só "frango". Se nenhum sabor tiver todas as palavras e a busca tiver 2+, mostra os que casam com alguma (`partial`) com o aviso "Mostrando sabores que combinam com parte da busca". Categoria desconhecida vale como "Todos". Config sem produtos devolve zeros.
- **Progressive enhancement:** o HTML do servidor e do export traz **todos** os sabores, sem `hidden` e sem destaque; a barra nasce oculta (`data-ready="false"`, e some com `scripting: none`). Depois da hidratação o cliente só **esconde/mostra** (`hidden`) itens, categorias (inclusive o CTA "Encomendar estes sabores") e a seção "Do tamanho da fome" (ela some enquanto há busca ou categoria, volta ao limpar). Fichas de categoria: "Todos (n)" e uma por categoria ativa, `aria-pressed`, alvos de 48 px, quebram em linhas (sem rolagem lateral). Fichas sem resultado na busca ficam esmaecidas e desabilitadas.
- **Estado na URL:** `?q=` (até 80 caracteres) e `?cat=<chave>`, lidos de `window.location.search` e escritos com `history.replaceState` (sem recarregar, sem nova entrada no histórico, sob o `basePath` do export; outros parâmetros como `utm_*` e o hash são preservados). Link compartilhável: abrir `/cardapio?q=fran&cat=especiais` já mostra o filtro depois da hidratação. Voltar/Avançar: como não cria entradas, Voltar sai do cardápio e, ao retornar (ex.: depois de "Pedir"), a URL filtrada é restaurada; `popstate` reaplica o filtro. `?sabor=` do montador não muda.
- **Feedback:** texto "N sabores" (com "em <categoria>" e `para "<busca>"`) visível; o `role="status"` só é atualizado **800 ms depois** da última mudança (a lista muda 200 ms depois da última tecla), sem anunciar a cada tecla. Sem resultado: `Nenhum sabor encontrado para "x"`, "Tente outra palavra ou veja todas as categorias.", botão "Limpar busca" (e "Buscar em todas as categorias" (mantém a busca) quando há categoria e há resultado em outra); o foco volta ao campo. Botão "Apagar busca" no campo, Escape limpa, "Limpar filtros" quando há filtro. Termo achado em `<mark>` com sublinhado de tinta de 3px (fundo claro fixo dentro das etiquetas, para aparecer em qualquer cor de recheio). Fichas com 0 resultado ficam `aria-disabled`, sem sombra e sem efeito ao clicar; "Todos (0)" e a ficha marcada e zerada ficam neutras, mas mantêm visto e contorno. "Limpar filtros" só aparece com resultado (o espaço é reservado, sem deslocar a lista) e, no estado vazio, ficam "Limpar busca" e "Ver todas as categorias". Celular < 600 px: fichas em grade de 2 colunas, "Todos" na linha inteira. O rodapé encosta no fim da janela em páginas curtas (`.site` em coluna com `min-height: 100dvh`). Barra **não** é sticky; no celular (< 768 px) o primeiro foco no campo rola a barra ao topo uma vez (suave; `auto` com movimento reduzido), as fichas ficam em grade de 2 colunas e, com filtro, o cabeçalho grande da categoria some para o primeiro resultado aparecer acima do teclado. A bandeja dos Mini tem listras mais suaves (texto >= 4,5:1 no pior pixel) e o recorte do forno não captura cliques (marca e navegação 100% clicáveis). Transições só com `prefers-reduced-motion: no-preference`.
- **Sem JavaScript:** o HTML do export tem todos os sabores **visíveis** (não há `loading.tsx`; com ele o conteúdo ficava em `<div hidden>` de Suspense até o script rodar, inclusive no export). `check:static` falha se alguma página tiver `hidden id="S:n"` ou `template id="B:n"`.
- **Testes:** `tests/menu-filter.test.tsx` (filtro, normalização, contagem, URL, destaque, HTML do servidor), `e2e/cardapio-busca.spec.ts` (desktop 1440, mobile 390 e 360 com fonte 130%), rotas/estados novos em `mobile-ux.spec.ts` e `mobile-fontes.spec.ts`, e `check:static` (HTML do export completo e filtro sob o basePath).

## SEO, compartilhamento, robots e sitemap (F1-05)
Campos de `seo` (todos opcionais com default, `schemaVersion` segue 1):

| Campo | Default | Uso |
|---|---|---|
| `seo.title` / `seo.description` | obrigatórios | título e descrição da home |
| `seo.pages.{cardapio,encomendar,contato}` | `null` | título/descrição próprios; sem eles saem do nome da marca ("Cardápio · {marca}" etc.) |
| `seo.canonicalUrl` | `null` | URL https absoluta do site (pode ter subcaminho, ex. `https://x.github.io/lena`); base do canonical, do sitemap, do `metadataBase` e das imagens. Obrigatória para publicar. O schema recusa query, hash, usuário/senha e `//` no caminho e normaliza para origem (host em minúsculas) + caminho sem barra final |
| `seo.shareImageUrl` | `null` | imagem de compartilhamento (Open Graph/Twitter), arquivo interno `/...`; sem ela usa `theme.logoUrl`. Em produção precisa ser interna |
| `seo.shareImageAlt` | `null` | texto alternativo da imagem; padrão: `identity.displayName` |
| `seo.shareImageWidth` / `seo.shareImageHeight` | `null` | dimensões da imagem de compartilhamento (recomendado 1200x630); viram `og:image:width/height`. O `og:image:type` sai da extensão |

Regras (`src/site-config/seo.ts`):
- **Demo ou não publicável** (`isDemo` ou `publishable=false`): `robots` = `noindex, nofollow` em todas as páginas, sem canonical, sem `og:url`, sem imagem, título com `[Demonstração]`, `twitter:card=summary`, `robots.txt` = `Disallow: /` sem linha `Sitemap`, `sitemap.xml` = `urlset` vazio (coerente com o robots), sem JSON-LD.
- **Indexável**: `index, follow`; canonical **absoluto** `canonicalUrl` + rota; Open Graph (`title`, `description`, `url`, `site_name`=nome de exibição, `locale=pt_BR`, `type=website`, `image` + `image:alt`) e Twitter (`summary_large_image` com imagem, `summary` sem). Um idioma, então sem hreflang.
- **Barra final**: o canonical segue a URL realmente servida. No export estático (`trailingSlash`) toda rota termina em `/` (`/cardapio/`); no servidor Node a rota não tem barra final. A home é sempre `base/`.
- **robots.txt / sitemap.xml**: gerados pelo app (`src/app/robots.ts` e `sitemap.ts`, `force-static`), também no export (`out/robots.txt`, `out/sitemap.xml`). Indexável: `Allow: /` + `Sitemap: <base>/sitemap.xml`; sitemap só com `/`, `/cardapio`, `/encomendar`, `/contato` e **sem `lastmod`** (um valor novo a cada build não informaria nada). Em hospedagem em subcaminho (ex. GitHub Pages) o `robots.txt` só vale na raiz do domínio; as previews são noindex de qualquer forma.
- **JSON-LD** `FoodEstablishment` só na home e só quando indexável, apenas com campos presentes: `name`, `url`, `description`, `logo`, `image`, `telephone` (`+` + `contact.whatsappE164`), `sameAs` (`contact.instagramUrl` https), e nada mais. `address` **não** entra: `contact.publicAddress` é texto livre e `PostalAddress` pede rua, cidade, UF e CEP; ele só será emitido quando o config tiver esses campos estruturados. Nunca preço, avaliação, estoque ou horário (o horário é texto livre). A serialização escapa `<`, `>`, `&` e U+2028/2029, então `</script>` nunca fecha a tag.
- 404 e erro: `noindex`, com uma única meta `robots`, sem canonical, sem `og:url` nem `og:image`. O `layout.tsx` emite só o global (`metadataBase`, ícone e, em demo, `noindex`); canonical, Open Graph e `index, follow` ficam no `generateMetadata` de cada página.
- `twitter:card=summary_large_image` só quando `seo.shareImageUrl` existe; a logo quadrada serve de `og:image` mas o card fica `summary`.
- `publishErrors` (produção) exige `canonicalUrl`, `shareImageUrl` interno e em JPG ou PNG (`.webp`/`.svg` são recusados), título <= 60 e descrição <= 160 caracteres, sem placeholders `[...]` em título, descrição e alt, e títulos distintos nas 4 páginas. Em preview os mesmos avisos saem no log de build (`[seo] ...`). Demo/placeholders continuam bloqueando produção.

## Variantes, fotos e ficha pública (docs/37)
Campos opcionais com default; `schemaVersion` continua 1 e produto sem `variants` se comporta como antes (uma variante implícita).

- `products[].variants[]`: `key` (único no produto), `label`, `descriptor`, `weightLabel`/`measureLabel` (texto livre), `priceCents|null`, `examplePriceCents|null` (só demo), `unitLabel`, `saleMode` (`unit`|`box`|`whole`), `boxOnly`, `minQuantity|null`, `minExclusive` ("acima de N"), `minAdvisory` (limite só avisa), `restrictionLabel` (texto da cliente), `boxShortcuts`, `quantityStep|null`, `boxSizes[]`, `status` (DRAFT|PUBLISHED|ARCHIVED), `availability` (available|unavailable), `note`.
- `products[].flavor`, `products[].orderName` (nome na mensagem do pedido), `products[].pendingFlavor` (vaga de sabor a confirmar: aparece discreta, não entra no pedido, bloqueia publicação).
- `products[].images[]`: `url` interna (`/...`), `alt` obrigatório, `represents` (`this`|`variant-mini`|`variant-grande`|`illustrative`), `caption`. `imageUrl` legado continua aceito.
- `products[].publicSpec`: `composition`, `allergens`, `shelfLife`, `notes`; só o autorizado pela cliente. Nunca custos ou receitas.
- `categories[].illustration` (`empada`|`torta`|`quiche`|`neutra`, padrão `empada`).
- `sections.menu.showExamplePrices` (padrão `false`): mostra `examplePriceCents` sempre rotulado "(valor de exemplo)"; nunca entra na mensagem do WhatsApp.

Validação de integridade (`validateSiteConfig`): chave de variante única; `priceCents` nulo no produto com variantes; `minQuantity` múltiplo de `quantityStep` e não menor que a menor caixa fixa; `boxSizes` sem repetição; `boxOnly` exige `saleMode: box`. Não há regra por categoria.

Publicação (`publishErrors`): bloqueia variante PUBLISHED sem preço, `boxOnly` sem regra (mínimo, passo ou caixas), `examplePriceCents`, `pendingFlavor` publicado, produto sem variante PUBLISHED, imagem remota, `alt` vazio. Foto deixou de ser obrigatória por produto (nem todo item tem foto; o catálogo usa a ilustração de reserva).

Pedido: chave de linha = chave do produto (variante implícita) ou `produto~variante`; estado na aba (`sessionStorage`) em `v:2`, formato antigo descartado.



## Paleta creme, marrom e verde-oliva (F1-10, aprovada pelo proprietário em 20/11/2026)
Só valores: nenhum campo do contrato mudou, exceto o opcional `theme.colors.sand` (default `null`, configs antigas seguem válidas). Papéis de cada cor no tema `caixa-carimbo`:

| Token | Valor | Uso | Par de texto | Contraste |
|---|---|---|---|---|
| `background` | `#F4EBD9` | página | `text` `#2E1B0E` | 13,9 |
| `paper` | `#FBF6EA` | cartões, talões | `primary` `#2E1B0E` | 15,2 |
| `sand` | `#E6D5B4` | faixas, bandejas, bordas suaves | `primary` `#2E1B0E` | 11,4 |
| `primary` / `text` | `#2E1B0E` | texto e traços | sobre `background` | 13,9 |
| `accent` | `#652D08` | títulos de ênfase, carimbo, número dos passos | sobre `background` / `paper` / `sand` | 9,2 / 10,1 / 7,5 |
| `secondary` | `#4F5D2F` | botões, passos do contador, faixa de demonstração | `paper` `#FBF6EA` | 6,6 |
| `surfaceDark` | `#3A2413` | cabeçalho, cardápio, contato, rodapé, barra do pedido | `paper` `#FBF6EA` | 13,5 |
| `highlight` | `#D9A441` | seleção, foco, botão principal do pedido, números no fundo escuro | texto `primary` / sobre `surfaceDark` | 7,3 / 6,5 |
| `fillings[]` | `#8A9A4F` `#D9A441` `#8B5E34` `#5F6B35` | marcas das ilustrações e etiquetas | `primary` ou `paper` (o melhor) | 5,3 / 7,3 / 5,2 / 5,4 |

Regras: o oliva não é usado como texto sobre o marrom escuro (2,0:1); lá o destaque é o mel. O selo da cliente (`logoUrl`, marrom sobre transparente) não é alterado; no cabeçalho escuro ele fica sobre um disco de `paper` com aro de `sand`. O demo também ajusta as cores de sabor dos produtos (`products[].fillingColor`) para tons da paleta que passam na validação de contraste.

## Segundo tenant e família "glow" (Nicoleli Glow, nov/2026)

O segundo cliente (loja de maquiagem, `clients/nicoleli-glow/site-config.example.json`) usa as mesmas rotas, o mesmo montador e os mesmos componentes das empadas, só com configuração e tokens próprios. Campos novos, todos opcionais e com padrão que reproduz as empadas (`schemaVersion` segue 1):

- `theme.family: "glow"`: raiz `.site.cc.glow`; estilos em `src/components/caixa-carimbo/glow.css` (escopo `.cc.glow`), arte em `glow-art.tsx` (saquinho de pincéis, kit, folha de lótus, filete com coração). Na home, `hero.tray.cells` vira leque de saquinhos (cores de `theme.colors.fillings`) e `hero.ribbon` vira a pílula de preço; `hero.stamp` e `order.caption` não se aplicam.
- `categories[].layout: "saquinhos"` e `categories[].illustration: "saquinho" | "kit"`: cartão "saquinho" com arte, versões e preço em pílula.
- `products[].variants[].swatch` (`#RRGGBB`, opcional): bolinha de cor ao lado do nome da variante (decorativa; o nome da cor sempre aparece em texto).
- `labels`: `itemSingular`/`itemPlural` (padrão "sabor"/"sabores"), `searchLabel`, `searchPlaceholder`, `categoryCta`, `orderTag`/`whatsappTag`/`homeTag` (selos dos botões, `null` = sem selo), `notFoundTitle`, `illustrationNote` (nota discreta nos itens sem foto real).
- `order.scheduling: "required" | "none"` (padrão `required`): `none` remove "Para quando" (data e horário) do montador, da validação e da mensagem.

Regras: contraste AA continua exigido (cada cor de `fillings` precisa passar com a tinta ou o papel; teste `tests/nicoleli-glow.test.tsx`). O tenant roda por `npm run build:nicoleli -w apps/storefront` / `start:nicoleli` (`scripts/tenant.mjs`: `SITE_CONFIG_PATH` + `NEXT_DIST_DIR=.next-nicoleli`, porta 3107 no E2E). Continua `isDemo: true` e `publishable: false`: `CATALOG_ENV=production` falha por `publishErrors`.
- `products[].images[]` ganhou `sources` (`[{ url, width }]`, vira `srcset`) e `width`/`height` do arquivo principal. Tudo opcional. Fotos continuam sendo arquivos internos; a foto que falha ao carregar cai na ilustração da categoria. No cartão "saquinho" a primeira foto substitui a ilustração e as demais viram miniaturas.
- Revisão independente (dez/2026): `labels` também cobre `menuNoun`, `menuEmpty`, `searchAria`, `builderLink`, `builderAria`, `contactFromLabel`, `contactHoursLabel`, `contactDeliveryLabel`, `contactOrderLabel`, `fulfillmentLabel` (minúsculas: "retirada ou entrega" / "como receber") e `categoryAside` (texto curto sob o título de cada categoria). `hero.image` (mesmo formato de `products[].images[]`) mostra uma foto real em moldura na home da família glow. `order.messageTemplate` do tenant usa o mesmo verbo do exemplo (`order.messageLines`).
- Isolamento do export estático: `apps/storefront/scripts/tenant-assets.mjs` lista os arquivos de `public/` de cada tenant (`brand/` das empadas, `fotos/nicoleli/`). `build-static.mjs` (variável `STATIC_TENANT`, padrão empadas) deixa de fora os dos outros tenants, e `check-static-export.mjs` (`CHECK_TENANT=empadas|nicoleli`, `STATIC_OUT_DIR`) falha se encontrar arquivo ou menção de outro cliente. `next start`/`dev` ainda servem todo o `public/`; o artefato publicado é o export.
## Destaque sazonal (`sections.seasonal`, F1-13)
Campo **opcional e retrocompatível** (`schemaVersion` segue 1; ausente ou `null` = nada muda, inclusive nas fixtures de teste). Liga um carimbo/etiqueta com o rótulo do cliente na home, no cardápio e em `/encomendar`. Vale para a família `caixa-carimbo`; a `generic` ignora o campo (débito).

| Campo | Default | Uso |
|---|---|---|
| `enabled` | `true` | liga/desliga sem apagar os textos (`false` = como se o campo não existisse) |
| `label` | obrigatório, até 40 | rótulo do carimbo (ex.: "Cardápio de fim de ano") |
| `subtitle` | `null` | frase curta sob o carimbo na home |
| `ctaLabel` / `ctaHref` | "Ver o cardápio" / `/cardapio` | botão do destaque na home; `ctaHref` só interno (`/...`) |
| `navBadge` | `null` | etiqueta pequena (até 24) no item do menu cujo `href` é o `ctaHref`; o rótulo do link não muda |
| `builderNote` | `null` | linha curta no topo de `/encomendar`, junto do carimbo |

Regras: o carimbo do `/cardapio` não aparece se o título da página (`sections.menu.heading`) já contém o `label`, para não repetir a frase; o contato não tem destaque; placeholders `[...]` nos textos continuam bloqueando produção; nenhum texto do cliente mora no componente. Título e descrição da home e do cardápio vêm de `seo.title`, `seo.description` e `seo.pages.cardapio`. Testes: `tests/seasonal.test.tsx` e `e2e/destaque-fim-de-ano.spec.ts` (inclui o tenant sem o campo).

## Produção: `SITE_DOMAIN` (F1-12)
Em `CATALOG_ENV=production` o domínio público vem da variável de ambiente `SITE_DOMAIN` (`https://dominio`, minúsculas, sem barra final, sem caminho nem porta) e **substitui** `seo.canonicalUrl` antes da validação de publicação; sem ela, ou com formato inválido, o build falha com mensagem em português. Em preview a variável é ignorada. O config de produção da Lena é gerado de `site-config.example.json` + `site-config.production.overrides.json` (`npm run gen:production-config`) e deixa `canonicalUrl` nulo. Ver `docs/38`.
