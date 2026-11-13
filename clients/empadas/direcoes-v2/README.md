# Direções de arte v2 — Empadas (demonstração)

> **Status após crítica visual independente (A 11/16, B 7/16) e confirmação do proprietário:** a **Direção A é a candidata**. O proprietário **confirmou no chat (13/11/2026) que as empadas são de forminha (redondas, forminha canelada)**; a meia-lua da B estava errada e **foi refeita** como empada de forminha em corte lateral (o antigo aviso de bloqueio foi removido). Nenhuma das duas está aprovada; a escolha é do proprietário e ainda não há fotografia real.

Substitui a v1 (reprovada por "cara de IA": caixas bege com X, texto de placeholder, serifa itálica com palavra colorida sobre creme). Nenhum dado comercial real existe: marca, telefone, preços, sabores, formatos e textos são **EXEMPLOS a validar** e estão rotulados na própria página. Marca pendente aparece como `[NOME DA MARCA — PENDENTE]`.

- Pesquisa: [`PESQUISA.md`](./PESQUISA.md)
- Direção A — **Caixa e carimbo**: [`direcao-a/index.html`](./direcao-a/index.html)
- Direção B — **Corte e placa de balcão**: [`direcao-b/index.html`](./direcao-b/index.html)
- Screenshots 390 e 1440 (topo e página inteira): [`screenshots/`](./screenshots/)
- Cada HTML é autocontido (CSS inline, SVG desenhado em código, zero JS). Única dependência externa: fonte via Google Fonts `<link>` (ver "Pendências técnicas").

Para abrir: qualquer servidor estático na pasta, ou abrir o arquivo no navegador (com internet, para carregar as fontes).

## Matéria gráfica extraída do produto

| Do produto | Vira, no design |
|---|---|
| Formato redondo na forminha canelada | símbolo SVG da empada vista de cima (forminha de alumínio, tampa, corda de repulgue, marca do sabor no topo) — direção A |
| Forminha canelada cônica, tampa com corda de repulgue, recheio | símbolo SVG em **corte lateral** (metade por fora, metade cortada: forminha, massa, recheio, tampa com furinho e brilho de gema, vapor) — direção B; a borda canelada (pregas) da forminha vira o **divisor entre seções** |
| Massa dourada, brilho de pincel, esfarelada | cor-âncora e traço de brilho; grão leve de papel |
| Recheio (palmito, camarão, queijo, carne/azeitona) | paleta: cada cor é um recheio; vira marca de sabor no topo (A) e faixa de seção (B) |
| Caixa de encomenda, dúzia e cento | A: caixa aberta, fita, carimbo de fornada, etiqueta de caixa, comanda e remetente. B: o "100" gigante e os degraus "do zap à caixa" |
| Gesto de pegar com a mão | A: a casa vazia tracejada ("a que já foi"). B: a mordida |
| WhatsApp como único canal | mensagem pré-montada visível (A) e citação no passo 2 (B) |

## O que substitui a foto (por direção)
- **A:** a própria caixa aberta com 11 empadas e 1 casa vazia, desenhada em código, mais fita e carimbo. É a composição do hero, não um espaço reservado.
- **B:** a empada em corte, em escala de cartaz, com chamadas TAMPA / RECHEIO / MASSA / FORMINHA.
- Nos dois: uma legenda discreta de uma linha ("a foto real entra depois, quando houver autorização"). Nunca caixa bege com X nem bloco "foto a enviar". Ilustração não é apresentada como produto real.

---

## Direção A — Caixa e carimbo

