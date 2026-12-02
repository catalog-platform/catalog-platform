# Briefing de ajustes da Lena (novembro de 2026)

Resumo fiel dos pedidos da cliente e dos esclarecimentos do proprietário. São ajustes no site existente: **não reconstruir**, preservar a arquitetura, **nada de dado comercial inventado**. Análise técnica em `docs/37-catalogo-variacoes.md`.

## Esclarecimentos do proprietário (valem para esta fase e as seguintes)
1. "Página única" foi expressão errada da cliente: ela quis dizer que **está bom do jeito atual**. Rotas e páginas não mudam (`/`, `/cardapio`, `/encomendar`, `/contato`). O catálogo continua em `/cardapio` como feed contínuo com acesso direto às categorias (fichas e âncoras que já existem). **Não criar página por categoria.**
2. Os sabores de exemplo (Frango, Palmito, Carne seca, Queijo, Camarão, Bacalhau, Frango com requeijão, Escarola com queijo, Mini ...) **saem** do demo.
3. Sabores conhecidos hoje:
   - Empadas (salgadas): **Frango** e **Linguiça Blumenau**; os outros 2 de 4 ficam PENDENTES.
   - Tortas doces: **Limão, Maracujá, Morango**; o 4º sabor fica PENDENTE.
   - Quiches: os 4 sabores PENDENTES.
   - Sabores novos, valores e ficha técnica: o proprietário passa depois. Manter configurável, pendente, sem inventar (nem descrições: `null` ou "em breve").
4. Paleta (bege/creme, marrom, verde-oliva) confirmada; era fase própria e foi aplicada na F1-10 (valores aprovados pelo proprietário em 20/11/2026, tabela em `docs/25-contrato-site-config.md`). Fontes, layout e rotas não mudaram.

## Categorias
Doces, Tortas doces, Empadas, Quiches. Catálogo integrado numa página só (`/cardapio`) com acesso direto a cada categoria. **Atualização (proprietário, 23/11/2026): a categoria "Doces" existe** e traz as empadas doces de forminha, fechadas: **Morango, Maracujá e Limão**. Ordem no site: Doces, Tortas doces, Empadas, Quiches. **Pendentes da cliente para os Doces:** preço, descrição, peso/medida, variantes (individual/coquetel?), foto e se existem outros doces. Enquanto isso o demo mostra "Preço a confirmar", sem valor inventado; a decisão final de apresentação vai à cliente para aprovação.

**Decisão provisória, a confirmar com a cliente (Doces sem preço):** o sabor pode ser pedido; na mensagem do WhatsApp a linha sai como `6 × Empada de Morango (preço a confirmar)`; na tela o pedido só com Doces diz "Os Doces ainda estão sem preço; a Lena informa o valor na conversa." e o pedido misto mostra "Itens com preço: R$ X · Doces: preço a confirmar." (sem "Total estimado"). Quando a cliente passar preço, descrição, medida e variantes, basta preencher os produtos `empada-doce-*` no config.

## Quiches
- Só tamanho grande, cerca de 1,5 kg; 4 sabores (todos pendentes).
- Sem seletor de tamanho; o formato aparece claro na tela.

## Tortas doces
- 4 sabores. Duas versões comerciais no **mesmo produto**: Mini/tortinha individual (~50 g) e Grande (~1,5 kg), cada uma com preço próprio; mesma descrição unificada.
- A cliente citou a torta de maracujá; os doces já informados são limão, maracujá e morango. 4º sabor e outros produtos da categoria geral "Doces": PENDENTES.

## Empadinhas
- 4 sabores; **só formatos pequenos, nunca versão grande**.
- Individual: forminha de ~45 ml (capacidade da forminha, não o peso final).
- Coquetel: vendido em **caixas fechadas**, pedidos acima de ~50 unidades, quantidade e preço próprios.
- PENDENTE de confirmar: se coquetel é tamanho físico diferente ou só modalidade; se o mínimo é 50, "acima de 50" ou múltiplos; se a caixa admite quantidades variáveis ou é fixa.
- O modelo deve permitir configurar e deixar claro quando é venda só por caixa fechada, sem fixar regras não confirmadas.

## Ficha técnica
A cliente fornecerá depois. O público só mostra o que for autorizado (nunca custos ou receitas completas). A estrutura recebe composição, descrição, peso, medida, preço por formato e quantidade mínima sem retrabalho de interface.

## Fotos
- Nem todos os itens têm foto. O catálogo funciona sem imagem, com fallback visual coerente com o site (sem imagem quebrada nem vazio).
- Nunca usar foto de outro produto como se fosse do item. Se a foto da versão mini representa a grande, avisar claramente ("foto da versão mini").
- Fácil substituir ou acrescentar fotos depois.

## Preços, sabores e quantidades
Reais ainda não existem: ficam configuráveis e pendentes. O demo (`isDemo=true`) mantém rótulos claros de exemplo/pendente; nenhum valor fictício como definitivo; o build de produção continua falhando com demo e placeholders.

## Atualização: dados reais do catálogo (substituem os "pendentes" acima onde houver conflito)
A cliente informou o catálogo. O site segue em demonstração (`isDemo=true`, `publishable=false`) até o aceite do casal; produção continua bloqueada (horário, entrega, pagamento, fotos, SEO, texto aprovado). Marca pública: **Lena Empadas**. Categorias: Empadas, Tortas doces, Quiches (rótulo "Empadas", não "Empadinhas"). Estrutura de páginas inalterada.

