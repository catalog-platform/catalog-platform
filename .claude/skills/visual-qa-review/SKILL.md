---
name: visual-qa-review
description: Revisar qualidade visual das telas contra briefing e design system usando screenshots desktop/mobile; usar antes de cada aprovação de frontend, PR e release.
---

# QA visual independente

## Execução
1. Comparar produção/staging e referência **interna aprovada**. Screenshots de terceiros servem apenas de inspiração conceitual.
2. Capturar 360, 390, 768, 1280 e 1440px (no mínimo 390/1440 nas tarefas pequenas), tema e variantes ativos.
3. Checar cortes de imagem, contraste, espaços, alinhamentos ópticos, componentes repetidos, escala de título, alturas de linhas, quebras de CTA, CLS, estados vazio/erro/loading, acessibilidade e toque.
4. Auditar visual 'genérico de IA' pela rubrica de `docs/28-direcao-arte-originalidade.md`.
5. Checar conteúdo real: sem lorem ipsum, nome inventado, promoção fictícia ou fotografia enganosa em produção.
6. Produzir achados com severidade Bloqueante/Alta/Média/Baixa e evidência reproduzível.
7. Somente concluir quando todos bloqueantes/altos tiverem correção ou aceite humano específico documentado.

## Saída
`templates/DESIGN_REVIEW_TEMPLATE.md` preenchido, URLs de preview, screenshots e resultado das inspeções. Não aprovar seu próprio PR.
