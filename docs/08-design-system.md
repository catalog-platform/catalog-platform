# 08 — Design system, identidade visual e mobile-first

## Direção criativa
O site de referência ensina hierarquia, navegação simples e vitrine por categorias. **Não copiar** composição exata, logo, textos, formas distintivas, imagens, grid ou identidade da Titanium Motors. Para empadas, direcionar para uma linguagem gastronômica própria: fotografia apetitiva, foco em sabores, texto humano, tipografia calorosa, respiro e CTA de encomenda.

## Componentes reutilizáveis
`SiteHeader`, `Hero`, `CategoryNav`, `ProductGrid`, `ProductCard`, `ProductDetail`, `AboutSection`, `ContactSection`, `FAQ`, `SiteFooter`, `WhatsAppCTA`, `EmptyState`, `ErrorState`, `Toast`, `Dialog`, `Skeleton`, `Price`, `AvailabilityBadge`.

## Configuração por tenant
- Tokens: `color.primary`, `color.secondary`, `color.background`, `color.text`, `color.surface`, `color.border`, `radius`, `font.heading`, `font.body`, `spacing`, `logoLight`, `logoDark`, `favicon`.
- Layout: ativar/desativar seções conhecidas, definir ordem permitida, opções de alinhamento e destaques; não permitir CSS/JS arbitrário.
- Conteúdo: nome comercial, manifesto, hero, CTA, fotos, canais, links sociais, horários, localização quando real, SEO title/description.
- Templates: um template genérico no código; temas por tokens; no futuro variantes de seções sem forks por cliente.

## Responsividade
- 360-390px: menu acessível com abertura por toque; cards 1 coluna ou duas se realmente legíveis; CTAs grandes.
- 768px: grid adaptativo, filtros recolhíveis conforme densidade.
- 1280-1440px: grid 3-4 colunas, largura máxima e espaço negativo planejados.
- Nenhum CTA importante só existe em hover; teclado/leituras de tela funcionam.
- Formulários: labels fixas, erros conectados por `aria-describedby`, foco no primeiro erro e retorno de sucesso.

## Qualidade visual e acessibilidade
- Contraste mínimo conforme WCAG 2.2 AA; foco visível; sem texto embutido em banners onde conteúdo acessível seja necessário.
- `alt` descritivo nas fotos de produtos; logo e ícones com nome acessível ou decorativos conforme contexto.
- Zoom 200%; suporte a redução de movimento; alinhamento e legibilidade em dispositivos reais.
- Estados de carregamento, sem resultado, produto arquivado/esgotado e serviço indisponível devem ter design previsto.

## Empadas — proposta inicial até briefing
Direção inicial **sugestão**, não aprovada: base creme, tons quentes de forno, cor de destaque marrom/terracota e fotografias reais. Nome/logotipo/cores finais chegam do casal; não lançar com placeholders que pareçam informações verdadeiras.

## Referências
- https://www.w3.org/WAI/WCAG22/quickref/
- https://playwright.dev/docs/test-snapshots
