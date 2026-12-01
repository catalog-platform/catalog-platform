# 23 — Estoque: detalhamento e testes de concorrência

## Objetivo
Representar o saldo que o comerciante declara estar disponível, sem prometer reserva automática. Regra: `OnHand >= 0`, `Reserved >= 0`, `Reserved <= OnHand`. Até existir pedidos, `Reserved=0` por padrão.

## Estados públicos
| Condição | Exibição | Ação |
|---|---|---|
| `MadeToOrder` | Sob encomenda | Falar sobre encomenda |
| `Unavailable` | Indisponível | Esconder ou exibir sem encomenda, configuração aprovada |
| `ReadyStock`, não rastreado | Disponibilidade a confirmar | Falar pelo WhatsApp |
| `ReadyStock`, rastreado, disponível > 0 | Disponível (mostrar qtd opcional) | Contatar; não reservar |
| `ReadyStock`, rastreado, disponível = 0 | Esgotado | Não prometer entrega imediata |
| Erro de consulta estoque | Disponibilidade a confirmar | Não usar dado vencido para prometer disponibilidade |

## Operação de ajuste
`POST /api/admin/inventory/adjustments` com item/variante, `delta` inteiro != 0, `reason` obrigatório, `idempotencyKey` e auditoria de usuário.

Fluxo transacional:
1. Autorizar membership do tenant e papel de estoque.
2. Validar item do tenant, modo/rastreio, delta e motivo.
3. Em transação, bloquear/condicionar linha de saldo e verificar resultado >= 0.
4. Registrar movimento antes/depois + chave única de idempotência **na mesma transação**.
5. Commit, invalidar cache/propagar atualização, retornar saldo atual. Se operação já processada com mesma chave, devolver resultado anterior sem repetir delta.

## Concorrência
- Preferir `UPDATE ... SET on_hand = on_hand + @delta WHERE tenant_id=@tid AND item_id=@iid AND on_hand + @delta >= reserved RETURNING on_hand` ou lock explícito de linha com transação adequada; escolher um padrão e testá-lo sob carga real.
- Um `rowVersion`/token de concorrência pode proteger alterações de formulário, mas **não substitui** operação atômica no banco.
- Processo de reconciliação: contagem física → ajuste com motivo e responsável → audit trail imutável.

## Cenários de teste
- Saldo 1: duas baixas de 1 simultâneas → exatamente uma aceita, outra 409.
- Saldo 0: baixa de 1 → 409 sem movimento gravado.
- Retry mesmo `Idempotency-Key` → um movimento.
- Mesma chave com payload diferente → erro explícito de conflito.
- Item da loja A com token da loja B → acesso negado e saldo intacto.
- Ajuste de variante inativa → regra de negócio explícita.
- API timeout após commit → consulta estado/chave evita duplicar baixa.
- Falha de invalidação de cache → não publicar disponibilidade falsa por período indefinido; monitorar.

## Evolução
Na futura inclusão de pedidos, reservar/expirar/liberar estoque com transações e modelo de estado do pedido. Só então falar em 'reservado' ou 'pedido confirmado'.
