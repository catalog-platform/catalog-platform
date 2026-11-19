# 37 — Catálogo com variações (tamanho, caixa, mínimo, foto)

Fase: modelo + análise + renderização mínima. Sem redesign visual, sem mudança de rotas, sem paleta nova. Briefing: `clients/empadas/BRIEFING-AJUSTES-2026-11.md`. Contrato de dados: `docs/25-contrato-site-config.md`.

## 1. Inventário do modelo anterior

| Peça | Como era |
|---|---|
| `schema.ts` Product | Um preço (`priceCents`), um `unitLabel`, `imageUrl` (nunca renderizado), `fillingColor`, `categoryKeys`, `status`. Sem tamanho, mínimo, caixa nem foto renderizada. |
| `schema.ts` Category | `key`, `name`, `description`, `layout` (lista, talão, etiquetas, bandeja, prosa). |
| `MenuBrowser` | Fichas por categoria + busca (`?q=`, `?cat=`); um `ProductCardCaixa` por produto; "Pedir" por produto. |
| `ProductCard` / `ProductCardCaixa` | Preço único "R$ x / unidade" ou "R$ —" no demo; ilustração fixa de empada na bandeja. |
| `OrderBuilder` + `order.ts` | Uma linha por produto; `quantities[productKey]`; total = soma preço único; sessionStorage `v:1`. |
| `format.ts` | `formatPrice`, `menuSections`. |
| `validate.ts` | Integridade (chaves duplicadas, categoria inexistente); `publishErrors` exigia preço e foto por produto. |

## 2. Lacunas frente ao briefing
- Variantes (Mini/Grande, Individual/Coquetel) no mesmo produto: não existiam.
- Unidade de venda (unidade, caixa, peça inteira), mínimo, múltiplo, caixa fechada: não existiam.
- Disponibilidade por versão: só `status` do produto.
- Foto: `imageUrl` guardado e ignorado; sem fallback, sem `alt`, sem aviso "foto da versão mini".
- Ficha pública (composição, alérgenos, validade): sem lugar para colocar.
- Sabor pendente: sem forma de mostrar uma vaga discreta que não entra no pedido.
- Preço de exemplo: era um preço comum; não havia como desligar.

## 3. Modelo proposto (schemaVersion continua 1)
Tudo novo é opcional com default. Produto antigo sem `variants` continua válido e igual.

`products[]` ganha: `flavor`, `pendingFlavor` (vaga ainda não confirmada: aparece "a confirmar", não entra no pedido, bloqueia publicação), `variants[]`, `images[]`, `publicSpec`.

`variants[]`: `key`, `label`, `descriptor` (entra na mensagem), `weightLabel`/`measureLabel` (texto livre, nunca calculado), `priceCents|null`, `examplePriceCents|null` (só demo), `unitLabel`, `saleMode` (`unit`|`box`|`whole`), `boxOnly`, `minQuantity|null`, `quantityStep|null`, `boxSizes[]` (caixas fixas), `status` (DRAFT/PUBLISHED/ARCHIVED), `availability` (available/unavailable), `note`.

`images[]`: `url` (só arquivo interno), `alt` obrigatório, `represents` (`this`|`variant-mini`|`variant-grande`|`illustrative`), `caption`. `publicSpec`: `composition`, `allergens`, `shelfLife`, `notes`, todos opcionais e **só o que a cliente autorizar**; não existe campo de custo ou receita.

`categories[].illustration` (`empada`|`torta`|`quiche`|`neutra`, padrão `empada`): ilustração de reserva dos itens. `sections.menu.showExamplePrices` (padrão `false`).

Helpers puros em `src/site-config/product-variants.ts`: variantes efetivas (a implícita quando não há `variants`), chave de linha, faixa "a partir de", rótulos "só em caixa fechada" e "mínimo de N", texto de preço pendente "Consulte", passos do `+`/`−`, mensagem de quantidade, aviso de foto.

### Como cada produto da cliente se expressa

| Item | Variantes | Observação |
|---|---|---|
| Quiche (4 sabores, pendentes) | 1: `grande`, `weightLabel` "≈ 1,5 kg", `saleMode: whole` | Uma variante só: sem seletor; o formato aparece na linha da versão. |
| Torta doce (limão, maracujá, morango + 1 pendente) | 2: `mini` ("≈ 50 g", `unit`) e `grande` ("≈ 1,5 kg", `whole`), cada uma com `priceCents` próprio | Mesma descrição no produto; preços pendentes ("Consulte"). |
| Empadinha (Frango, Linguiça Blumenau + 2 pendentes) | `individual` (`measureLabel` "forminha de ≈ 45 ml") e `coquetel` (`saleMode: box`, `boxOnly: true`, `minQuantity: null`) | Coquetel sem regra definida aparece como "só em caixa fechada" e "quantidade mínima a confirmar". Nenhuma variante grande: é dado, não regra de código. |

