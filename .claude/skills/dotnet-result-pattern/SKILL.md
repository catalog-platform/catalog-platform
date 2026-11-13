---
name: dotnet-result-pattern
description: Aplicar Result Pattern, validação de domínio e ProblemDetails consistentes em APIs ASP.NET Core.
---
# Skill — .NET Result Pattern e Contratos de Erro

## Quando usar
Criar ou editar caso de uso, endpoint, regra de negócio, DTO ou tratamento de erro.

## Processo
1. Separar falha de negócio esperada (`Result`) de falha inesperada (exception + middleware).
2. Definir códigos estáveis e semântica 400/401/403/404/409/422/500/503.
3. Não expor entidade EF, stack trace, SQL, caminho de arquivo ou segredo.
4. Mapear `Result` para HTTP via função central, respeitando `ProblemDetails` (RFC 9457).
5. Validar na camada correta: formato de entrada, aplicação/autorização, invariante de domínio e constraint de banco.
6. Traduzir códigos na UI, prever feedback após confirmação real do servidor.
7. Testar sucesso, regra inválida, auth, tenant e falha imprevista simulada.

## Verificação
- Não lançar exceção para produto não encontrado ou categoria duplicada.
- `traceId` aparece no problema de servidor sem vazamento técnico.
- Duas condições diferentes não compartilham código genérico por conveniência.
- Testes de contrato validam JSON/status.

## Saída
Tabela `erro→HTTP→mensagem`, testes e trecho de documentação OpenAPI atualizado.
