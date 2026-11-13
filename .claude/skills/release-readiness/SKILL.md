---
name: release-readiness
description: Gate de publicação com testes, aprovações, rollback, monitoramento e suporte.
---
# Skill — Release Readiness

## Pré-requisitos
PR aprovado por pessoa diferente, suite verde, release identificada, ambiente de staging disponível, plano de rollback e owner humano.

## Checklist
- Comparar escopo com fase e requisitos; nenhuma feature incompleta sem flag.
- Revisar contrato, tenant, auth, backup/migrações, dados sensíveis e custos.
- Rodar E2E de loja A e B desktop/mobile e smoke das rotas públicas.
- Conferir domínio, TLS, DNS, canonical, SEO e informações comerciais reais.
- Testar erros e mensagens: sucesso, validação, timeout, 500, conflito.
- Medir health/5xx/latência após o deploy; congelar release se regressão.
- Fazer rollback com tag/artefato anterior; não reverter banco destrutivamente.

## Conclusão
Gerar `GO` somente com evidências e aprovação humana; caso contrário `NO-GO` + bloqueios e plano de correção. Não implantar produção autonomamente.
