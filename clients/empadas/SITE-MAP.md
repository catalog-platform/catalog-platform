# Mapa do site — Empadas (identidade pendente)

## Navegação F1 (rotas estáveis)
- **`/` Início:** hero com bandeja e CTAs 'Encomendar' e 'Ver cardápio' (sem bloco de destaques, a pedido do proprietário).
- **`/cardapio` Cardápio:** categorias (talão, etiquetas, bandeja, prosa) e tamanhos de caixa, com **busca por nome/descrição e fichas de categoria** (F1-03). Estado em `?q=` e `?cat=` (link compartilhável); o HTML traz todos os sabores e o filtro roda no navegador. Enquanto há busca ou categoria, a faixa 'Do tamanho da fome' e as categorias sem resultado ficam ocultas; sem resultado há aviso e 'Limpar busca'. F1 dados locais de configuração; F2 dados da API.
- **`/encomendar`:** montador de pedido (data, hora, retirada/entrega, quantidade por sabor, mensagem pronta para WhatsApp). O pedido fica guardado só nesta aba (sessionStorage) até fechar ou 'Limpar pedido'; `?sabor=` soma 1 e sai da URL. Não reserva produtos.
- **`/contato`:** remetente, horário, retirada/entrega, WhatsApp aprovado e 'como encomendar' (comanda). Sem história da marca enquanto não houver conteúdo autorizado.
- **Nossa história:** fica para quando houver fotos e texto autorizados; não inventar depoimentos.

## Escolhas de UX
- No mobile, botão WhatsApp pode ser fixo **sem cobrir controles**. Menu em drawer acessível.
- No card, CTA pode montar mensagem: `Olá! Gostaria de saber mais sobre [produto].` sem registrar reserva/pedido.
- Preço visível com unidade ('unidade', 'kit' etc.).
- Quando estoque entrar (F3), cada produto exibe estado claro distinto de encomenda.

## Conteúdo pendente
Nome, logo, cores, fotos, produtos, categorias, preços, WhatsApp, área atendida, horário, história e informações regulatórias pertinentes. Ver `docs/17-briefing-empadas.md`.
