# 05 — Multi-tenancy, roteamento por domínio e isolamento

## Modelo
**Banco compartilhado com `TenantId` obrigatório** em todas as tabelas de negócio. Não começar com um banco por cliente. Se surgir requisito de isolamento regulatório, considerar migração seletiva. Identidades globais ficam em tabela específica e vinculadas por `TenantMembership`.

## Resolução de hostname
1. Receber `Host` de uma requisição pelo domínio configurado na plataforma; normalizar (`lowercase`, sem porta, IDNA/punycode quando cabível, remover ponto final).
2. Validar contra lista de domínios configurados e confirmados pela plataforma; **não** confiar em `X-Forwarded-Host` arbitrário de navegador.
3. Resolver registro `TenantDomain(Hostname, TenantId, Status=Verified)`, buscar tenant ativo.
4. Se não encontrado ou suspenso, responder com página segura `404/503` conforme política; **nunca** fallback para empadas.
5. Estabelecer contexto confiável no server-side; todas as buscas posteriores escopadas pelo TenantId.
6. URLs canônicas e metadados precisam corresponder ao domínio primário daquele cliente.

**Next.js 16:** roteamento inicial pode ser feito via `proxy.ts` (nome atual da funcionalidade antes chamada Middleware), mantendo autorização e verificações sensíveis no backend. Resolver host com cache curto separado por hostname/estado, sem buscar bancos de forma pesada no proxy.

## Operações administrativas
- Cliente é determinado por membership autenticada, não pelo campo `TenantId` livre no corpo da requisição.
- Id na URL (`products/{id}`) sempre consultado junto ao tenant autorizado. A verificação vale para leitura, gravação, upload, busca e exportação.
- Para recursos públicos, servidor pode repassar identificador interno resolvido; API valida origem/fluxo conforme desenho e nunca considera um header público prova de autorização.
- Índices únicos compostos (`TenantId`, `Slug`); FKs compostas nos relacionamentos que permitirem evitar cross-tenant no banco.
- Row Level Security do PostgreSQL pode ser defesa adicional após testes robustos de contexto/connection pool, mas não substitui autorização da aplicação.

## Domínio próprio — onboarding
1. Cliente comprova controle do domínio; operador registra hostname como `Pending`.
2. Plataforma registra domínio na Vercel pelo painel/API; fornecer instruções de DNS **obtidas do provedor** (não inventar valores A/CNAME).
3. Cliente configura registros DNS e, se exigido, TXT de verificação.
4. Plataforma verifica propriedade + rota + HTTPS e só então marca `Verified` e habilita o hostname.
5. Escolher domínio canônico; configurar `www`/apex e redirects para não duplicar SEO.
6. Registrar quem alterou, quando, evidências e como reverter. Nunca mudar DNS do cliente sem autorização.

## Casos adversos obrigatórios
- `Host` desconhecido; `Host` com maiúsculas/porta; domínio de outro tenant; cliente suspenso; domínio com DNS apontando antes de verificar; expiração/falha TLS; remoção de domínio; tentativa de takeover; cache com tenant trocado; usuário autorizado na loja A tentando alterar produto da B.

## Decisão de operação
No primeiro lançamento, domínio pode ser configurado manualmente no provedor. A API de autoatendimento e automação de onboarding ficam em F4. O desenho de tabelas e roteamento deve nascer pronto.

## Referências
- https://vercel.com/for/platforms
- https://vercel.com/docs/domains/working-with-domains/add-a-domain
- https://nextjs.org/docs/app/getting-started/proxy
