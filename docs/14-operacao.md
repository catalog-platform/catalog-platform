# 14 — Operação, monitoramento, suporte e recuperação

## Objetivos operacionais (candidatos, não SLA contratual)
- SLO de disponibilidade do site público: alvo inicial **99,9% mensal**, sujeito a orçamento, arquitetura, plano contratado e medição.
- Definir RPO/RTO com capacidade real de backup; como requisito de F3, perseguir RPO <= 1h e RTO <= 4h, mas só afirmar depois de teste de restauração e contrato do provedor.
- Alertar sobre 5xx, falha de DNS/TLS, latência, degradação do DB, falha de upload, timeout e consumo anômalo.

## Logging e métricas
- Log JSON com timeUTC, severity, requestId/traceId, tenantId, releaseVersion, operation, duration; não incluir token ou corpo contendo PII.
- Dashboard por host, por operação e por ambiente. Erros 4xx de validação não entram no mesmo indicador que 5xx de indisponibilidade.
- Verificar uptime externo do site público (não só health da API); health `live` e `ready` distintos.

## Incidentes
1. Detectar e classificar `SEV1` (vazamento/outage generalizado), `SEV2` (fluxo crítico quebrado) ou `SEV3` (defeito menor).
2. Restringir mudança e avaliar impacto por tenant/tempo; acionar responsável técnico e segurança quando necessário.
3. Mitigar: rollback, feature flag ou manutenção por tenant; **nunca** usar escrita manual sem trilha e backup.
4. Validar recuperação via smoke tests e consultas de consistência.
5. Comunicar os afetados de forma objetiva, preservar evidências e registrar postmortem sem culpa.

## Backup / restore
- Verificar política efetiva de snapshots/PITR, retenção e recuperação do banco contratado.
- Teste periódico em ambiente isolado: restaurar banco, rodar migrations compatíveis, validar quantidade de tenants/categorias/produtos/estoques e logs básicos.
- R2: política de versionamento/proteção quando disponível, validação de objetos e plano de recuperação de mídia.
- Segurança: limitar quem pode restaurar/baixar dados; dumps reais nunca vão para CI.

## Suporte
- Em mensagens de erro ao cliente, disponibilizar código/traceId curto para suporte.
- Definir responsável por atendimento e canal. Registrar se incidente afeta todo o serviço ou um cliente.
- Políticas de retenção e exclusão precisam cobrir banco, logs, mídia e backups.
