# 26 — Primeira execução e ordem prática para não atrasar o site das empadas

## Estratégia de custo e prazo

- **F0/F1:** publicar somente o storefront Next.js na Vercel Pro, com fotos autorizadas no repositório `public/` otimizadas e `SiteConfig` validado. Não subir API, Neon ou Fly.io só por estarem previstos no desenho.
- **F2:** introduzir API .NET no Fly.io, PostgreSQL Neon e R2 para mídias editáveis. Garantir migração idempotente dos produtos locais.
- **F3:** habilitar entidades e operações de estoque; elevar proteção de backup/PITR para metas operacionais reais.
- **F4:** automatizar domínios/novos tenants. Antes disso, entrada de cliente com processo manual e verificado.

## Primeira rodada de implementação

**Rodada 1 (F0):** layout-base, `SiteConfig` tipado, dois tenants dummy, lint/build/testes, preview. Não depende da marca do casal.

**Rodada 2 (F1-01/F1-02):** receber logo, cor, fotos, narrativa e preparar hero e Home. Placeholder só no preview não indexado.

**Rodada 3 (F1-03/F1-04):** cardápio e categorias, CTAs e contato, mobile-first e mensagens coerentes com vendas por WhatsApp.

**Rodada 4 (F1-05/F1-06):** SEO, acessibilidade, testes de regressão, aprovação de conteúdo e publicação. F1 só é concluída após aceite do cliente e smoke real.

## Dependências críticas

| Item | Depende de | Sem esse dado |
|---|---|---|
| Hero com logo real | nome/logo/fotos aprovadas | mostrar preview, não publicar dado fictício |
| Catálogo real | categorias/produtos/preços/unidades | publicar apenas o conteúdo confirmado ou bloquear |
| Botão WhatsApp | número e autorização | não exibir CTA inválido |
| Endereço/mapa | ponto real de atendimento e autorização | ocultar mapa |
| Domínio próprio | propriedade/DNS/SSL verificados | usar URL de preview enquanto prepara |

## Primeiro PR sugerido

`F0-01` + base de `F0-02` com `SiteConfig` type-safe, um componente genérico de Header e Hero, duas lojas de demonstração, testes para alternância e README de execução. Segundo PR desenvolve o kit visual F0-03; terceiro PR pipeline e QA. Evitar um PR gigantesco que misture 20 tecnologias.

## Comando de partida para agentes

Utilizar `PROMPT-MESTRE-CLAUDE.md` e `CLAUDE.md` após inicializar o repositório. O Claude Code encontra as skills em `.claude/skills/` e os especialistas em `.claude/agents/`. Para cada cartão, seguir `docs/30-git-commits-entregas.md`, validar design e atualizar o painel.
