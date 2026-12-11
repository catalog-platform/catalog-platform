# 37 — Catálogo com variações (tamanho, caixa, mínimo, foto)

Modelo de variantes, dados reais informados pela cliente e renderização mínima. Sem redesign visual, **sem mudança de rotas** (home, `/cardapio`, `/encomendar`, `/contato` permanecem; "página única" foi expressão errada da cliente) e sem paleta nova (a paleta bege/creme, marrom e verde-oliva foi aplicada depois, como fase própria F1-10: ver `docs/25-contrato-site-config.md`, seção "Paleta creme, marrom e verde-oliva"; este documento descreve o catálogo, não as cores). Briefing: `clients/empadas/BRIEFING-AJUSTES-2026-11.md`. Contrato de dados: `docs/25-contrato-site-config.md`.

## 1. Inventário do modelo anterior

| Peça | Como era |
|---|---|
| `schema.ts` Product | Um preço (`priceCents`), um `unitLabel`, `imageUrl` (nunca renderizado), `fillingColor`, `categoryKeys`, `status`. Sem tamanho, mínimo, caixa nem foto renderizada. |
| `schema.ts` Category | `key`, `name`, `description`, `layout` (lista, talão, etiquetas, bandeja, prosa). |
| `MenuBrowser` | Fichas por categoria + busca (`?q=`, `?cat=`); um `ProductCardCaixa` por produto; "Pedir" por produto. |
| `ProductCard` / `ProductCardCaixa` | Preço único "R$ x / unidade"; ilustração fixa de empada na bandeja. |
| `OrderBuilder` + `order.ts` | Uma linha por produto; `quantities[productKey]`; total = soma do preço único; sessionStorage `v:1`. |
| `format.ts` / `validate.ts` | `formatPrice`, `menuSections`; integridade e `publishErrors` (exigia preço e foto por produto). |

## 2. Lacunas frente ao briefing
Variantes no mesmo produto; unidade de venda, mínimo, caixa fechada; disponibilidade por versão; foto renderizada com fallback e aviso de versão; ficha pública; vaga de sabor pendente; restrição do coquetel viajando na mensagem.

## 3. Modelo (schemaVersion continua 1)
Tudo novo é opcional com default. Produto antigo sem `variants` continua válido (variante implícita, chave de linha = chave do produto).

`products[]`: `flavor`, `orderName` (nome na mensagem/lista, ex.: "Empada de Frango Cremoso"), `pendingFlavor` (vaga a confirmar: discreta, fora do pedido, bloqueia produção; **não usada no demo atual**), `variants[]`, `images[]`, `publicSpec` (só o autorizado; nunca custos ou receitas).

`variants[]`: `key`, `label`, `descriptor`, `weightLabel`/`measureLabel` (texto livre), `priceCents|null`, `unitLabel`, `saleMode` (`unit`|`box`|`whole`), `boxOnly`, `minQuantity`, **`minExclusive`** ("acima de N" = mais de N), **`minAdvisory`** (limite só avisa, não bloqueia), **`restrictionLabel`** (texto da cliente, ex.: "Só em caixa fechada · acima de 50 unidades"), `quantityStep`, `boxSizes`, **`boxShortcuts`** (entra nos atalhos "Somar caixa a"), `status`, `availability`, `note`; `examplePriceCents` existe só para demonstrações futuras, com `sections.menu.showExamplePrices` (padrão `false`), e **não é usado** no demo atual.

`images[]`: `url` interna, `alt` obrigatório, `represents` (`this`|`variant-mini`|`variant-grande`|`illustrative`), `caption`. `categories[].illustration`: `empada`|`torta`|`quiche`|`neutra`.

Helpers puros em `src/site-config/product-variants.ts` (variantes efetivas, linha de preço "R$ 5,00 por unidade", rótulos de venda e mínimo, `quantityIssue` bloqueante, `quantityNotice` não bloqueante, passos do `+`/`−`, `tightUnits`).

> **Dez/2026:** o demo da Lena passou a seguir o Cardápio de Fim de Ano (preços, Salgados, tortas só Grande; Doces e Torta de Morango ARCHIVED). A tabela abaixo é o histórico de nov/2026; o vigente está em `clients/empadas/BRIEFING-AJUSTES-2026-11.md`.