**Atributos (a validar com o proprietário):** feito para encomenda; artesanal de balcão; direto (sem frescura).
**Diferenciação comercial:** vende por caixa (meia dúzia, dúzia, cento), 100% por WhatsApp.
**Tipografia:** Big Shoulders Display 900 (letra de caixa estampada) + Courier Prime (talão/comanda). Sem serifa itálica.
**Paleta (tokens):** papel pardo `#C99B63`, tinta `#1C1511`, forno `#2A1D15`, brasa `#E8842B` (só em grande escala), carimbo `#9C2A14`, massa `#D99A33`, recheios palmito `#7C8A3C` / camarão `#D9593C` / queijo `#F1B52E` / azeitona `#4A4424`, papel manteiga `#EBD7B0`.
**Hero:** "tampa de caixa" — título em stencil à esquerda; a bandeja 4×3 inclinada com fita de embalagem **contida na própria caixa** (não sangra para fora da tela). O carimbo de fornada (decorativo, `aria-hidden`, não carrega informação) fica **fora das empadas**, no canto inferior da caixa, e "bate" ao carregar.
**Linguagem gráfica:** stencil de caixa, carimbo com tinta falhada (filtro SVG), papelão ondulado em CSS, talão com furos, etiquetas de caixa, código de barras de etiqueta de remetente, grão de papel.
**Ritmo:** pardo (tampa) → carvão (forno, cardápio) → amarelo (tamanhos) → pardo (comanda) → carvão (remetente). Cada categoria do cardápio tem forma própria: talão com linhas pontilhadas; etiquetas recortadas de larguras diferentes; bandeja de minis; frase corrida para doces.
**Microcopy de exemplo:** "Sai do forno. Entra na caixa.", "Abra com fome", "a que já foi", "Do tamanho da fome". Todas com selo EXEMPLO.

### Ajustes da rodada de crítica (A v2.1)
- Carimbo fora das empadas; fita contida na caixa; bandeja na primeira dobra do mobile; barra fixa removida.
- "Como encomendar": números 1–4 alinhados (o escalonamento parecia erro); coluna da mensagem preenchida.
- "Doces": virou talão curto, torto e com borda serrilhada (forma própria; sem frase corrida).
- Selos EXEMPLO reduzidos de ~15 para 2 (hero e mensagem); o aviso por seção está em frase ("de exemplo") e na faixa de demonstração. Texto de apoio com no mínimo 14 px (rótulos de ilustração e selos são menores, de propósito).
- Botão de WhatsApp é **estado desabilitado visível**: borda tracejada, `aria-disabled`, sem `href`, com o rótulo "ativa quando o número for aprovado". Não promete funcionalidade.
- **Grão:** o overlay `feTurbulence` fixo na página inteira com `mix-blend-mode: multiply` foi removido (força recomposição de toda a viewport a cada rolagem, custo provável em celular fraco; **não medi**, avaliei pelo mecanismo). Agora o grão é só uma imagem de fundo estática no `body`. O filtro SVG do carimbo continua (um único elemento pequeno, animado uma vez).

### Mobile × desktop (A)
- Mobile: título em 2 linhas e a bandeja (4×3, com fita e carimbo) completa já na primeira dobra de 390×844; texto de apoio e botão vêm depois da bandeja. **Removi a barra fixa** que duplicava o CTA do hero. Categorias empilhadas.
- Desktop: hero em duas colunas com bandeja 4×3 inclinada vazando levemente à direita, cabeçalhos de categoria `sticky` à esquerda e itens à direita, rótulo de remetente em 2 colunas, caixas de dúzia/cento em escala maior ao lado do texto, e na coluna da mensagem de WhatsApp uma caixa de meia dúzia montada (preenche o espaço sem inventar conteúdo).

## Direção B — Corte e placa de balcão

