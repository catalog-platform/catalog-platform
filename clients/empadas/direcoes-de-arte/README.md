# F0-07 — Duas direções de arte para o primeiro site (empadas)

> **Status: PROPOSTA, não aprovada.** Nome, logo, cores finais, fotos, preços, WhatsApp e história continuam **PENDENTES** (`docs/17-briefing-empadas.md`). Os protótipos usam rótulos `[... — PENDENTE]`, preços `R$ —` e blocos "foto real a enviar". Nada aqui é conteúdo do cliente. A escolha final é do proprietário/cliente, não do Art Director nem do agente.

Protótipos estáticos (HTML+CSS inline, sem CDN e sem JS externo, fontes do sistema com fallback; único JS: 1 linha inline na A que fecha o menu mobile):
- `direcao-a/index.html` — "Massa aberta" (editorial fotográfico)
- `direcao-b/index.html` — "Lousa de balcão" (vitrine / cardápio tipográfico)
- `screenshots/direcao-{a,b}-{390,1440}.png` — capturas reais (Chromium/Playwright, página inteira, movimento reduzido; o botão flutuante mobile é ocultado só nas capturas de página inteira para não aparecer no meio da página)

## Três atributos de partida e diferenciação
O briefing ainda não traz atributos verificados da marca. Usamos hipóteses a **confirmar com o casal**: (1) produto de comer com a mão, em porções individuais; (2) pedido combinado por conversa (`orderMethod = WHATSAPP_CONTACT_ONLY`); (3) preço e sabor como informação central de decisão. Diferenciação comercial verificável: nenhuma ainda (pendente). Nenhuma alegação de "artesanal", "caseiro" ou "tradicional" foi usada.

## Direção A — "Massa aberta" (editorial fotográfico)
**Conceito:** a foto manda. O visitante vê primeiro o recheio e depois decide. Página lida como revista: cada categoria é uma "dupla de páginas" com foto grande alternando lado e lista curta de itens.
- **Hero:** mobile = foto 4:5 sangrando, texto abaixo; desktop = foto ocupando a metade direita (mín. 720 px de altura), bloco de texto sobreposto à esquerda em grade de 12 colunas.
- **Tipografia:** serifa humanista de sistema (Iowan Old Style / Palatino / Georgia), títulos em itálico, corpo serifado 18–19 px, rótulos em sans do sistema em caixa-alta espaçada.
- **Paleta:** creme de forno, marrom-escuro (tinta e faixa "Como pedir"), terracota como única cor de ação.
- **Foto:** crop editorial 4:5 e 3:2, close do recheio, luz lateral. Legenda em tarja creme sobre a foto.
- **Texto:** frases inteiras, ritmo calmo, verbo claro ("Escolha o recheio. A gente confirma pelo WhatsApp.").
- **Como pedir:** faixa escura, numerais serifados em itálico (vertical no mobile, 3 colunas no desktop).
- **Mobile:** menu em `<details>` que fecha ao escolher um link (JS inline mínimo), botão WhatsApp fixo largo, rodapé com respiro para não ser coberto.
- **Por que não poderia ser outra marca (6 frases):** o hero só funciona com uma fotografia real de empada aberta; o itálico serifado e o terracota fazem a página parecer um caderno de receitas, não um catálogo; o cardápio é lido como capítulos com foto, o que só faz sentido com poucas categorias; o texto fala em primeira pessoa do plural, voz de quem atende; a faixa de forno escuro fecha a página como a boca de um forno; trocar de produto (um serviço) quebraria a premissa de foto grande por categoria.

