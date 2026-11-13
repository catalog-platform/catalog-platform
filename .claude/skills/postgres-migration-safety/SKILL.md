---
name: postgres-migration-safety
description: Revisar migrations PostgreSQL/EF Core sem perder dados ou causar quebra entre versões.
---
# Skill — Migração de Banco Segura

## Quando usar
Qualquer alteração de schema, constraint, índice, seed, backfill ou versão do EF.

## Passos
1. Ler estado atual e contratos de versões implantadas.
2. Priorizar migração **expand** aditiva, depois backfill, depois mudar leitores/escritores, depois **contract** em release futura.
3. Revisar locks, índices, volume, `NOT NULL` retrocompatível, unicidade tenant-aware, FK composta e rollback do aplicativo.
4. Executar em PostgreSQL real via Testcontainers com migração a partir de banco antigo, não só banco vazio.
5. Testar com dados de tenant A/B, relacionamentos e saldo de estoque.
6. Produzir plano de execução, estimativa operacional, backup/restore e cenários de falha.
7. Proibir `drop`, `truncate`, mass update sem WHERE ou remoção de índice crítico sem autorização humana explícita.

## Evidência
SQL da migration revisado, tempos em staging, testes, backup disponível, plano de forward-fix e impacto no deployment anterior.