**Atributos:** quente (temperatura é o assunto); colorida como a vitrine; de balcão de bairro.
**Diferenciação comercial:** retirada/entrega combinada pelo WhatsApp com a caixa "ainda morna" (a validar); vende por cento para festa.
**Tipografia:** Rammetto One (letreiro pintado: peso, curvas de pincel; sombra dura em coral) + Albert Sans (texto).
**Paleta (tokens):** gema/massa `#F3BE2F`, massa `#D58A25` (+ `#F6C66B`, `#8A4A12`), palmito `#4F5E22`, coral de camarão `#EF7B57`, queijo `#F8D777`, carne `#5A2E1E`, azeitona `#262A12`, tinta `#1F160F`, texto claro `#FFF3D6` (apenas sobre faixas escuras).
**Hero:** título em 4 linhas enormes sobre amarelo; a empada de forminha em corte (metade por fora, metade cortada, com vapor) fica à direita, sem tocar o título, com chamadas anatômicas.
**Linguagem gráfica:** letreiro com sombra dura, empada de forminha em SVG (forminha canelada, tampa com corda de repulgue), borda canelada em zigue-zague (máscara CSS) como divisor, hachura de pregas, numeral gigante "100", numerais em degrau.
**Ritmo:** cada faixa é um recheio e muda de cor, alinhamento e forma: palmito (placa com pontilhado) → coral (peça + lousa em texto corrido) → queijo (minis + "100") → carne (doces, alinhado à direita) → massa (degraus) → azeitona (contato com meia-lua cortada pelo rodapé).
**Microcopy de exemplo:** "Ainda quente quando chega.", "Do zap à caixa", "Chama no WhatsApp". Todas com selo EXEMPLO.

### Mobile × desktop (B)
- Mobile: título em 17vw, empada em corte com chamadas abaixo dos botões, lista de placa quebrando em linhas com pontilhado, especiais em lista vertical, degraus empilhados. Sem barra/pílula fixa (cobria a ilustração).
- Desktop: título ocupa a metade esquerda e a empada de forminha em corte fica à direita, sem tocar o título; tradicionais em duas colunas com título `sticky`; "100" ao lado dos minis; degraus escalonados na diagonal.

---

## Autoauditoria (honesta)

### (a) Por que a tela não poderia ser de outra marca (≤ 6 frases)
**A.** O herói é uma caixa de empadas aberta, com uma casa vazia ("a que já foi") e um carimbo de fornada numerado, o que só faz sentido para quem vende empada por caixa. O cardápio mostra a marca de sabor que vai no topo de cada empada. As quantidades aparecem como pontos: seis, doze e cem, e o cento é grande de propósito. O pedido é uma comanda e a mensagem de WhatsApp já aparece digitada. O contato é uma etiqueta de remetente. Trocando "empada" por outro produto, nada disso se sustenta.

**B.** O herói é uma empada cortada com mordida e chamadas TAMPA / RECHEIO / MASSA / FORMINHA, e a borda canelada da forminha é o divisor entre todas as seções. Cada faixa do cardápio tem a cor do recheio que ela vende. A mensagem "ainda quente" é sobre a temperatura de quem retira, não sobre qualquer padaria. O "100" gigante é a venda por cento. O pedido é uma escada "do zap à caixa". Fora do universo da empada, a borda, a mordida e as faixas de recheio perdem o sentido.

### (b) 3 decisões específicas do produto e 3 clichês evitados

**A — decisões:** (1) marca de sabor no topo de cada empada como código de leitura da caixa; (2) tamanhos de caixa desenhados como contagem de pontos (6, 12, 100); (3) casa vazia na bandeja para o gesto de já ter pegado uma.
**A — clichês evitados:** (1) serifa itálica com palavra colorida sobre creme; (2) caixa-placeholder com X no lugar da foto; (3) três cards iguais ou grade de ícones (cada categoria tem forma própria, sem ícones).

**B — decisões:** (1) corte da empada de forminha (forminha, massa, recheio, tampa) como imagem central; (2) borda canelada da forminha como divisor de seção; (3) cada faixa de cor é um recheio.
**B — clichês evitados:** (1) paleta creme + terracota; (2) hero com texto central e imagem de stock; (3) gradiente decorativo (não há nenhum; cor sempre chapada).

