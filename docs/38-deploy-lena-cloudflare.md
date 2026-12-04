# 38 — Deploy do site da Lena na Cloudflare Pages (passo a passo do proprietário)

> Decisão do proprietário em 02/12/2026: hospedar o site estático da Lena na Cloudflare Pages (plano gratuito). Registro: `docs/39-adr-0004-hospedagem-estatica-cloudflare-pages.md`.
> **Aceite comercial declarado pelo proprietário em 02/12/2026; sem registro da cliente.** O repositório não guarda nenhum registro de aprovação da cliente.
> Nada aqui foi executado na Cloudflare: conta, projeto, token, domínio e deploy ainda não existem. A lista abaixo é o que falta.

## O que já está pronto no repositório
- `clients/empadas/site-config.production.json` (gerado do demo + `site-config.production.overrides.json`; o demo continua alimentando os previews).
- `npm run build:cloudflare` (raiz do domínio, `CATALOG_ENV=production`) e `npm run check:cloudflare` (confere canonical, robots, sitemap, indexação, CSP, 404 e ausência de requisição externa).
- `_headers` e `_redirects` copiados para a saída (`apps/storefront/cloudflare/`).
- Workflow `.github/workflows/deploy-lena-cloudflare.yml`: só publica quando os secrets e a variável abaixo existem; sem eles, termina com sucesso e a mensagem "deploy não configurado".

## O que falta e só o proprietário pode fazer
Mínimo para publicar no endereço de teste `https://<projeto>.pages.dev` (sem domínio): passos 1 a 4, com `SITE_DOMAIN` provisório igual a esse endereço. Para o domínio da cliente: passos 5 e 6 (o `SITE_DOMAIN` passa a ser o domínio e o site é publicado de novo).

### 1. Conta Cloudflare e projeto Pages
1. Crie a conta em https://dash.cloudflare.com (e-mail do proprietário; ative a verificação em duas etapas).
2. Anote o **Account ID** (painel, página inicial da conta, coluna da direita).
3. Workers & Pages, Create, Pages, **Direct Upload** (não conecte o Git: o GitHub Actions envia os arquivos). Nome do projeto: `lena-empadas` (se usar outro nome, defina a variável `CLOUDFLARE_PAGES_PROJECT` no passo 3). Envie qualquer arquivo para concluir a criação; o primeiro deploy real vem do workflow.

### 2. Token de API com o mínimo de permissões
My Profile, API Tokens, Create Token, Custom token:
- Permissão: **Account, Cloudflare Pages, Edit**. Nenhuma outra.
- Account Resources: somente a conta da Lena. Sem restrição de zona. Defina validade se quiser.
- Copie o token uma vez; ele nunca vai para o repositório, chat ou documento.

### 3. Secrets e variáveis no GitHub
Repositório, Settings, Secrets and variables, Actions:
- Secrets: `CLOUDFLARE_API_TOKEN` (passo 2) e `CLOUDFLARE_ACCOUNT_ID` (passo 1).
- Variables: `SITE_DOMAIN` = endereço final com https, **sem barra final** (ex.: `https://nomedocliente.com.br`; enquanto não houver domínio, o endereço `https://<projeto>.pages.dev` que a Cloudflare mostrar para o projeto). Opcional: `CLOUDFLARE_PAGES_PROJECT` se o nome não for `lena-empadas`.
- Sem qualquer um dos três itens obrigatórios o workflow não publica (e não falha).
- Os secrets ficam **no nível do repositório** (o job `gate` precisa vê-los para decidir) e só aparecem no passo `gate` e no passo de publicação; instalação, testes e build rodam sem o token.
- **Recomendado:** exigir aprovação manual para publicar. O job de deploy usa o GitHub Environment `producao-lena`: Settings, Environments, New environment `producao-lena`, marque **Required reviewers** (o proprietário) e, em **Deployment branches**, restrinja o Environment à branch `main` ("Selected branches", regra `main`), para que nenhuma outra branch consiga publicar. Sem essa proteção o Environment não bloqueia nada; com ela, cada deploy (manual ou por push na `main`) espera o seu "Approve". Quando o workflow está "não configurado" o job de deploy nem é criado, então não pede aprovação.

### 4. Primeiro deploy
Actions, "Deploy Lena na Cloudflare Pages", Run workflow (branch `main`). O workflow roda a conferência da config, tsc, eslint, vitest, o build de produção e `check:cloudflare` antes de publicar. Depois disso, pushes na `main` que mexem em `apps/storefront`, `clients/empadas` ou no workflow publicam sozinhos (decisão do proprietário ao configurar os secrets).

### 5. Domínio .com.br (Registro.br) e DNS
1. Registre o domínio em https://registro.br com **titularidade da cliente** (CPF/CNPJ dela; `docs/12`). O custo anual e a renovação são da titular. Não registre no nome do desenvolvedor.
2. Recomendado: na Cloudflare, Add a site, informe o domínio, plano Free; a Cloudflare mostra 2 nameservers; no Registro.br, altere os servidores DNS do domínio para esses 2 (a propagação pode levar horas).
   - Alternativa sem delegar: manter o DNS no Registro.br e criar um `CNAME` do `www` para `<projeto>.pages.dev`. O domínio sem `www` (apex) não aceita CNAME no Registro.br, então o apex só funciona com DNS na Cloudflare. Por isso a delegação é a recomendada.
3. Não existe domínio, e-mail, endereço ou CNPJ definido neste repositório: nada disso foi inventado.