- **Quiches (só Grande ≈ 1,5 kg):** Brócolis com Bacon, Lorraine (Alho-poró e Bacon) e Caprese a R$ 145,00; Quatro Queijos a R$ 155,00 (os 4 queijos não foram especificados).
- **Tortas doces (4 sabores, 3 apresentações cada):** Individual ≈ 50 g R$ 10,00; Coquetel R$ 3,50 por unidade, pedidos acima de 50 unidades, peso não informado; Grande ≈ 1,5 kg R$ 115,00, rende ≈ 10 a 12 fatias. Sabores: Torta Bolada, Torta de Morango, Torta de Maracujá, Torta de Limão. A antiga "Mini" virou "Individual".
- **Empadas (4 sabores, 2 apresentações):** Individual (forminha de 45 ml, capacidade e não peso) R$ 5,00 por unidade; Coquetel R$ 2,30 por unidade, caixas fechadas acima de 50 unidades, tamanho reduzido. Sabores: Frango Cremoso, Presunto com Queijo, Brócolis com Bacon, Linguiça Blumenau.
- Descrições dos 12 produtos: texto da cliente, só com correção de fluência na Linguiça Blumenau (a confirmar); sem ingredientes acrescentados. Detalhes em `docs/37-catalogo-variacoes.md`.
- Preço do Coquetel é por unidade; **não há desconto automático por quantidade**. "Acima de 50" ainda precisa de confirmação ("acima de" ou "a partir de"): hoje é aviso, não trava o pedido.

## Cardápio de fim de ano (dez/2026)
A cliente enviou o "Cardápio Fim de Ano" (imagem em `clients/empadas/referencias/cardapio-fim-de-ano-2026.png`). Ele **substitui** o cardápio do demo, porque traz preços diferentes para os mesmos produtos (os dois não coexistem). O histórico anterior fica no Git. Ordem das categorias no site: a da imagem (Quiches, Tortas doces, Empadas, Salgados).

| Categoria | Item | Preço (R$) |
|---|---|---|
| Quiches (só Grande ≈ 1,5 kg) | Lorraine, Brócolis com bacon, Caprese, 4 Queijos | 155,00 cada |
| Tortas doces (só Grande) | Maracujá, Limão | 115,00 cada |
| | Torta de Bolacha, Banoffe | 145,00 cada |
| Empadas | Frango cremoso, Brócolis com bacon, Linguiça Blumenau, Presunto com queijo | 8,00 (individual) |
| | Tamanho Coquetel (das empadas) | 3,50 |
| Salgados (categoria nova) | Torta fria de frango | 110,00 |
| | Pão picante | 150,00 |
| | Empadão Frango com palmito | 180,00 |
| | Empadão Alho poró e Cebola | 150,00 |

**O que saiu do site (dado preservado no config, status ARCHIVED):** categoria Doces (3 empadas doces sem preço, `active: false`), Torta de Morango, as apresentações Individual (R$ 10,00) e Coquetel (R$ 3,50) das tortas e os preços antigos (quiches 145/155, empadas R$ 5,00 e R$ 2,30, tortas Grande 115 para a Bolada).

**Premissas a confirmar com a cliente:**
1. O cardápio de fim de ano passa a ser o cardápio do site; não informou validade nem datas (a intro diz só "Cardápio de fim de ano.").
2. "Torta de Bolacha" é a antiga "Torta Bolada" renomeada (mantida a descrição da cliente); "Banoffe" é nova, sem descrição, peso, fatias nem foto.
3. Maracujá e Limão mantêm ≈ 1,5 kg e "rende ≈ 10 a 12 fatias" (dado anterior da cliente para o mesmo preço); Bolacha e Banoffe não afirmam peso nem fatias.
4. "Tamanho Coquetel R$ 3,50" é das empadas, com as regras já cadastradas (caixa fechada, acima de 50 unidades, só aviso, tamanho reduzido); a regra de mínimo 50 segue a confirmar. A forminha de 45 ml da individual foi mantida.
5. Quiches todas a R$ 155,00, só Grande ≈ 1,5 kg (dado anterior da cliente).
6. Salgados: sem descrição, tamanho, peso, porções nem foto (pendentes da cliente); nomes como no cardápio.
7. O site continua `isDemo=true` e `publishable=false`.

## Destaque do Cardápio de Fim de Ano no site (02/12/2026, F1-13)
Pedido do proprietário: o cardápio de fim de ano não estava destacado. O demo passa a ligar `sections.seasonal` (carimbo "Cardápio de fim de ano" + "Ver o cardápio" na home, título do cardápio "Cardápio de fim de ano", introdução de `/encomendar` e etiqueta "fim de ano" no menu) e a citar o cardápio em título e descrição da home e do cardápio. Para desligar: `sections.seasonal.enabled: false`. **Fora de propósito:** datas de validade, "Natal", promoções e prazos de encomenda (a cliente disse "fim de ano" e não informou datas). **Pendências:** validade do cardápio (para um aviso de "até quando") e prazo de encomenda; frase de apoio da home ("Conheça os sabores e monte a sua encomenda.") a aprovar pela cliente.