## 4. Dados reais (informados pela cliente, demo `isDemo=true`, `publishable=false`)
Marca pública: **Lena Salgados**. Categorias, nesta ordem: Doces, Tortas doces, Empadas, Quiches (ordem do briefing da cliente; decisão do proprietário em 23/11/2026). Sem fotos (fallback ilustrado). Todos os preços são `priceCents` reais; formatação pt-BR (R$ 145,00).

| Categoria | Produto (nome no pedido) | Apresentações |
|---|---|---|
| Doces | Empada de Morango, Empada de Maracujá, Empada de Limão (empadas doces de forminha, fechadas) | **Preço, descrição, peso, variantes e foto NÃO informados.** Ficam como produto simples (`variants: []`, `priceCents: null`, `description: null`), exibidos com "Preço a confirmar". Nada foi inventado. |
| Empadas | Frango Cremoso, Presunto com Queijo, Brócolis com Bacon, Linguiça Blumenau ("Empada de ...") | Individual, forminha de 45 ml (capacidade, não peso): R$ 5,00 por unidade. Coquetel: R$ 2,30 por unidade, só em caixa fechada, acima de 50 unidades, tamanho reduzido em relação à individual. |
| Tortas doces | Torta Bolada, Torta de Morango, Torta de Maracujá, Torta de Limão | Individual ≈ 50 g: R$ 10,00 por unidade. Coquetel: R$ 3,50 por unidade, pedidos acima de 50 unidades, **sem peso**. Grande ≈ 1,5 kg: R$ 115,00, rende ≈ 10 a 12 fatias. |
| Quiches | Brócolis com Bacon, Lorraine (Alho-poró e Bacon), Caprese ("Quiche ..."), Quatro Queijos | Só Grande ≈ 1,5 kg, variante única, sem seletor: R$ 145,00 (R$ 155,00 a Quatro Queijos). |

A versão antiga "Mini" virou "Individual". A descrição é do produto e não se repete por variante.

### Alterações de texto (só ortografia e fluência, sem ingredientes novos)
- Linguiça Blumenau: "Um trio que forma uma leveza e um recheio cremoso com o sabor marcante da famosa linguiça Blumenau." → "Um recheio leve e cremoso, com o sabor marcante da famosa linguiça Blumenau." **Texto a confirmar com a cliente** (a frase original era confusa; "trio" foi retirado porque não se sabe quais seriam os três).
- Os demais 11 textos foram mantidos exatamente como enviados. Trechos duvidosos para confirmar: "Um recheio leve e sem erro" (Frango Cremoso); "envolvido" no singular concordando com "brócolis" (Quiche Brócolis com Bacon); "O Quatro Queijos" não lista os 4 queijos (a cliente não especificou).

