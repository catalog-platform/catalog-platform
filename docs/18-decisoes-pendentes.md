# 18 — Decisões em aberto e defaults recomendados

Cada decisão tem dono e deve ser registrada quando concluída. As pendências de negócio não impedem F0; podem bloquear publicação F1.

| ID | Decisão | Proposta de default | Dono | Impacto |
|---|---|---|---|---|
| D-01 | Nome/logo/cores da loja | placeholder interno | cliente | bloqueia go-live F1 |
| D-02 | Fotos reais e direito de uso | fotos autorizadas; caso contrário não usar | cliente | bloqueia go-live F1 |
| D-03 | Preço, unidade e sabores | informados pelo cliente | cliente | bloqueia cardápio final |
| D-04 | WhatsApp, horário, entrega e retirada | não mostrar dado não aprovado | cliente | bloqueia contato real |
| D-05 | Registro do domínio | cliente mantém titularidade | cliente + plataforma | operação F1/F4 |
| D-06 | Cadastro de produto sem categoria | permitir draft, publicar com >=1 categoria | Product | F2 |
| D-07 | Arquivar categoria vinculada | inativar, preservar vínculos | Product | F2 |
| D-08 | Upload máximo por imagem | sugerido 10MB pré-processamento, ajustar | Tech Lead | F2 |
| D-09 | Estoque por produto ou variante | por item vendável, com variant opcional | Product | F3 |
| D-10 | Movimentação manual inicial | exigir motivo e impedir negativo | Product | F3 |
| D-11 | Política de cache da vitrine | tenant-aware; estoque dinâmico | Tech Lead | F2/F3 |
| D-12 | Autenticação | cookie HttpOnly + sessão segura, provider a avaliar | Tech Lead | F2 |
| D-13 | RPO/RTO e plano pago banco | RPO 1h/RTO 4h como alvo | Plataforma | F3 |
| D-14 | Modelo comercial (mensalidade, setup) | adiar até segundo cliente | Negócio | F4 |
| D-15 | Quem é controlador/operador LGPD em cada fluxo | revisar em contrato | Jurídico/negócio | F2 |
| D-16 | Exibição de alergênicos, conservação e peso | campos disponíveis; conteúdo validado | cliente + compliance | F1/F2 |

## Registro de aprovação
Para cada item aprovado: escrever `Decisão`, `Por quê`, `Impacto`, `Aprovado por`, `Data`, `Documentos alterados`. Decisões técnicas arquiteturais também geram ADR.
