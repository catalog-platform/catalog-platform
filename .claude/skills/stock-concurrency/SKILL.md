---
name: stock-concurrency
description: Proteger ajustes de estoque contra concorrência, retry e valores inconsistentes.
---
# Skill — Estoque Atômico

## Ativar quando
Movimentos, baixas, entrada, reservas futuras, atualização de disponibilidade, cache de estoque.

## Sequência
1. Definir item vendável (produto ou variante) e `TenantId` autorizado.
2. Modelar invariantes `OnHand >= Reserved >= 0`.
3. Fazer ajuste e registro de movimento **na mesma transação**, com chave idempotente.
4. Preferir update condicional ou lock de linha em PostgreSQL; evitar read-modify-write fora de transação.
5. Testar 2, 10 e 50 requisições concorrentes contra mesmo saldo.
6. Validar retorno em timeout/retry, erro 409 e histórico sem duplicidade.
7. Verificar cache público, modo sob encomenda e que o WhatsApp não reserva estoque.

## Testes bloqueadores
Saldo 1 recebe 2 baixas simultâneas -> uma aceita. Retry mesma chave -> sem movimento duplicado. Tenant B não baixa saldo A. API indisponível -> vitrine não promete estoque.

## Saída
Evidência de teste concorrente no banco real, invariantes preservadas e análise de falhas.
