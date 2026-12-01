# 19 — Checklists de release e operação em produção

## F1 — Site estático
- [ ] Marca/logotipo/cores aprovados; imagens licenciadas e comprimidas.
- [ ] Textos e preços conferidos pelo cliente; sem placeholders públicos.
- [ ] Menus, categorias, links WhatsApp, número, horário, redes e contatos testados.
- [ ] Mobile/desktop em 360/390/768/1280/1440px; zoom e teclado.
- [ ] SEO: título, descrição, canonical, robots, sitemap, OG, favicon, URLs reais.
- [ ] A11y: contraste, labels, alt, foco e CTA.
- [ ] HTTPS e domínio validado; redirecionamento `www`/apex se pertinente.
- [ ] Preview aprovado por cliente e evidência QA anexada.
- [ ] Smoke test pós-publicação + forma de voltar ao deploy anterior.

## F2 — Painel/catalogo
- [ ] Auth/RBAC, sessão expirada, CSRF e isolamento cross-tenant validados.
- [ ] Migrações aditivas e Testcontainers passaram; backup restaurável.
- [ ] Categorias/produtos/imagens/preços/tema editáveis via painel.
- [ ] Dados estáticos migrados e reconciliados sem duplicidade.
- [ ] Todas as mutações exibem feedback positivo/negativo claro.
- [ ] CDN/cache invalidados por tenant após publicação.
- [ ] Audit trail e alertas configurados; secrets fora do repo.

## F3 — Estoque
- [ ] Saldo não pode ser negativo em corrida ou retry.
- [ ] Movimentos rastreáveis, permissões e idempotência testadas.
- [ ] Esgotado/sob encomenda/sem rastreio/erro de API distintos.
- [ ] Nenhum link WhatsApp abate ou reserva estoque indevidamente.
- [ ] Restore drill de banco realizado e documentado.

## Go/no-go geral
**NO-GO** se: cross-tenant, auth ou estoque crítico quebrados, regressão mobile grave, dados falsos, migração destrutiva sem plano, backup não testável, monitoramento essencial desligado ou PR não aprovado. A decisão GO é humana, documentada, com versão e responsável.
