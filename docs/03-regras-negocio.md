# 03 — Regras de negócio (fonte de verdade)

## Tenant e publicação
- RN-001: toda entidade administrável pertence a um `TenantId`, exceto identidades globais e recursos explicitamente globais.
- RN-002: tenant pode estar `Draft`, `Active` ou `Suspended`. Somente `Active` é publicado; `Suspended` exibe estado seguro definido pela plataforma.
- RN-003: o hostname normalizado e **verificado** mapeia para no máximo um tenant ativo. Domínio não cadastrado/desconhecido não usa tenant padrão.
- RN-004: apenas o domínio primário é canônico para SEO. Demais domínios autorizados redirecionam de forma segura, respeitando configuração de acesso.

## Categoria
- RN-010: categoria tem nome, `slug`, ordem e estado ativa/inativa; slug único dentro do tenant.
- RN-011: mesma categoria pode ser usada em vários produtos; produto pode ter várias categorias.
- RN-012: categoria inativa não é filtrável na vitrine pública, mas permanece preservada no admin.
- RN-013: exclusão de categoria com vínculos exige confirmação e deve desvincular de maneira transacional ou bloquear segundo decisão aprovada. Padrão inicial: **arquivar/inativar**, sem exclusão física.

## Produto
- RN-020: produto pertence a um tenant e preço é armazenado em centavos inteiros, moeda BRL inicialmente. Preço não pode ser negativo.
- RN-021: produtos `Draft`/`Archived` ou sem dados obrigatórios não são públicos. `Published` só com nome, preço, slug e dados mínimos de exibição.
- RN-022: slugs de produto são únicos por tenant. Mudanças de slug devem preservar redirecionamento das URLs publicadas.
- RN-023: produto sem fotos pode mostrar placeholder autoral, não imagem de marca alheia.
- RN-024: alterações administrativas de preço, status e fotos são auditadas. Produtos arquivados não são apagados de histórico.
- RN-025: categorias e produtos de uma relação devem obrigatoriamente pertencer ao mesmo tenant (validação na aplicação e consistência no banco quando possível).

## Disponibilidade / estoque
- RN-030: `AvailabilityMode`: `ReadyStock`, `MadeToOrder`, `Unavailable`. `TrackStock` é outra dimensão; disponibilidade não é sinônimo de estoque.
- RN-031: produto `ReadyStock` com `TrackStock=true` é `SoldOut` quando saldo disponível <= 0. `MadeToOrder` exibe 'Sob encomenda', não 'Em estoque'.
- RN-032: saldo não pode se tornar negativo. Ajuste é transação atômica e gera movimento imutável com operador, motivo, momento, delta e saldo resultante.
- RN-033: duas alterações simultâneas são serializadas/condicionadas e nunca causam perda de atualização.
- RN-034: para produto com variantes, cada variante possui saldo próprio; a vitrine mostra disponibilidade agregada somente segundo regra definida no caso de uso.
- RN-035: contato no WhatsApp **não** cria pedido, não reserva nem abate saldo. Não apresentar 'pedido confirmado' sem fluxo de pedidos implementado.
- RN-036: falha de leitura de saldo não pode exibir 'Disponível' por suposição; mostrar 'Disponibilidade a confirmar' e oferecer contato.

## Identidade e segurança
- RN-040: usuário pode pertencer a vários tenants, com papéis separados por membership. Papéis iniciais: `TenantOwner`, `TenantEditor`, `StockOperator`, `PlatformOperator`.
- RN-041: toda operação admin exige autorização no backend para a ação e tenant corrente, inclusive listagem/lookup por id.
- RN-042: operador da plataforma não acessa dados administrativos de cliente sem finalidade/justificativa operacional autorizada e auditada.
- RN-043: publicação de conteúdo com HTML arbitrário, scripts ou SVG não sanitizado é proibida.

## Contactabilidade e alimentos
- RN-050: telefone, WhatsApp, endereço e horário aparecem somente com aprovação do cliente e formato válido. Não publicar formulário de coleta de dados sem política de privacidade e tratamento adequado.
- RN-051: campos de ingredientes, alergênicos, peso/unidade e validade devem ser considerados para empadas, mas a precisão das informações é responsabilidade do comerciante; requisitos de rotulagem e comunicação devem ser verificados caso a caso.
