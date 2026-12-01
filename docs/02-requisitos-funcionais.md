# 02 — Requisitos funcionais e não funcionais

## Funcionais por entrega
| ID | Necessidade | Fase |
|---|---|---|
| RF-01 | Renderizar site com nome, logo, paleta, textos e fotos da loja | F1 |
| RF-02 | Mostrar hero, categorias, cards, sobre, contato e rodapé | F1 |
| RF-03 | Filtrar categoria e pesquisar nome/descrição acessivelmente | F1 |
| RF-04 | Mostrar preço BRL, imagem, descrição e canal de interesse | F1 |
| RF-05 | Conteúdo indexável, metadados e URLs compartilháveis | F1 |
| RF-06 | Autenticar usuários e autorizar por tenant/papel | F2 |
| RF-07 | CRUD categorias com nome, slug, ordem e estado | F2 |
| RF-08 | CRUD produtos com categorias N:N, fotos, preço e estado | F2 |
| RF-09 | Editar tema e conteúdos permitidos no painel | F2 |
| RF-10 | Registrar audit trail das alterações críticas | F2 |
| RF-11 | Quantidade de estoque e movimentações auditáveis | F3 |
| RF-12 | Mostrar 'Esgotado' sem prometer disponibilidade | F3 |
| RF-13 | Vincular domínio próprio verificado ao tenant | F4 (manual antes) |
| RF-14 | Operar segundo tenant sem novo deploy nem cópia de app | F4 |

## Não funcionais
| ID | Regra mensurável |
|---|---|
| RNF-01 | Frontend mobile-first; suportar 360/390/768/1280/1440px sem scroll horizontal inesperado |
| RNF-02 | Acessibilidade visando WCAG 2.2 AA nas rotas públicas e administrativas |
| RNF-03 | Todos os casos de sucesso, validação, vazio e erro têm feedback claro |
| RNF-04 | Nenhuma rota admin acessível sem sessão e autorização de tenant |
| RNF-05 | Mudanças críticas passam por testes de unidade, integração e E2E |
| RNF-06 | Segredos protegidos; HTTPS; upload restrito; retenção de logs sem dados desnecessários |
| RNF-07 | Usar política de cache que nunca mistura tenants e não promete estoque incorreto |
| RNF-08 | Histórico de deploy, health checks, rollback e recuperação documentados |
| RNF-09 | Erros têm código estável, status adequado e identificador para suporte |
| RNF-10 | Domínio desconhecido apresenta página segura, nunca site de outro tenant |

## Performance (alvos, não garantias)
- LCP público p75 <= 2,5s e CLS <= 0,1 em medições reais, quando houver tráfego representativo.
- Resposta do catálogo p95 a definir após baseline; endpoint de saúde monitorado.
- Bundle responsivo, formatos modernos de imagem, lazy loading e fontes otimizadas.