## Direção B — "Lousa de balcão" (vitrine / cardápio tipográfico)
**Conceito:** o cardápio é o protagonista, como a lousa de um balcão. Lista escaneável com preço alinhado, índice sempre à mão, foto pequena como "selo" de cada item. Funciona mesmo com poucas fotos boas.
- **Hero:** só tipografia, título condensado enorme (até 150 px no desktop); à direita (desktop) um índice numerado de categorias em bloco mostarda. No mobile o índice vira chips roláveis fixos no topo.
- **Tipografia:** sans condensada em caixa-alta (Bahnschrift / Arial Narrow / Roboto Condensed), corpo Segoe UI/system-ui, preços e rótulos em monoespaçada.
- **Paleta:** papel frio `#F1EFE4`, verde-tinta escuro, mostarda de balcão, vermelho-tomate para destaque pontual.
- **Foto:** miniaturas quadradas 56/72 px por item e 1–2 fotos de apoio; não depende de foto grande.
- **Texto:** curto, direto, "do jeito que se fala no balcão" ("Pedir é assim: Escolha / Mande um zap / Combine").
- **Cardápio:** linhas com nome + pontilhado + preço; desktop em 2 colunas com índice lateral fixo (`position:sticky`); mobile em 1 coluna.
- **Como pedir:** faixa verde-escura com três números gigantes.
- **Mobile:** chips de categorias fixos, botão "Pedir no zap" flutuante no canto (não cobre o conteúdo; rodapé com respiro).
- **Por que não poderia ser outra marca (6 frases):** o formato lousa-de-preços só existe em comida de balcão; o título condensado e o pontilhado de preço trazem a leitura de cardápio impresso; o índice mostarda no hero vira navegação e decoração ao mesmo tempo; a página funciona sem fotografia grande, o que combina com um negócio que ainda não tem acervo; a voz curta e coloquial é incompatível com tom institucional; a paleta verde+mostarda foge do marrom óbvio de padaria.

## Tokens e contraste (razão calculada, WCAG 2.x)
Calculado com luminância relativa sRGB (script do próprio agente). AA exige 4,5:1 para texto normal e 3:1 para texto grande/UI.

### Direção A
| Token | Valor | Uso | Par | Razão |
|---|---|---|---|---|
| `bg` | `#FBF3E8` | fundo | — | — |
| `ink` | `#2B1D16` | texto | sobre `bg` | 14,80:1 |
| `muted` | `#6B5648` | texto secundário | sobre `bg` | 6,26:1 |
| `accent` | `#9A3F22` | links, kickers, rótulos | sobre `bg` | 6,14:1 |
| `on-accent` | `#FFFFFF` | texto de botão | sobre `accent` | 6,76:1 |
| `forno` | `#2B1D16` | faixa "Como pedir" | `bg` sobre `forno` | 14,80:1 |
| `sand` | `#E9C9A0` | texto/numerais na faixa escura | sobre `forno` | 10,33:1 |
| `ph` | `#E9D3B8` | bloco de foto (rótulo) | `ink` / `muted` / `accent` | 11,22 / 4,75 / 4,66:1 |
| `focus` (escuro) | `#F2B880` | anel de foco em fundo escuro | sobre `forno` | 9,26:1 |

Foco padrão: `outline 3px accent` com offset 3 px (6,14:1 sobre `bg`).
Tipografia: serifa 18 px (mobile) / 19 px (desktop); H1 40 → 76 px; H2 32 → 52 px; rótulos 12–15 px sans.
Espaçamento: gutter 20 → 48 px; seções 48 → 104 px; largura máx. 1280 px; grade 12 colunas com 24 px de vão (desktop).
Raios: 0 (cantos retos, decisão editorial).

### Direção B
| Token | Valor | Uso | Par | Razão |
|---|---|---|---|---|
| `bg` | `#F1EFE4` | fundo | — | — |
| `ink` | `#14281E` | texto, bordas | sobre `bg` | 13,47:1 |
| `muted` | `#4A5A50` | texto secundário | sobre `bg` | 6,35:1 |
| `tomato` | `#B3261A` | destaque, rótulos, foco | sobre `bg` | 5,67:1 |
| `mustard` | `#E3A82B` | faixa topo, índice, CTA no escuro | `ink` sobre `mustard` | 7,32:1 |
| faixa escura | `#14281E` | "Pedir é assim" | `bg` sobre `ink` / `mustard` sobre `ink` | 13,47 / 7,32:1 |
| `ph` | `#D9D6C0` | bloco de foto (rótulo) | `ink` / `muted` | 10,60 / 4,99:1 |