Se o coquetel for só modalidade (mesmo tamanho), basta remover `measureLabel` ou ajustar a nota: o modelo já comporta. Mínimo "50", "acima de 50" ou múltiplos: `minQuantity: 51`, `minQuantity: 50` ou `quantityStep`. Caixa fixa: `boxSizes: [50, 100]`; caixa variável: sem `boxSizes`.

## 4. Decisões
- **Não hard-code por categoria.** Validação cobre só integridade: chave de variante única, `priceCents` do produto nulo quando há variantes, mínimo coerente com passo e caixa fixa, `boxOnly` exige `saleMode: box`.
- **Retrocompatibilidade.** `schemaVersion` 1; produto sem variantes = uma variante implícita (chave de linha = chave do produto); as fixtures antigas (`loja-gama`, `loja-sem-whatsapp`) não mudaram e seguem passando.
- **Fotos são opcionais.** Antes `publishErrors` exigia foto por produto; agora não, porque nem todo item terá foto. Imagem remota ou sem `alt` continua bloqueando.
- **Fallback.** Sem `images`, nada de imagem: os layouts mantêm a marca visual própria (bolinha, etiqueta colorida, ilustração da bandeja, agora por categoria: empada, torta, quiche, neutra). Foto que falha ao carregar vira a ilustração da categoria com legenda; `represents` gera o aviso "Foto da versão mini".
- **Preço de exemplo.** `examplePriceCents` só aparece com `showExamplePrices: true`, sempre com "(valor de exemplo)", e **nunca vai para a mensagem do WhatsApp**. Padrão desligado no demo novo: o site mostra "Consulte" e nenhum R$ parece da cliente. Só as versões Mini das tortas guardam o valor de exemplo que o proprietário já tinha dado (Limão 7, Maracujá 8, Morango 9). Em produção `examplePriceCents` bloqueia o build.
- **Pedido.** Linha por (produto, variante); chave `produto` (implícita) ou `produto~variante`. Preço pendente ou caixa fechada sem regra: "consulte pelo WhatsApp" e sem total. Mensagem: `2 × Torta de maracujá (Mini)`. O formato guardado na aba passou a `v:2` e o antigo `v:1` é descartado sem erro. O montador só avisa mínimo/múltiplo/caixa quando o dado existe ("Coquetel: venda em caixa fechada, mínimo de 50."). Vaga de sabor pendente não entra no pedido.
- **Rotas.** Nada muda. `/cardapio` segue como feed com fichas por categoria; cada categoria ganhou âncora (`#cat-<chave>`).
- **Publicação.** `publishErrors` bloqueia: variante PUBLISHED sem preço, `boxOnly` sem regra (mínimo, passo ou caixas), `examplePriceCents`, `pendingFlavor` publicado, imagem remota, `alt` vazio, placeholders, demo.

## 5. Pendências e perguntas comerciais (proprietário/cliente)
1. Preços de cada versão: Mini e Grande das tortas, Individual e Coquetel das empadinhas, Grande da quiche.
2. 4º sabor de torta doce; 3º e 4º sabores de empadinha; os 4 sabores de quiche.
3. Existem outros doces além das tortas para a categoria geral "Doces"? Se sim, quais e em que formato.
4. Coquetel: é tamanho físico diferente (qual medida) ou só modalidade de venda?
5. Coquetel: mínimo é 50, "acima de 50" ou múltiplos de quê? A caixa tem quantidade fixa (quais) ou varia?
6. Os valores de exemplo do Mini (7, 8, 9) ainda servem para o proprietário visualizar? Pode apagar de vez.
7. Quais textos públicos são autorizados: descrição unificada da torta, composição, alérgenos, validade?
8. Fotos: quais itens têm foto autorizada? A foto da torta mini vale para a grande (mostramos "foto da versão mini")?
9. Peso da torta mini "≈ 50 g" e da grande "≈ 1,5 kg" são os textos a exibir, com o "≈"?
10. O atalho "Somar caixa" (meia dúzia, dúzia, cento) ainda faz sentido ou será substituído pelas caixas do coquetel?
11. Categoria "Empadas" ou "Empadinhas" como rótulo público?

## 6. Evidências
Testes: `apps/storefront/tests/variantes.test.tsx` (schema, retrocompatibilidade, validação, publicação, helpers, pedido, sessionStorage v2, renderização dos 3 layouts) e E2E em `apps/storefront/e2e/variantes.spec.ts` (desktop 1440, mobile 390/360, axe). Auditoria visual: `node scripts/mobile-audit.mjs` (imagens listadas no relatório da entrega).
