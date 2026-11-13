---
name: tenant-isolation
description: Checklist obrigatório de isolamento multi-tenant em API, banco, cache, uploads, domínios e UI.
---
# Skill — Tenant Isolation Review

## Quando usar
Qualquer feature que manipule hostnames, identidades, consultas, filtros, relacionamentos, assets, logs ou cache.

## Entradas
PR/tarefa, regras de autorização, endpoints, entidades, queries, cache keys, cenário tenant A e tenant B.

## Procedimento
1. Identificar como tenant é resolvido: domínio verificado no site ou membership autorizada no admin.
2. Enumerar todos os caminhos de leitura, escrita, listagem, paginação, exportação e arquivo.
3. Verificar `TenantId` em queries e relações; exigir teste de recurso A acessado por identidade B.
4. Inspecionar chaves de cache e invalidadores; validar que não podem servir dados de outro tenant.
5. Validar hostname desconhecido, domínio pendente, spoofing do host, acesso cross-tenant e tenant suspenso.
6. Conferir logs sem dados sensíveis e trace com tenant correto.
7. Rodar suíte unit/integration e um E2E de isolamento; documentar o comando e resultado.

## Bloqueadores
Consulta por ID sem tenant; injeção de tenant via header público; asset de outro tenant; `defaultTenant` em host desconhecido; cache compartilhado entre domínios.

## Saída esperada
Tabela de vias de acesso + testes + findings + recomendação APPROVE/BLOCK. Sem evidência = BLOCK.