### (c) O que ainda parece genérico (sendo duro)
- **Falta foto real.** Ilustração vetorial limpa tem um "ar de ilustração de banco de vetores" que nenhuma tipografia compensa completamente. O portfólio final precisa de fotografia autêntica; isto é só direção.
- **A:** papel pardo + stencil + máquina de escrever é, hoje, uma combinação muito em voga para "artesanal"; a pegada é própria pela caixa/carimbo, mas o kit tipográfico é reconhecível. Visto de cima, a empada redonda lembra uma torta pequena; só o contexto (forminha, tamanho, marca de sabor) a identifica. O texto em Courier cansa em parágrafos longos (aqui só há trechos curtos). A seção "Do tamanho da fome" é a mais fraca visualmente.
- **B (reavaliação após refazer o símbolo):** o formato agora está certo (forminha canelada, tampa com corda, recheio) e o corte lateral é reconhecível como empada, não como pastel. Ainda assim eu **não** diria que a B deixou de parecer template: Rammetto One + amarelo-gema + sombra dura em coral é um kit de "lanchonete retrô" muito visto; faixas de cor cheia por seção e chamadas anatômicas (TAMPA/RECHEIO/MASSA) são recursos de infográfico comuns; o divisor em zigue-zague é discreto, mas genérico. O que a distingue é o corte da empada e a lógica de cor por recheio, e isso depende de ilustração vetorial limpa, que é frágil sem foto. A forminha em cinza-prata é o elemento menos convincente (parece copo de papel). Minha nota honesta: a B está acima da primeira versão, mas **abaixo da A** em ponto de vista; é a mais próxima de "template bem feito".
- **Limitações reais, as duas:** não há fotografia; a ilustração é vetorial feita em código; os slogans são voz **inventada por mim**, a validar com o proprietário; as fontes vêm do Google Fonts por CDN e devem ser auto-hospedadas em WOFF2 (famílias sob OFL); Safari, Firefox e leitor de tela não foram testados.
- **Os dois:** a voz ("Sai do forno. Entra na caixa.", "Ainda quente quando chega.") é minha e não foi validada; pode soar como slogan. No mobile da B a ilustração aparece logo abaixo dos botões, já na borda da primeira dobra (removi a pílula fixa que a cobria). Não foi testado em Safari/Firefox, nem com leitor de tela real. Nada foi validado com o dono nem com usuário.

### (d) Tokens, mapeamento para SiteConfig (docs/25) e componentes novos

O `SiteConfig` atual (`theme.colors.{primary,secondary,background,text}`, `fontHeading`, `fontBody`, `heroImageUrl`) **não comporta** estas direções. Proposta de extensão (versionar `schemaVersion`):

| Token / campo novo | A | B |
|---|---|---|
| `theme.family` (família visual) | `caixa-carimbo` | `corte-placa` |
| `theme.colors.primary` | `#1C1511` tinta | `#1F160F` tinta |
| `theme.colors.background` | `#C99B63` pardo | `#F3BE2F` gema |
| `theme.colors.accent` | `#9C2A14` carimbo | `#EF7B57` coral |
| `theme.colors.surfaceDark` | `#2A1D15` forno | `#262A12` azeitona |
| `theme.colors.fillings[]` (cor por recheio, também usada como `categories[].color` ou `products[].fillingColor`) | palmito, camarão, queijo, azeitona | palmito, camarão, queijo, carne |
| `fontHeading` / `fontBody` | Big Shoulders Display / Courier Prime | Rammetto One / Albert Sans |
| `theme.hero.variant` | `tampa-bandeja` | `corte-cartaz` |
| `theme.illustration.shape` | `redonda-forminha` (vista de cima) | `redonda-forminha` (corte lateral) |
| `theme.sectionEdge` | `festao-reto` | `forminha-canelada` |
| `categories[].layout` | `talao`, `etiquetas`, `bandeja`, `prosa` | `placa`, `lousa`, `cento`, `duo` |
| `orderSteps[]` (4 passos com texto) e `orderMessageTemplate` | comanda | degraus |
| `contact.*` (já existe) | rótulo de remetente | bloco de telefone grande |
| `sizes[]` (meia dúzia, dúzia, cento; opcional, só se o cliente vender assim) | caixas de pontos | numeral "100" |
| `identity.displayName` | `[NOME DA MARCA — PENDENTE]` no cabeçalho/rodapé | idem |

Regras: placeholders `[...]` e `R$ —` continuam bloqueando build de produção (docs/25); os selos EXEMPLO não existem no componente real.

