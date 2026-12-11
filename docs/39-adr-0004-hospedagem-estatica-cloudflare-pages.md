# ADR-0004 — Sites estáticos sem painel na Cloudflare Pages

- **Status:** decidido pelo proprietário no chat da sessão (02/12/2026); implementação em revisão no PR do cartão F1-12.
- **Data:** 2026-12-02
- **Relaciona-se com:** `docs/12-infraestrutura.md` (previa Vercel Pro), ADR-0001 (`docs/21`), `docs/38`.

## Contexto
O site da Lena é 100% estático (export do Next, config em arquivo, sem API nem painel). `docs/12` previa Vercel Pro para a plataforma multi-empresa, com custo fixo mensal e Hobby proibido para uso comercial. Para publicar já e sem custo de hospedagem, o proprietário decidiu usar a Cloudflare Pages (plano gratuito).

## Decisão
- Sites **estáticos sem painel** (F1) são publicados na Cloudflare Pages, via GitHub Actions e `wrangler pages deploy` (direct upload), com domínio próprio da cliente.
- **Exceção ao `docs/12`:** a Vercel Pro continua prevista para a plataforma multi-empresa com SSR e painel (F2 em diante). Esta decisão não a substitui nem a cancela.
- O domínio vem da variável `SITE_DOMAIN` (nunca do repositório); sem ela o build de produção falha.
- O deploy só ocorre com secrets e variável configurados pelo proprietário; rollback pelo painel da Cloudflare.

## Alternativas
1. Vercel Pro: suporte nativo a multi-tenant, mas custo fixo e desnecessário para um site estático.
2. GitHub Pages: já usado nos previews, porém em subcaminho e sem controle de cabeçalhos (CSP, cache) nem redirecionamentos.
3. Self-hosted: mais esforço operacional.

## Consequências
- Custo de hospedagem zero no plano gratuito; CDN e HTTPS incluídos; cabeçalhos e redirecionamentos versionados em `apps/storefront/cloudflare/`.
- Segundo provedor para operar (conta, token e DNS). Lock-in baixo: a saída é uma pasta estática, portável.
- Quando a F2 exigir SSR ou painel, reavaliar por ADR: este caminho não serve para isso.
- Limites e termos do plano gratuito precisam ser revistos antes de depender dele (https://developers.cloudflare.com/pages/platform/limits/).
- Aceite comercial declarado pelo proprietário em 02/12/2026; sem registro da cliente.