Foco: `outline 3px tomato` (5,67:1) e `mustard` em fundos escuros (7,32:1); sobre a faixa mostarda, `ink`.
Tipografia: condensada 800 em caixa-alta; H1 46–68 px (mobile, `clamp`) → 150 px (desktop); H2 34–44 → 64 px; corpo 16 → 17 px; mono 11–16 px.
Espaçamento: gutter 16 → 56 px; seções 36 → 80 px; largura máx. 1440 px; colunas 7fr/5fr no hero, 260 px + 1fr no cardápio.
Raios: 0; bordas de 2–4 px em tinta como estrutura.

Ambas: `prefers-reduced-motion: reduce` desliga transições e rolagem suave; alvos de toque ≥ 44 px; link "Pular para o cardápio".

## Mapeamento para o `SiteConfig` (docs/25)
| Campo | Direção A | Direção B |
|---|---|---|
| `theme.colors.primary` | `#9A3F22` | `#14281E` |
| `theme.colors.secondary` | `#E9C9A0` | `#E3A82B` |
| `theme.colors.background` | `#FBF3E8` | `#F1EFE4` |
| `theme.colors.text` | `#2B1D16` | `#14281E` |
| `theme.fontHeading` / `fontBody` | serifa do sistema / serifa do sistema (rótulos sans) | condensada do sistema / system-ui |
| `identity.displayName`, `tagline` | cabeçalho em itálico + hero | wordmark gigante |
| `theme.heroImageUrl` | **obrigatória** (foto é o hero) | opcional (selo pequeno) |
| `theme.logoUrl` | lockup pequeno no header | wordmark tipográfico; logo opcional |
| `navigation` | 3 links (menu `<details>` no mobile) | chips (mobile) + índice (desktop) |
| `categories[]` (nome, ordem) | cada categoria vira "dupla de páginas" | cada categoria vira bloco numerado e item do índice |
| `products[].imageUrl` | não usada por item (foto por categoria) | miniatura por item (opcional) |
| `products[].priceCents`, `unitLabel` | preço à direita da linha | preço em mono, pontilhado |
| `contact.*` | seção Contato + "Como pedir" | tabela de contato + "Pedir é assim" |
| `seo.*` | igual | igual |

Campos **novos** que o contrato atual não tem: `theme.fontFamilyId`/família visual, `theme.radius`, `layout.variant` (`editorial` / `vitrine`), `layout.heroVariant`, foto por categoria (`categories[].imageUrl`), `layout.showItemThumbs`. Eles dependem da decisão de abrir variantes no contrato (docs/28: "tokens + família visual + módulos"). Não alteramos o schema nesta tarefa.

## O que exigiria de componentes novos na plataforma
Hoje existem `Hero`, `CategoryNav`, `ProductGrid`, `ProductCard` etc. (docs/08). Nenhuma das duas direções é um skin dos mesmos componentes.
- **A:** `Hero` variante `split-bleed` (foto à direita sobreposta por bloco de texto); `CategorySpread` (foto de categoria + lista, com alternância de lado); `ProductRow` (linha de lista no lugar de card); `StepsBand` (numerais grandes); menu `<details>` ou drawer acessível; foto por categoria no modelo de dados.
- **B:** `Hero` variante `type-only` com `IndexPanel`; `CategoryChips` rolável fixo; `PriceList`/`PriceRow` com pontilhado; `StickyIndex` lateral; `StepsBand` (variante de números gigantes); tema de fonte condensada.
- **Comum:** variante de layout no `SiteConfig`, botão WhatsApp fixo seguro, bloco de foto com rótulo de pendência no modo preview, testes visuais 390/1440 por variante.

