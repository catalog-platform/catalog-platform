# 12 — Hospedagem, custos e separação de ambientes

> Recomendações verificadas em 12/11/2026; preços e limites variam e precisam ser revistos antes da contratação. Não há provisionamento realizado por esta documentação.

> **Exceção (02/12/2026, ADR-0004, `docs/39`):** sites estáticos sem painel, como o da Lena na F1, são publicados na **Cloudflare Pages** (grátis), passo a passo em `docs/38`. A Vercel Pro abaixo segue prevista para a plataforma multi-empresa com SSR e painel.

## Proposta inicial
| Camada | Destino | Motivo/atenção |
|---|---|---|
| Site público Next.js | **Vercel Pro** | suporte a multi-tenant, SSL e domínios customizados; custo fixo base + uso |
| Admin React | **Vercel** | deploy isolado; pode compartilhar equipe/conta com site |
| API .NET 10 | **Fly.io** | Docker, deploy e escalabilidade; calcular RAM, CPU, rede e número de máquinas |
| PostgreSQL | **Neon** plano com proteção adequada | separar staging/prod, backups/PITR; plano gratuito não é estratégia de SLA |
| Fotos/banners | **Cloudflare R2** | object storage e CDN; subir via assinatura segura; regras de CORS/custos |
| DNS | cliente no provedor que desejar | domínio pertence ao cliente; configurar conforme Vercel solicitar |
| CI/CD | GitHub Actions | build/test/release protegido por ambientes e approvals |
| Monitoramento | Sentry (front) e logs/alertas API | rastrear falhas e impacto por tenant |

## Custos públicos de referência
- Vercel Pro: a partir de **US$20/mês**, cobrança adicional por uso; Hobby proíbe uso comercial.
- Fly.io: cobrança por máquina ligada, CPU/RAM/região/tráfego. O valor depende da configuração real.
- R2 Standard: **10 GB-mês** gratuitos, **1 milhão** de operações Class A e **10 milhões** Class B gratuitas/mês; cobrança acima dos limites e condições do provedor.
- Neon: free existe para desenvolvimento, mas avaliar plano pago, retenção/recuperação e limites para produção. Não usar o free como única proteção para dados operacionais.
- Domínio `.com.br`: custo anual e renovação do registro são à parte, a cargo de quem detém o domínio.

## Ambientes e segredos
- Local: DB em container, fixture de dois tenants.
- Preview por PR: URL efêmera, dados fictícios, sem integração com produção.
- Staging: app, API, DB, R2 e chaves isolados; migrações e testes antes do release.
- Produção: ambiente protegido, branches/review required, secrets próprios, domínios aprovados, backups verificados.
- Nunca usar o mesmo banco/bucket de staging e produção.

## Custos e continuidade
- Definir owner de faturamento e alertas de consumo 50/80/100%, gasto limite quando aplicável.
- Custo de Vercel, API, banco, storage, monitoramento, domínio, backup e egress somam; não apresentar orçamento fechado sem estimativa de tráfego/recursos.
- Estratégia alternativa a avaliar se custos ou lock-in aumentarem: hospedagem do Next.js self-hosted, exigindo esforço adicional em cache, roteamento e SSL.

## Fontes
- https://vercel.com/pricing
- https://vercel.com/for/platforms
- https://vercel.com/docs/limits/fair-use-guidelines
- https://fly.io/pricing/
- https://neon.com/pricing
- https://developers.cloudflare.com/r2/pricing/
- https://dotnet.microsoft.com/en-us/platform/support/policy
