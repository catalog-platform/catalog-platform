# 28 — Direção de arte original: evitar aparência de IA

## Objetivo comercial
O primeiro site deve fazer as pessoas desejarem contratar **nossa plataforma**, mas sua expressão precisa ser autêntica para o cliente de empadas. A plataforma oferece **estrutura reutilizável** e uma variedade controlada de composições autorais — não uma mesma página com cor e logo trocadas.

## Processo
1. Briefing: marca, público, apetite, proposta, menu, história real, modo de compra, fotografia autorizada, referência de tom, concorrência.
2. Art Director apresenta duas abordagens diferentes (layout, tipografia, foto, navegação), com mobile e desktop.
3. Cliente escolhe e aprova; a decisão vira documentação e tokens. Não inventar nome, textos, selos, pessoas, avaliações ou preço.
4. Frontend implementa componentes parametrizados e variantes de composição (hero, menu, destaques, história, FAQ, conversão).
5. Visual Critic inspeciona **resultado renderizado**, incluindo conteúdo real, em 390 e 1440px e demais breakpoints definidos.

## Clichês para questionar (não uma proibição cega)
- Hero genérico com título exagerado + degradê azul/roxo + três badges sem significado.
- Mesmo conjunto de 3 cards arredondados em toda seção; espaços vazios em excesso.
- Frases vagas ('Experiência única', 'Inovação para você') e CTAs que não dizem o que fazem.
- Ícones e fotos de banco/IA que contradizem a produção real.
- Sombra, glassmorphism, animação, blur, pseudo-premium sem razão.
- Site de empadas que parece startup de software, loja de carro ou site corporativo.

## Rubrica QA visual (nota 0–2 em cada quesito)
| Item | 0 — reprovado | 1 — mediano | 2 — aprovado |
|---|---|---|---|
| Identidade própria | genérico, confundível | algum detalhe | reconhecível sem logo |
| Fotografia/produto | falsa/incoerente | aceitável | real, apetitosa, coerente |
| Tipografia/hierarquia | padrão sem intenção | legível | editorial e clara |
| Composição | repetição automática | alguma variedade | ritmo e escolhas consistentes |
| Conversão/clareza | não sei o que fazer | CTA existe | jornada óbvia, honesta |
| Mobile/desktop | quebra | adapta tecnicamente | decisões específicas nos dois |
| Conteúdo | texto placeholder | correto, genérico | concreto e humano |
| Performance/acessibilidade | falhas importantes | passa mínimos | excelente e resiliente |

**Gate proposto:** sem zeros; pelo menos 13/16 com aprovação documentada do Art Director e do QA visual. A nota não substitui a aprovação comercial do cliente. Acessibilidade crítica e declarações falsas bloqueiam independentemente da nota.

## Variantes de template
Cada cliente escolhe tokens + família visual + módulos: editorial fotográfico, vitrine de catálogo, portfólio/serviços. Variação não é fork de código. Configuração e conteúdo têm contrato; layouts são componentes testados e versionados.
