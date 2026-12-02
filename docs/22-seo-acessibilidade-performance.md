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

## SEO implementado no storefront (F1-05)
- Metadados por página (título/descrição próprios, canonical absoluto, Open Graph, Twitter), `robots.txt`, `sitemap.xml` e JSON-LD saem do `SiteConfig` (contrato em `docs/25`). Demo/preview é `noindex` em tudo, sem sitemap nem JSON-LD; o site só é indexável com `isDemo=false` e `publishable=true`.
- Testes: unitários dos builders (`tests/seo.test.ts`), E2E por fixture (demo bloqueada, `loja-gama` indexável com canonical/OG/JSON-LD/robots/sitemap) e `check:static` conferindo `out/robots.txt`, `out/sitemap.xml` e canonical coerentes no export.

### Checklist de go-live (SEO)
1. `seo.canonicalUrl` = URL https final (domínio próprio); `isDemo=false`, `publishable=true` só após aprovação comercial.
2. `seo.title` (<= 60), `seo.description` (<= 160) e, se quiser, `seo.pages.*` sem placeholders `[...]`; títulos distintos.
3. `seo.shareImageUrl` com arte autorizada em **JPG ou PNG**, 1200x630 e menos de 300 KB (`shareImageWidth`/`shareImageHeight` preenchidos) e `shareImageAlt` descritivo. A logo `.webp` quadrada não é boa para WhatsApp/redes: fica só como `og:image` de reserva, com card `summary`. WhatsApp e redes guardam a imagem em cache: ao trocar a arte, publique-a com **nome de arquivo novo** (ex. `share-2027.jpg`) e atualize `shareImageUrl`.
4. Conferir `contact.whatsappE164`, `instagramUrl` e `publicAddress` reais: entram no JSON-LD.
5. Build `CATALOG_ENV=production` passa; abrir `/robots.txt` (Allow + Sitemap) e `/sitemap.xml` (4 URLs) no domínio final.
6. Validar no Rich Results Test (JSON-LD) e no depurador de compartilhamento (OG), e enviar o sitemap no Search Console.
7. Confirmar que nenhuma preview/demo ficou com `robots` liberado e que a 404 segue `noindex`.

### Produção da Lena na Cloudflare Pages (F1-12)
O build `build:cloudflare` publica na raiz do domínio, indexável (`index, follow`), com canonical, Open Graph, sitemap e robots derivados de `SITE_DOMAIN`; `check:cloudflare` confere isso no export e navega com o CSP de `_headers` aplicado. `*.pages.dev` recebe `X-Robots-Tag: noindex`. Passo a passo e smoke test: `docs/38`.
