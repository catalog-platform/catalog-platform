# 01 — Entregas incrementais e critérios de saída

Não iniciar uma fase por simples calendário. Publicar cada marco somente após gates de aceitação. As fases podem compartilhar preparação técnica, mas nenhuma funcionalidade incompleta deve ser exposta sem feature flag.

## F0 — Fundação (sem precisar de marca definitiva)
**Entrega:** monorepo, contrato de configuração de loja, design tokens, layouts responsivos, testes e pipeline básicos. Um `tenant` local de exemplo sem dados reais. ADRs e checklists no Git.

**Aceite:** execução local documentada; lint/typecheck/test; preview automático; não há segredos; tema troca por configuração; componentes reutilizáveis; tela sem overflow em 360px.

## F1 — Site de empadas com conteúdo estático (primeiro lançamento)
**Escopo:** Home (hero autoral), cardápio por categorias, detalhe de produto (se necessário), Quem Somos, Encomendas/Contato, WhatsApp, rodapé, SEO, imagens otimizadas, horários/área de atendimento informados pelo cliente; cards com preço e botão de contato. Fonte de dados: configuração estruturada versionada, não banco. Sem painel nem login.

**Fora:** editar no navegador, controle quantitativo de estoque, pedidos transacionais.

**Aceite:** logo, cores, fotos, preços e textos aprovados pelo cliente; nenhuma informação inventada publicada; navegação por teclado e toque; links úteis funcionam; contatos verificados; páginas testadas em mobile/desktop; Lighthouse e E2E smoke registrados; domínio inicial com SSL.

## F2 — Catálogo e personalização administráveis
**Escopo:** API, Postgres, login, papéis/tenants, painel, CRUD categoria, produto, imagens, preço, visibilidade, ordenação, identidade e textos essenciais. Migração inicial dos dados estáticos para o banco de forma repetível. Histórico de alterações críticas.

**Aceite:** operador de empadas consegue cadastrar e atualizar um produto sem deploy; sessão expirada e permissões corretas; bloqueios cross-tenant testados; URLs anteriores preservadas; dados migrados reconciliados; deploy retrocompatível.

## F3 — Estoque e disponibilidade
**Escopo:** `TrackStock`, quantidade disponível, movimentos (+/-), motivo, auditoria, status esgotado, limite de estoque e atualização consistente. Se há variantes, saldo por variante; sem reserva automática por contato WhatsApp.

**Aceite:** nunca saldo abaixo de zero; race tests concorrentes; produto esgotado exibido corretamente; modo sob encomenda distinto; atualização refletida na vitrine sem cache incorreto; operador consegue explicar divergência pelo histórico.

## F4 — Escala multi-cliente e domínios
**Escopo:** onboarding documentado, configurações de site por cliente, domínio customizado com verificação, plano de reversão, observabilidade por tenant e suporte. Preparar operação com mais de um site real.

**Aceite:** dois tenants de prova com dados, temas e domínios separados; testes de isolamento end-to-end; domínio não verificado nunca publica; certificado correto; remoção de domínio não afeta outras lojas.

## Regra de organização
- As fases F0/F1 devem **conter a arquitetura futura sem exigir construir F2/F3**.
- Cada milestone traz entregável demonstrável e evidência de QA.
- Quando nome/logotipo/textos não estiverem disponíveis, usar conteúdo interno de demonstração e impedir deploy como publicação final até aprovação.
