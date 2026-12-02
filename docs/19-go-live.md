# 19 — Checklists de release e operação em produção

## F1 — Site estático
Legenda (cartão F1-12, `docs/38`): **[pronto]** existe e foi testado no repositório; **[proprietário]** depende de ação do proprietário; **[cliente]** depende da cliente. Aceite comercial declarado pelo proprietário em 02/12/2026; sem registro da cliente. Os itens seguem desmarcados até serem verificados no domínio real.
- [ ] Marca/logotipo/cores aprovados; imagens licenciadas e comprimidas. **[cliente]** logo e paleta aprovadas pelo proprietário; fotos de produto não existem.
- [ ] Textos e preços conferidos pelo cliente; sem placeholders públicos. **[pronto]** sem placeholders no config de produção (testado); **[cliente]** conferência dos preços e premissas (BRIEFING-AJUSTES, F1-11).
- [ ] Menus, categorias, links WhatsApp, número, horário, redes e contatos testados. **[pronto]** menus e WhatsApp (E2E); **[cliente]** horário, entrega, pagamento e redes.
- [ ] Mobile/desktop em 360/390/768/1280/1440px; zoom e teclado. **[pronto]** auditoria mobile e E2E (ver PR do F1-12).
- [ ] SEO: título, descrição, canonical, robots, sitemap, OG, favicon, URLs reais. **[pronto]** canonical, OG, sitemap e robots injetados por `SITE_DOMAIN` e conferidos por `check:cloudflare`; **[proprietário]** domínio real.
- [ ] A11y: contraste, labels, alt, foco e CTA. **[pronto]** axe no E2E; leitor de tela real não testado.
- [ ] HTTPS e domínio validado; redirecionamento `www`/apex se pertinente. **[proprietário]** comprar o domínio, DNS, custom domain e Redirect Rule do `www` (`docs/38`, passos 5 e 6).
- [ ] Preview aprovado por cliente e evidência QA anexada. **[cliente]** aceite declarado pelo proprietário, sem registro da cliente.
- [ ] Smoke test pós-publicação + forma de voltar ao deploy anterior. **[pronto]** roteiro e rollback em `docs/38` (passos 7 e 8); **[proprietário]** executar após o primeiro deploy.
- [ ] Hospedagem. **[pronto]** `build:cloudflare`, `_headers`, `_redirects` e workflow de deploy (só publica com secrets); **[proprietário]** conta Cloudflare, projeto Pages, token, secrets e `SITE_DOMAIN` (`docs/38`, passos 1 a 4).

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