## 5. Decisões
- **Doces sem preço (23/11/2026).** Cada sabor é um produto PUBLISHED sem variantes e com `priceCents: null`: aparece no cardápio com "Preço a confirmar" (texto só em demo; em produção o item sem preço continuaria bloqueado pela regra de publicação de preço obrigatório), pode ser pedido e entra na mensagem do WhatsApp **marcado e sem valor** (`6 × Empada de Morango (preço a confirmar)`). Na tela do pedido a linha também diz "Preço a confirmar". Total: nunca aparece "Total estimado" com item sem preço. Pedido só com Doces: "Os Doces ainda estão sem preço; a Lena informa o valor na conversa." Pedido misto: "Itens com preço: R$ 60,00 · Doces: preço a confirmar." (soma só dos itens com preço, rotulada, nunca parecida com total completo). Não foi usado `pendingFlavor`, porque o sabor é conhecido e só o preço está em aberto. Para preencher quando a cliente informar: no `site-config.example.json`, produtos `empada-doce-*` (`priceCents`, `description`, `variants[]`, `images[]`).
- **Sem regra por categoria no código.** A validação cobre integridade: chave de variante única, `priceCents` nulo no produto com variantes, mínimo coerente com passo/caixa, `boxOnly` exige `saleMode: box`.
- **Coquetel "acima de 50".** Modelado como limite exclusivo (`minQuantity: 50`, `minExclusive`) e **aviso não bloqueante** (`minAdvisory`), porque a cliente pode ter querido "a partir de 50". A tela mostra o texto da cliente ("Só em caixa fechada · acima de 50 unidades") e o montador avisa "Coquetel: caixas fechadas acima de 50 unidades; a Lena confirma na conversa." Quantidade da caixa (fixa ou variável) não foi definida: nada é inventado.
- **Pedido.** Uma linha por (produto, variante). A mensagem leva o tipo e a restrição: `60 × Empada de Frango Cremoso (Coquetel, caixa fechada)`, `2 × Torta de Maracujá (Grande)`, `1 × Quiche Caprese` (apresentação única não repete a variante). Total estimado = preço × quantidade por linha, **sem desconto por quantidade**, rótulo "estimado". Estado na aba em `v:2` (o `v:1` é descartado).
- **Links.** `/encomendar?sabor=<produto>` de produto com várias apresentações **não soma nada**: mostra "Escolha a apresentação: Individual, Coquetel ou Grande" e leva às linhas; `?variante=` sem sabor e variante inexistente têm mensagem própria; produto de apresentação única soma sozinho. `/cardapio?sabor=&variante=` rola até o item e o destaca.
- **WhatsApp.** "Enviar pelo WhatsApp" só tem `href` com o pedido válido; antes, o clique mostra o que falta.
- **Caixas de exemplo removidas.** `boxSizes` do demo está vazio: a seção "Do tamanho da fome" (meia dúzia, dúzia, cento) e os atalhos "Somar caixa a" não renderizam. A capacidade continua no código (`boxSizes` e `variants[].boxShortcuts`) para quando a cliente definir as caixas.
- **Mensagem do Coquetel.** Empada: `(Coquetel, caixa fechada, acima de 50 unidades)`; torta: `(Coquetel, acima de 50 unidades)`, sem inventar "caixa fechada" para a torta.
- **Botão de envio.** Pedido incompleto: `<button aria-disabled aria-describedby>` com a lista do que falta; válido: `<a href>`.
- **Fotos opcionais.** Sem `images` nada é desenhado (os layouts têm marca própria); foto que falha vira a ilustração da categoria, sem empilhar uma segunda na bandeja; `represents` gera avisos como "Foto da versão mini". Remota ou sem `alt` bloqueia produção.
- **Publicação.** O build de produção continua falhando com o demo (`isDemo`, `publishable=false`, placeholders no texto, canonical, WhatsApp, SEO, fotos opcionais não bloqueiam). Pendentes do site além do catálogo: horário, entrega, pagamento, SEO, texto aprovado.
- **Acessibilidade.** Linha de apresentação lida com vírgulas ocultas ("Individual, R$ 5,00 por unidade, forminha de 45 ml"); quantidade abaixo do limite liga o aviso por `aria-describedby` (`aria-invalid` só quando bloqueia); uma região viva para avisos de linha; espaço não separável entre número e unidade; `scroll-padding-bottom`.
- **Cabeçalho.** Não é fixo (`position: static`); a faixa lisa vista nas capturas rolando é a área de fundo, não um elemento sobre o conteúdo (coberto por teste).

## 6. Pendências e perguntas comerciais
1. Coquetel: o limite é "acima de 50" (mais de 50) ou "a partir de 50"? Hoje é aviso, não trava.
2. Caixa fechada do Coquetel de empada: quantidade fixa (quais) ou variável?
3. Peso da torta Coquetel (hoje não informado, não exibido).
4. Composição dos 4 queijos da Quiche Quatro Queijos.
5. Texto da Linguiça Blumenau (versão corrigida acima) e dos trechos "leve e sem erro" e "envolvido".
6. Fotos: quais itens têm foto autorizada; a foto da individual pode valer para a grande (avisamos "foto da versão ...")?
7. ~~Existem outros doces além das tortas para uma categoria "Doces"?~~ **Respondida (proprietário, 23/11/2026): a categoria Doces existe** e traz as empadas doces de morango, maracujá e limão. **Restam:** preço, descrição, peso/medida, variantes (individual, coquetel?), foto e se há outros doces.
8. Formato do peso: "≈ 50 g" e "≈ 1,5 kg" (com o "≈") é o desejado?
9. O atalho de caixa (meia dúzia, dúzia, cento) e a seção de tamanhos continuam como exemplo: validar ou trocar pelas caixas reais.
10. Horário, entrega, pagamento, SEO e texto aprovado para liberar a produção.

## 7. Evidências
Testes: `apps/storefront/tests/variantes.test.tsx` (schema, retrocompatibilidade, validação, publicação, helpers, pedido, sessionStorage v2, renderização, dados reais) e E2E `apps/storefront/e2e/variantes.spec.ts` (fixtures `loja-variantes` :3104 e demo :3101; desktop 1440, mobile 390, 360 com fonte 130%, axe). Auditoria: `node scripts/mobile-audit.mjs` (imagens listadas no relatório da entrega).
