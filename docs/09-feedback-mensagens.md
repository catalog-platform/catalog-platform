# 09 — Feedback ao usuário: mensagens, estados e erros

## Princípio
Usuário precisa entender **o que aconteceu, se a ação foi concluída e o que pode fazer agora**. Não confiar apenas em toast que desaparece; fluxos críticos também exibem estado persistente. Não celebrar sucesso antes da confirmação real do servidor.

## Padrões
| Situação | Componente | Regra |
|---|---|---|
| Salvar concluído | toast sucesso + estado atualizado | 'Produto cadastrado com sucesso.' |
| Salvar em andamento | botão loading + bloqueio de reenvio | 'Salvando produto…' |
| Erro de validação | inline no campo + resumo acessível | 'Informe o preço do produto.' |
| Duplicado | inline + toast breve | 'Já existe uma categoria com esse nome.' |
| Erro de servidor | alerta de erro e retry seguro | 'Não foi possível salvar. Tente novamente. Código: …' |
| Rede indisponível | aviso persistente | 'Sem conexão. Verifique sua internet e tente novamente.' |
| Exclusão/arquivamento | diálogo de confirmação | ação, consequência, Cancelar + Arquivar |
| Estoque atualizado | toast + nova quantidade na tela | 'Estoque atualizado: 12 unidades disponíveis.' |
| Conflito concorrente | alerta + atualização de saldo | 'Outra pessoa alterou o estoque. Atualize os dados.' |
| Catálogo vazio | empty state com próximo passo | 'Nenhum produto cadastrado. Adicione o primeiro.' |
| Produto indisponível | badge visível + CTA alternativo | 'Esgotado' / 'Sob encomenda' |

## Políticas
1. Sucesso após resposta 2xx **e** atualização local/revalidação consistente; caso resposta incerta por timeout, **não** afirmar fracasso ou sucesso: informar 'Não foi possível confirmar a operação' e consultar estado, antes de repetir mutação.
2. Associar `errorCode` da API à mensagem traduzida/adequada na UI, sem expor stack trace nem SQL.
3. Erros de campo visíveis sem depender de cor; `role=alert` / `aria-live` conforme contexto; mover foco no envio inválido.
4. Toasters não podem cobrir CTA mobile; duração adaptada à leitura e opção de dispensar; itens críticos persistem.
5. Nunca usar frases genéricas ('deu ruim', 'erro inesperado') sem orientar; incluir código consultável se problema de servidor.
6. As mensagens exibidas devem ser testadas por código de erro e fluxos reais de API.

## Critérios de aceite de qualquer formulário
- Loading e botão com acessibilidade; campos obrigatórios e limites descritos; confirmação de navegação caso edição não salva; sucesso consistente; erros de rede, auth, conflito e validação; retry que não duplica registros; revisão em desktop/mobile.
