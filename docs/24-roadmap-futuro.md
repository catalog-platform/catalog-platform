# 24 — Melhorias futuras que não devem bloquear o MVP

## Produtos/negócios
- Variantes de empadas (tamanho, massa, sabor, combo) e estoque por SKU; fotos específicas por variante.
- Promoções, combos, disponibilidade por dia/horário, prazo de preparo e feriados.
- Carrinho para **solicitação de orçamento por WhatsApp** — deixar claro que não confirma nem reserva.
- Sistema de pedidos, retirada/delivery, slots de produção e confirmação de venda; exige novo fluxo de estoque.
- PIX, cartão, gateway, fiscal/nota e cancelamentos apenas após discovery jurídico/comercial/técnico.
- Templates temáticos por segmento, sem permitir scripts arbitrários.
- PWA/offline para admin somente após regras de sincronização e conflitos definidas.
- Relatórios por produto/vendas somente se existirem eventos confiáveis de pedido/venda.

## Plataforma/SaaS
- Painel plataforma: criar/arquivar tenants, convidar responsáveis, configurar domínios verificados, quotas e auditoria.
- Subdomínio automático `{slug}.sua-plataforma.com.br`, custom domains, gerenciamento de DNS, suporte e faturamento.
- Biblioteca de seções componíveis, revisão de conteúdo e publicação programada.
- Limites por tenant para storage/bandwidth/uploads e custos por loja.
- Separação de dados para clientes grandes se necessário, com roteiro de migração.

## Alertas de armadilhas
- Formulário sem LGPD, mensagens sem UX, backup sem restore test, hostname sem verificação, SEO duplicado, limite do provedor desconhecido, estoque anunciado sem venda integrada, conteúdo cross-tenant em cache e personalização por fork do código.