**Componentes novos (frontend compartilhado):** `HeroTampa` e `HeroCorte` (variantes de hero), `IllustrationEmpada` (SVG parametrizado: forma, cor do recheio, marca no topo, mordida sim/não), `SectionEdge` (reto/repulgue), `MenuCategory` com 4+ layouts por categoria (`talao`, `etiquetas`, `bandeja`, `prosa`, `placa`, `lousa`, `cento`), `SizeGuide`, `OrderSteps` (comanda/degraus), `OrderMessagePreview`, `ContactLabel`, `StickyCta` (barra ou pílula, sem cobrir controles), `Stamp` (carimbo SVG com filtro), `DemoBanner` (demonstração, não indexado).

### Pendências técnicas
- Fontes via Google Fonts (CDN). Para produção, **auto-hospedar em WOFF2** (LGPD/performance); as quatro famílias são OFL, conferir os arquivos baixados.
- Grão (A): agora estático no fundo do `body` (ver ajustes). O carimbo ainda usa filtro SVG; medir em celular fraco.
- `mask` e `clip-path` usados nas bordas; fallback é bloco reto.
- A: botões de WhatsApp desabilitados até haver número aprovado. B: botões apontam para `#contato` (`data-link-pendente`); mesma regra de ativação.

### Verificações feitas
- Screenshots reais (Playwright/Chromium) em 390 e 1440, olhados e iterados.
- Sem erros de console em 1280, 1440 e 1920 (Chromium, carregando por `file://`).
- Sem overflow horizontal em 360, 390, 414, 600, 768, 900, 999, 1000, 1024, 1280, 1440, 1600 e 1920 (nas duas direções).
- Contraste AA calculado por script para todo texto visível (cor × fundo sólido ancestral, limiar 4,5 ou 3,0 para texto grande) em 390 e 1440: nenhuma falha. Texto sobre imagem/gradiente e texto dentro de SVG decorativo não entram nesse cálculo.
- Foco visível: contorno de 3 px com halo em todos os links; link de pular ao cardápio.
- `prefers-reduced-motion`: carimbo e cursor piscante (A) e assentamento da empada (B) desligam.
- Não verificado: leitor de tela, Safari/Firefox, teclado completo no mobile, desempenho medido.

### (e) Aprovação (decisão do proprietário)
- [x] Aprovo a **Direção A — Caixa e carimbo** (confirmado pelo proprietário no chat da sessão em 2026-11-13, já com os ajustes de legibilidade e sem stencil)
- [ ] Aprovo a **Direção B — Corte e placa de balcão**
- [ ] Peço ajustes (descrever): ______
- [ ] Nenhuma serve; refazer a partir de: ______

Revisão Art Director independente: [x] · Revisão QA visual independente: [x] (crítica visual da v2) · Data: 2026-11-13. Ressalva: o gate de 13/16 exige foto real autorizada e será reavaliado no F1-07 com conteúdo real.

## Ajuste de legibilidade da direção A (feedback do proprietário, 2026-11-13)
O texto corrido em Courier Prime era difícil de ler sobre o papel pardo. Passou a usar **Bitter** (serifa de leitura confortável) em corpo maior (1,125 rem) e os textos pequenos subiram cerca de 1 passo (mínimo ~0,8 rem em rótulos e 1 rem em descrições). O stencil (Big Shoulders Display) ficou só nos títulos grandes; nomes de sabor nos talões usam Bitter 800. Sem overflow de 360 a 1920 px; fonte ainda via Google Fonts (auto-hospedar antes de produção).

## Ajuste: sem stencil na direção A (feedback do proprietário, 2026-11-13)
O proprietário não gostou do efeito stencil. A direção A passou de Big Shoulders **Stencil** Display para **Big Shoulders Display** (mesma família condensada e pesada, mesma largura de letra, sem os cortes). O carimbo e a caixa continuam; o que muda é só o acabamento da letra. A classe CSS .stencil mantém o nome por compatibilidade, mas não é mais stencil.
