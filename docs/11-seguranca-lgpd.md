# 11 — Segurança, proteção de dados e requisitos regulatórios

## Riscos prioritários
- Cross-tenant e BOLA: não aceitar acesso a recursos por ID sem checar tenant e papel; testes adversariais obrigatórios.
- Auth/RBAC: sessões com cookies HttpOnly/Secure/SameSite quando aplicável, CSRF para mutações baseadas em cookie, expiração/renovação, MFA para operadores da plataforma recomendado.
- Upload: MIME real e assinatura, limite de bytes/pixels, reprocessamento em formato seguro, nome aleatório, antivírus/scan conforme risco, rate limit, objeto inicialmente privado até validado.
- Infra: HTTPS, CORS restrito, CSP e headers de segurança, proteção contra enumeração, brute force, SSRF e injeção.
- Segredos: cofre do provedor, mínimo privilégio, rotação, chaves separadas por ambiente, acesso auditado.
- Dependências: alertas e atualizações, SAST, SCA, IaC scan no pipeline; revisão de licenças de fontes/imagens.

## LGPD
- Separar responsabilidades contratuais entre plataforma e cliente quanto a dados pessoais e atendimento de solicitações de titulares.
- Coletar apenas o necessário. Na F1, preferir links de WhatsApp sem guardar dados de visitantes. Se adicionar formulário, definir base legal, finalidade, retenção e consentimentos quando exigíveis.
- Política de privacidade, dados de contato e canal para solicitação; cookies analíticos/marketing só após decisão jurídica e configuração conforme finalidade.
- Logs sem conteúdo de formulários, credenciais, tokens nem dados de pagamento; política de retenção/exclusão documentada.
- Backup de dados pessoais deve respeitar retenção e tratamento de exclusões sob estratégia adequada.

## Domínios e DNS
Somente permitir registro após prova de controle; não habilitar hosts apenas pelo header ou nome digitado. Desconectar domínio com processo seguro. Administrador de tenant não pode mapear domínio de terceiros sem validação.

## Alimentos / empadas
Mostrar descrições verdadeiras. Disponibilizar campos para ingredientes, alergênicos, unidade/peso e orientação de conservação quando pertinente. Obrigações de rotulagem, fiscalização sanitária e comércio de alimentos dependem do produto/forma de venda e devem ser conferidas com o responsável e profissionais locais. O sistema **não** atesta conformidade sanitária.

## Checklist de ameaça por feature
- O usuário pode alterar `tenantId`, `id`, `role` ou `host` e alcançar outro cliente?
- Upload executa código ou revela endereço de objeto privado?
- Mudança pode ser repetida e causar duplicidade?
- Logs/erros expõem PII, SQL, tokens ou path?
- Falha de cache mostra dados do tenant anterior?
- Usuário sem permissão consegue consultar listagem/export?

## Fontes oficiais
- OWASP API Top 10: https://api-security.owasp.org/editions/2023/en/0x11-t10/
- ANPD segurança de pequeno porte: https://www.gov.br/anpd/pt-br/centrais-de-conteudo/materiais-educativos-e-publicacoes/guia-orientativo-sobre-seguranca-da-informacao-para-agentes-de-tratamento-de-pequeno-porte
- Anvisa rotulagem: https://www.gov.br/anvisa/pt-br/assuntos/alimentos/rotulagem
