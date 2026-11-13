# 34 — Threat model: tenancy e domínios (F0-05)

**Status:** proposta, sujeita a revisão técnica independente e aprovação humana.
**Escopo:** resolução de tenant por hostname, isolamento de dados entre lojas, cache, uploads e onboarding de domínios. Decisão correspondente: ADR-0002 em `docs/21-adr-inicial.md`. Base: `docs/05-multitenancy-dominios.md` e `docs/11-seguranca-lgpd.md`.

Na F1 não há API nem banco: o risco concreto é o storefront servir configuração ou domínio errado. As demais ameaças valem como requisito de projeto para F2–F4 e viram testes quando o código existir.

## Ativos
| Ativo | Por que importa |
|---|---|
| Dados do catálogo de cada loja (produtos, preços, estoque) | Alteração ou vazamento cruzado afeta o negócio do cliente |
| Mapeamento hostname → tenant | Erro serve a loja errada ou habilita takeover |
| Credenciais e sessões de operadores e clientes | Acesso administrativo |
| Uploads de mídia | Execução de conteúdo malicioso, vazamento de objetos privados |
| Cache de HTML e de consultas | Mistura de dados entre lojas |
| Dados pessoais (contatos, membros) | LGPD |

## Fronteiras de confiança
1. Navegador do visitante → storefront (hostname e cabeçalhos **não confiáveis**).
2. Storefront → API (o contexto de tenant é montado no servidor, nunca vem de um campo livre do cliente).
3. Painel admin → API (tenant vem da membership autenticada).
4. API → PostgreSQL e armazenamento de objetos.
5. Plataforma → provedores de domínio, DNS e TLS.

## Ameaças e controles (STRIDE aplicado)
| # | Ameaça | Categoria | Controle exigido | Teste que prova |
|---|---|---|---|---|
| T1 | `Host` desconhecido cai em loja padrão (fallback para empadas) | Spoofing / Info disclosure | Host só resolve se `TenantDomain.Status=Verified`; sem fallback: 404 seguro | E2E: Host desconhecido → 404 sem dados de tenant |
| T2 | `X-Forwarded-Host` forjado por cliente | Spoofing | Ignorar cabeçalhos de encaminhamento que não venham da camada confiável do provedor | Integração: header forjado não muda o tenant |
| T3 | Variação de Host (maiúsculas, porta, ponto final, IDN/punycode) contorna a lista ou duplica cache | Spoofing / Tampering | Normalizar antes de resolver e antes de compor chave de cache | Unidade: tabela de variações → mesmo tenant ou rejeição |
| T4 | Usuário da loja A lê ou altera recurso da loja B por ID (BOLA) | Elevation / Info disclosure | Toda consulta e comando escopados por `TenantId` da membership; ID de URL consultado junto ao tenant; FK composta quando possível | Unidade, integração e E2E (matriz do doc 10) |
| T5 | Cliente envia `tenantId` no corpo e é aceito | Tampering | Ignorar `tenantId` do corpo; tenant só do contexto autenticado | Integração: corpo com outro tenantId não altera escopo |
| T6 | Cache serve página ou consulta de outro tenant | Info disclosure | Chave de cache sempre com `TenantId` + hostname + versão de publicação; proibido tag global de loja | Integração: dois tenants com mesmo slug não se misturam |
| T7 | Takeover de domínio (DNS aponta antes da verificação; domínio removido segue ativo) | Spoofing | Registro `Pending` até comprovar controle de domínio, rota e HTTPS; remoção revoga em fluxo auditado | Procedimento manual F1; automatizado em F4 |
| T8 | Operador de tenant mapeia domínio de terceiro | Elevation | Prova de controle obrigatória; apenas operador da plataforma habilita na F1 | Integração: mapeamento sem verificação é recusado |
| T9 | Upload malicioso (MIME falso, imagem gigante, SVG com script) | Tampering / DoS | Validar assinatura real, limite de bytes e pixels, reprocessar, nome aleatório, objeto privado até validado | Unidade e integração (matriz do doc 10) |
| T10 | Caminho de upload de uma loja acessível por outra | Info disclosure | Prefixo por tenant no armazenamento e URLs assinadas com escopo | Integração |
| T11 | Enumeração de IDs e de tenants por mensagens de erro | Info disclosure | Resposta idêntica para "não existe" e "sem permissão"; `ProblemDetails` sem detalhe técnico | Integração |
| T12 | Falha TLS ou expiração expõe tráfego ou derruba a loja | DoS / Info disclosure | Monitorar certificados; HTTPS obrigatório; redirecionamento canônico apex/www | Smoke pós-deploy |
| T13 | Logs com PII, tokens ou conteúdo de formulário | Info disclosure | Log estruturado só com `tenantId` não pessoal e `traceId`; revisão em PR | Revisão e teste de log |
| T14 | Conteúdo de demonstração publicado como real | Repudiation / dano comercial | Já implementado no F0-01: `CATALOG_ENV` falha fechado e `publishErrors` bloqueiam demo, placeholders e imagens remotas | Testes de `load.ts` e CI com build de produção que deve falhar |
| T15 | Defesa só na aplicação falha silenciosamente | Elevation | Avaliar RLS no PostgreSQL como defesa adicional, só após testar contexto com pool de conexões | Integração com Testcontainers (F2) |

## Casos adversos obrigatórios (para a suíte de F2–F4)
Cobrem os já listados em `docs/05` e acrescentam: Host duplicado ou com múltiplas entradas, Host com caracteres de controle, tenant suspenso com cache ainda quente, domínio removido com cache quente, dois tenants com mesmo slug e produto, tentativa de apontar CNAME de domínio alheio, requisição concorrente que muda o domínio primário.

## Riscos residuais aceitos nesta fase
- F1 sem API: sem autenticação a proteger; o domínio é configurado manualmente pelo operador. Risco: erro humano no mapeamento. Mitigação: checklist de go-live (`docs/19-go-live.md`) e verificação do canonical.
- Dependência de provedor (Vercel) para domínios e TLS; revisão prevista no ADR-0001.

## Pendências que dependem de decisão humana
- Quem é o operador autorizado a habilitar domínios.
- Política de retenção de logs.
- Adoção de RLS (T15).
