# 16 — Backlog priorizado em fatias verticais

Um cartão deve resultar em comportamento demonstrável e testável. IDs são estáveis. Não executar todos em paralelo.

## F0 — Fundação
| ID | História | Dependências | Gate |
|---|---|---|---|
| F0-01 | Criar monorepo e apps storefront/admin, API solução .NET | nenhuma | build dos três |
| F0-02 | Contrato `SiteConfig` validado por schema e fixture de 2 tenants | F0-01 | snapshots não misturam marcas |
| F0-03 | Tokens/componentes base, layout e feedback | F0-01 | visual mobile/desktop |
| F0-04 | CI: lint, testes, build e preview | F0-01 | bloqueia PR com erro |
| F0-05 | ADR + threat model tenancy/domínios | F0-02 | revisão técnica registrada |
| F0-06 | Painel de backlog e GitHub Pages | F0-01 | board filtrável publicado após merge |
| F0-07 | Duas direções de arte autorais | F0-03 | 2 composições distintas, mobile/desktop, aceite |
| F0-08 | Git por cartão, proteção e verificações | F0-01 | commits/push/PR rastreáveis, CI e revisão |

## F1 — Empadas publicável
| ID | História | Dependências | Gate |
|---|---|---|---|
| F1-01 | Receber briefing, marca e imagens reais aprovadas | — | aceite comercial |
| F1-02 | Home e hero originais com CTA contato | F0-03, F1-01 | mobile, desktop, a11y |
| F1-03 | Cardápio por categorias com busca e cards | F0-02, F1-01 | categorias/filtro/páginas E2E |
| F1-04 | Sobre, FAQ e Contato | F1-01 | canais/horários verificados |
| F1-05 | SEO, meta compartilhamento, sitemap, robots e canonical | F1-02..04 | URLs públicas e prévias |
| F1-06 | Teste completo, preview de aprovação e go-live | anteriores | checklist de F1 assinado |
| F1-07 | Crítica visual anti-template genérico | F1-02..04 | rubrica >=13/16, sem zero, prints e aceite |

## F2 — Conteúdo gerenciável
| ID | História | Dependências | Gate |
|---|---|---|---|
| F2-01 | Tenant, membership, auth e middleware de autorização | F0-05 | casos cross-tenant |
| F2-02 | PostgreSQL, migrations, constraints, seeds de teste | F2-01 | Testcontainers/rollback |
| F2-03 | CRUD de categorias com validação e audit trail | F2-02 | unit+integration+UI |
| F2-04 | CRUD produtos/relacionamento N:N/preço | F2-03 | isolamento e preço |
| F2-05 | Upload/asset e branding/conteúdo editáveis | F2-01 | upload seguro, preview |
| F2-06 | Migrar arquivo fixo para DB e habilitar por flag | F2-03..05 | reconciliação e rollback |
| F2-07 | QA de gerenciamento e publicação | anteriores | regressão F1 + F2 |

## F3 — Estoque
| ID | História | Dependências | Gate |
|---|---|---|---|
| F3-01 | Balance/movimentos e migração aditiva | F2-04 | constraints, integração |
| F3-02 | Ajuste atômico/idempotente + motivo e auditoria | F3-01 | concorrência, saldo não negativo |
| F3-03 | UI de estoque, estados/erros, histórico | F3-02 | QA desktop/mobile |
| F3-04 | Vitrine 'Esgotado' / 'Sob encomenda' e cache | F3-02 | refresh e degradação segura |
| F3-05 | Restore drill e release seguro | F3-01..04 | checklist F3 |

## F4 — Novos clientes
| ID | História | Dependências | Gate |
|---|---|---|---|
| F4-01 | Onboarding de segundo tenant sem fork | F2-07 | teste fim a fim |
| F4-02 | Workflow de domínio e HTTPS com verificação | F4-01 | domínio conhecido/desconhecido |
| F4-03 | Telemetria e suporte por tenant | F4-01 | incidente simulado |
| F4-04 | Criar kit replicável de implantação/briefing | F4-01..03 | segundo cliente piloto |

## Ordem crítica
`F0 → F1 → F2 → F3` é a linha principal. Uma parte de `F4` (modelo/domain routing) começa em F0, mas self-service permanece fora até o sistema estar estável. Todo cartão precisa seguir `templates/TASK_TEMPLATE.md`.

## Página de acompanhamento
Abrir `backlog/index.html` por servidor HTTP. Fonte versionada: `backlog/data.json`, com estado por tarefa e evidências. Atualizações só chegam à página publicada após merge/deploy; consultar `docs/29-painel-backlog.md`.