### 6. Domínio custom no Pages, www, apex e HTTPS
1. Projeto Pages, Custom domains, Set up a custom domain: o domínio principal (apex) e depois o `www`. Com DNS na Cloudflare os registros são criados automaticamente.
2. **Escolha adotada: o apex é o endereço principal; `www` redireciona para o apex.** O `_redirects` do Pages só aceita caminhos, não hosts (fonte: documentação da Cloudflare), então crie uma Redirect Rule: Rules, Redirect Rules, Create, "hostname equals `www.<dominio>`", Dynamic, expressão `concat("https://<dominio>", http.request.uri.path)`, 301, preservando a query string.
3. HTTPS: o certificado é emitido automaticamente (SSL/TLS no modo Full (strict)); ative "Always Use HTTPS" em SSL/TLS, Edge Certificates.
4. Altere a variável `SITE_DOMAIN` para `https://<dominio>` e rode o workflow de novo (canonical, sitemap e robots passam a apontar para o domínio). O `*.pages.dev` recebe `X-Robots-Tag: noindex` para não competir nos buscadores.

### 7. Smoke test (depois de cada deploy importante)
No domínio final, no celular e no computador:
1. `/`, `/cardapio/`, `/encomendar/`, `/contato/` abrem sem erro, com logo e fontes.
2. `/cardapio` (sem barra) vai para `/cardapio/`; uma URL inventada (`/xyz/`) mostra a página 404.
3. `/robots.txt` mostra `Allow: /` e `Sitemap: https://<dominio>/sitemap.xml`; `/sitemap.xml` lista 4 URLs do domínio.
4. Código-fonte da home: `<link rel="canonical" href="https://<dominio>/">`, sem `noindex`; sem a faixa "Demonstração".
5. Cardápio: Quiches, Tortas doces, Empadas e Salgados com os preços do cardápio de fim de ano; Salgados e Banoffe sem peso, descrição e foto (esperado).
6. Montar uma encomenda e tocar em enviar abre o WhatsApp (`wa.me`) com a mensagem; o número é o do config, **(47) 98820-2888**: confirme com a Lena que é o WhatsApp certo, testando no celular (a mensagem chega e a conversa abre).
7. `https://www.<dominio>` redireciona ao apex; cadeado de HTTPS presente.
8. Cabeçalhos: DevTools, Rede, `/`: `Content-Security-Policy` e `X-Content-Type-Options` presentes; console sem erros.

### 8. Rollback
Cloudflare, Workers & Pages, projeto, Deployments: no deploy anterior bom, menu ⋯, **Rollback to this deployment**. É imediato e não mexe no GitHub. Depois corrija na `main` por PR (nunca force-push) e publique de novo. Faça o smoke test após o rollback.

### 9. Pós go-live
- Google Search Console: adicione a propriedade do domínio (verificação por DNS na Cloudflare) e envie `https://<dominio>/sitemap.xml`.
- Monitoramento básico: um monitor gratuito de disponibilidade em `/` e `/cardapio/` (ex.: UptimeRobot); Cloudflare Web Analytics (sem cookies) é opcional.
- Quando mudar o cardápio: edite `clients/empadas/site-config.example.json` (fonte única do catálogo), rode `npm run gen:production-config`, abra PR e mescle na `main`; o deploy é automático. Preço, sabor e regra só mudam com confirmação da cliente.
- Imagem de compartilhamento (`seo.shareImageUrl`): quando houver arte autorizada em JPG ou PNG 1200x630; sem ela, o WhatsApp usa a logo.

## Padrões não confirmados pela cliente — decisão do proprietário
O site de produção mantém estes padrões do demo. **Nenhum é dado confirmado pela cliente**; ficam por decisão do proprietário (aceite comercial declarado pelo proprietário em 02/12/2026; sem registro da cliente) e devem ser confirmados ou trocados:
- Opções **Retirada** e **Entrega** do montador de encomenda (com campo de endereço na entrega).
- **Horários de 08:00 a 20:00, de 30 em 30 minutos**, oferecidos no montador.
- **Sem encomendas para segunda e quinta** (decisão do proprietário em 03/12/2026): o montador recusa essas datas e sugere o próximo dia válido. Confirme com a Lena se o dia de retirada/entrega também é só nos outros dias.
- **Coquetel "acima de 50 unidades"**: a confirmar se é "acima de" ou "a partir de"; hoje é só aviso.
- **"Pagamento: combinado na conversa"** (a forma de pagamento não foi informada).
- **Cardápio sem data de validade** (a cliente não informou até quando vale o cardápio de fim de ano).
- Tagline "Sai do forno. Entra na caixa." (reaproveita o título já existente no site).

Sem dado e por isso não exibidos: horário de atendimento, regras de entrega, endereço, pagamento, Instagram. Salgados e Banoffe seguem sem peso, descrição e foto. Detalhes e demais premissas: `clients/empadas/BRIEFING-AJUSTES-2026-11.md` e cartão F1-11.

## Melhorias futuras (não implementadas)
- `og:image` e favicon em PNG/ICO: o WebP (logo atual) não é garantido no WhatsApp e em navegadores antigos.
- CSP com hashes dos scripts inline, para retirar o `'unsafe-inline'` de `script-src`.
- Foto de compartilhamento 1200x630 JPG/PNG autorizada (`seo.shareImageUrl`).

## Limites e riscos
- CSP com `'unsafe-inline'` em script e estilo (exigência do HTML exportado do Next); sem terceiros e sem entrada de usuário renderizada.
- Não validado em Safari/iOS real nem com leitor de tela real; deploy na Cloudflare, token e domínio ainda não exercitados.
- Plano gratuito: limites e termos da Cloudflare mudam; revisar antes de depender dele (fontes em `docs/39`).
