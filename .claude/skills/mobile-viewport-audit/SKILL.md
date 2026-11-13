---
name: mobile-viewport-audit
description: Roteiro obrigatório para auditar UX mobile de verdade: viewport a viewport em vários aparelhos e tamanhos de fonte, estados reais, campos no tema, barras fixas e interações. Usar antes de aprovar qualquer mudança de interface.
---

# Auditoria mobile viewport a viewport

**Por que existe:** capturas `fullPage` encolhem os detalhes e testes automáticos não enxergam "isso parece quebrado". Já houve revisão que aprovou o mobile sem olhar a tela rolando, e o proprietário encontrou as quebras. Este roteiro impede a repetição.

## Quem faz
Implementador **roda a auditoria e corrige** antes de pedir revisão. Depois, `mobile-qa` (e `a11y-qa`/`journey-qa` quando couber) refazem de forma independente. O implementador nunca aprova o próprio trabalho.

## Passo a passo
1. Subir o site (build preview + `next start`, ou export estático servido no subcaminho real). Parar só o processo que você iniciou.
2. Rodar a ferramenta padrão, com saída **fora do repositório**:
   `node scripts/mobile-audit.mjs --base <url> --routes / /cardapio /encomendar /contato --out <pasta>`
   (larguras 320/360/390/412/768 e fonte 100/130/160%; gera PNG a cada 600 px de rolagem + `report.md`).
3. **Ler cada PNG** (não só o relatório). Procurar: texto cortado/quebrado feio, sobreposição, elemento coberto por barra fixa/menu/banner, campos brancos ou ícones nativos fora do tema, alvos < 44 px, alinhamentos, vazios estranhos, carimbo/ilustração vazando, rodapé que não cola no fim, saltos de layout.
4. Estados que a ferramenta não alcança sozinha (use Playwright): formulário com erros, preenchido, opção condicional aberta (ex.: entrega), resultado vazio, `?parametros`, 404/erro, menu aberto, teclado aberto (reduzir a altura do viewport), toque (hover preso), reduced-motion. Capturar viewport a viewport também nesses estados.
5. Interagir de verdade: abrir menu, tocar atalhos, +/−, trocar opções, copiar, voltar.
6. Registrar no relatório: aparelhos/larguras/fontes, **quais imagens foram lidas**, achados (tela, largura, elemento, correção) e o que **não** foi testado (Safari iOS real, leitor de tela real, teclado virtual real = "Não executado").

## Checklist de bloqueio
- [ ] zero overflow horizontal em 320/360/390/412/768, fonte 100/130/160%
- [ ] nenhum texto/preço cortado; sem palavras partidas no meio
- [ ] nenhum controle coberto por barra fixa; barra fixa ≤ ~64 px e só quando útil
- [ ] todo campo nativo (date, select, radio, textarea, input) no tema; nada branco puro
- [ ] alvos de toque ≥ 44 px (rádio/checkbox: o rótulo conta)
- [ ] 404/erro/vazio dentro do tema e com saída clara
- [ ] sem salto de layout ao hidratar/filtrar/digitar
- [ ] foco visível e nunca coberto; hover só com ponteiro (`@media (hover:hover)`)
- [ ] conteúdo de demonstração rotulado; nada inventado como real

## Saída
`templates/QA_REPORT_TEMPLATE.md` preenchido, com a lista das imagens lidas. Veredito **Aprovado** só com imagens lidas; do contrário **Não executado**.
