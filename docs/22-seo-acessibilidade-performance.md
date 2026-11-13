# 22 — SEO, acessibilidade e performance

## SEO multi-tenant
- Cada domínio tem `title`, `description`, favicon, Open Graph, canonical e sitemap próprios.
- Não deixar slug/hostname de outra loja em head/JSON-LD/site map; testes por 2 tenants.
- Sitemap inclui apenas páginas publicadas; `noindex` em staging, drafts, busca interna e conteúdo não autorizado.
- Produto com slug alterado exige redirect permanente e preservação de canonical.
- Dados estruturados `LocalBusiness` / `Product` somente com informações verdadeiras e campos válidos. Não inventar avaliações, estoque, endereço ou preço.

## Performance
- Imagens responsivas em formato apropriado, dimensões definidas para evitar CLS; CDN e otimização.
- Fontes hospedadas/otimizadas legalmente, mínimo JS cliente e lazy loading abaixo da dobra.
- Cache por tenant e versão; revalidação em F2. Estoque F3 não pode mostrar disponibilidade garantida após fonte desatualizada.
- Registrar baseline p75 em mobile e desktop antes de impor orçamento definitivo.

## A11y WCAG 2.2 AA
- Ordem de foco lógica, skip link, estados de foco, uso por teclado e toque.
- Contraste, mensagens com texto e não somente cores, zoom e redução de movimento.
- Cards com links claros e nomes acessíveis; não colocar botões aninhados em links.
- Diálogos com foco gerenciado, escape e rótulos; avisos assíncronos via live regions.
- Testar 360px e 200% zoom; axe não substitui inspeção humana.

## Release gates
- Sem conteúdo fictício indexável.
- Sem mistura de links, analytics ou SEO entre domínios.
- Sem bloqueios críticos em navegação teclado/touch.
- Corrigir imagens quebradas, overflow e botões invisíveis antes da publicação.
