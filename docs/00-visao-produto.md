# 00 — Visão, público, escopo e princípios

## Visão
Um único produto de sites institucionais e catálogos comerciais, com tema e conteúdo próprios por empresa, orientado inicialmente a pequenos negócios brasileiros. O primeiro tenant será uma marca de empadas. A referência visual enviada inspira a organização (hero, navegação, categorias, cartões, institucional e contato), **não a reprodução** de aparência, textos, símbolos ou fotografias.

## Perfis
- **Visitante:** encontra o negócio, navega por categoria, busca produtos, vê preço e disponibilidade, entra em contato.
- **Administrador do cliente:** personaliza seu site, cria categorias, produtos e configurações e, na F3, ajusta estoque.
- **Operador do cliente:** na F3, movimenta estoque conforme permissões.
- **Operador da plataforma:** provisiona tenants/domínios, acompanha incidentes; acesso excepcional auditado.

## Não objetivos iniciais
Carrinho com reserva, checkout, PIX integrado, pagamentos, marketplace, cálculo de frete, ERP, multi-idioma, construtor visual drag-and-drop, assinaturas e automação fiscal. A inclusão exige nova proposta e ADR se estrutural.

## Premissas de produto
- Um tenant pode ter múltiplos domínios verificados e um primário.
- Um produto pode integrar várias categorias; uma categoria pode ficar vazia mas não aparece na vitrine se configuração assim determinar.
- Conteúdo, nome, preços e imagens devem vir do tenant; nenhuma marca fixa fica dentro de componentes compartilhados.
- Um catálogo pode operar sem estoque gerenciado (ex.: serviço/encomenda); isso não significa disponibilidade garantida.
- Informações de alimentos (ingredientes, alergênicos, conservação e prazo) são campos opcionais por template, preenchidos/responsabilizados pelo comerciante; verificar obrigações locais.

## Princípios
Simplicidade antes de abstração; tenant isolation by design; acessibilidade e mobile-first; telemetria; segurança por padrão; deploy repetível; migração reversível quando possível; foco em valor entregue por fase.

## Medidas de resultado
- F1: página funcional publicável em desktop/mobile, com contato validado e conteúdo autorizado.
- F2: alteração de preço/imagem/categoria publicada sem deploy de código, com trilha de auditoria.
- F3: saldo atualizado por operações atômicas e exibição correta de esgotado.
- F4: segundo cliente com domínio e tema distintos, sem cópia de código nem vazamento de dados.
