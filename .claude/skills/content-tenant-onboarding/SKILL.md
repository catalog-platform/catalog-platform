---
name: content-tenant-onboarding
description: Preparar site de cliente sem conteúdo inventado e migrar dados fixos para administráveis.
---
# Skill — Onboarding e Conteúdo por Cliente

## Quando usar
Criar nova loja, configurar identidade, receber fotos/textos, importar categorias/produtos, mudar domínio ou ativar API no primeiro site.

## Passos
1. Receber briefing e aprovações de nome, imagens, marcas, produtos, preços, horários, canais e domínio.
2. Validar `SiteConfig` com schema e stable keys. Conteúdo fictício é somente para preview e visivelmente marcado.
3. Conferir links de contato e mensagem de WhatsApp sem prometer pedidos.
4. Validar preview desktop/mobile, SEO canonical e identidade do tenant.
5. Em F2, executar importação idempotente, comparar contagens, imagens, preços, slugs e URLs; não ativar flag sem reconciliação.
6. Em F4, verificar domínio e HTTPS antes de torná-lo ativo; registrar DNS/owner sem inventar valores.
7. Entregar checklist de aprovação assinado e rollback de conteúdo.

## Proibições
Copiar imagens/textos de outro site sem licença; trocar tenant em cache; ativar domínio não verificado; publicar placeholders como dados reais.