## Riscos
| Risco | A | B |
|---|---|---|
| Depende de fotografia de boa qualidade | **Alto**: sem fotos reais boas o hero e as "páginas" quebram | Baixo: funciona com poucas fotos pequenas |
| Muitos itens no cardápio | Médio: a página alonga (várias "duplas") | Baixo: lista densa e escaneável |
| Poucos itens | Baixo | Médio: lista pode parecer vazia |
| Fonte do sistema difere por dispositivo (Iowan/Palatino/Georgia; Bahnschrift/Arial Narrow) | Médio | **Médio-alto**: condensada cai em fonte mais larga e quebra o título gigante em telas pequenas |
| Tom pode destoar do casal | Pode soar "sofisticado" demais | Pode soar "popular/atacado" demais |
| Esforço de plataforma | Maior (novo componente de categoria com foto) | Médio (lista e índice) |
| Acessibilidade | Menu `<details>` agora fecha ao escolher link (JS inline mínimo, testado); falta validar teclado/foco e leitor de tela | Chips rolam horizontalmente: validar teclado e leitores de tela |
| Texto não verificado | Placeholders ocupam o hero; texto final pode mudar a quebra de linha | Idem, e o H1 gigante é sensível ao comprimento |

## Quadro comparativo
| Critério | Direção A — Massa aberta | Direção B — Lousa de balcão |
|---|---|---|
| Estrutura | foto-primeiro, assimétrica, 12 colunas | texto-primeiro, 2 colunas + índice lateral |
| Hero | foto grande + bloco de texto | título condensado + índice mostarda |
| Cardápio | "duplas de páginas" por categoria | lista de preços com pontilhado |
| Tipografia | serifa itálica | condensada caixa-alta + mono |
| Paleta | creme, marrom, terracota | papel, verde-tinta, mostarda, tomate |
| Tom de texto | frases inteiras, calmo | curto, coloquial, de balcão |
| Mobile | foto cheia, menu `<details>`, CTA largo fixo | chips fixos, lista compacta, CTA flutuante |
| Desktop | composição de revista | painel de preços em colunas |
| Dependência de foto | alta | baixa |
| Esforço de plataforma | maior | médio |
| Melhor se o casal... | tem boas fotos e quer vender desejo | tem cardápio extenso/mutável e quer clareza de preço |
| Gate de visual QA (docs/28) | **não avaliado ainda** (cabe ao QA visual independente) | **não avaliado ainda** |

Possível **mistura** (a decidir pelo cliente): estrutura/lista de B com foto de hero e tipografia de A.

## Verificações feitas
- Chromium via Playwright, sem overflow horizontal e sem mensagens de console/falhas de rede nas duas páginas em 360, 390, 768, 959, 960, 999, 1000, 1024, 1099, 1100, 1440 e 1920 px.
- **Histórico:** a primeira rodada testou só 390 e 1440. Na revisão independente, 1024 px revelou overflow horizontal na B (scrollWidth 1061), causado por H1 fixo em 150 px na grade 7fr/5fr. Corrigido com `clamp(80px,11vw,150px)`, `min-width:0` nos filhos da grade e `overflow-wrap`; todos os breakpoints acima foram retestados.
- Menu da A: testado em 390 px que o `<details>` abre e fecha ao clicar em um link.
- Contraste calculado por script (tabelas acima). Par adicional: **tomato `#B3261A` sobre mostarda `#E3A82B` = 3,09:1** — abaixo de 4,5:1, aceito só para UI/foco (mínimo 3:1), **nunca para texto**; nos protótipos o texto sobre mostarda usa tinta `#14281E` (7,32:1).
- Textos que prometiam recurso inexistente (mensagem pré-preenchida no WhatsApp) foram reescritos no condicional ("no site final, ... abrirá").
- `scroll-padding-bottom` nas duas para o botão flutuante mobile não cobrir o elemento focado/ancorado.
- **Não verificado:** teclado real e leitor de tela, Safari/Firefox, fontes em macOS/Android (fallbacks), contraste medido sobre as hachuras do placeholder, nota de QA visual independente.

## Aprovação
A escolha é **do proprietário/cliente**. Nenhum agente pode preencher esta seção em nome dele.

- [ ] Direção escolhida: A / B / mistura (descrever: ________________)
- [ ] Aprovado por: ________ em ____
- [ ] Ajustes pedidos: ________________
- [ ] Marca, logo, fotos, textos e preços reais continuam sujeitos a `CONTENT-APPROVAL.md`

Depois da aprovação, registrar a decisão em `clients/empadas/ART-DIRECTION.md` (skill `brand-art-direction`).
