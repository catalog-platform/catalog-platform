# Briefing: Nicoleli Glow (nov/2026)

Segundo cliente da plataforma (backlog F4-01, "segundo tenant sem fork"). Loja de itens de maquiagem em Blumenau/SC, vendida por WhatsApp.

## Direção do proprietário (30/11/2026)
- **Estrutura e estilo de páginas semelhantes ao das empadas** (mesmas rotas `/`, `/cardapio`, `/encomendar`, `/contato`, mesmo montador de pedido por WhatsApp, mesma família de componentes).
- **Conteúdo, fontes e paleta próprios, mais femininos.** Nada de reaproveitar textos, marrom/oliva ou as fontes condensadas das empadas.
- Sem fork de código: tenant novo por configuração + tokens, como manda `docs/28`.

## Dados reais (extraídos dos anúncios que a cliente já usa)
Fonte: `referencias/anuncio-pinceis.webp`, `referencias/anuncio-kit-completo.webp`. Valores e contato vieram da própria cliente, mas seguem **a confirmar** antes de produção.

| Item | Dado | Observação |
|---|---|---|
| Marca | Nicoleli Glow | **Nome oficial decidido pela proprietária do projeto (30/11/2026): "Nicoleli Glow".** O perfil do Instagram (`nicoleli.glow`) ainda mostra "Cassia Glow" na bio e no avatar; a cliente pode querer alinhar. "Cassia Glow" não aparece no site |
| Pincéis de maquiagem | R$ 9,00 cada | 4 cores no anúncio: verde-sálvia, azul, coral/pêssego, bege-acinzentado. Cada kit vem em saquinho com tira. Quantidade de pincéis por kit **não informada** |
| Kit completo de maquiagem | R$ 38,00 | Visível no anúncio: faixa/tiara de felpa com laço, 2 pulseiras de felpa, esponjinhas gota, esponjinhas pequenas, puffs triangulares, esponja de limpeza, pincéis rosa. **Contagem de cada peça não informada, não inventar** |
| WhatsApp | (47) 98916-5299 | Nos dois anúncios |
| Entrega | "Entrega facilitada pelos terminais de ônibus de Blumenau/SC" | Quais terminais, dias e horários: pendente |
| Cidade | Blumenau/SC | |
| Instagram | @nicoleli.glow | |

## Pendências para a cliente (bloqueiam produção, F1-11 equivalente)
1. ~~Nome oficial~~ Resolvida: Nicoleli Glow (30/11/2026). Pendente só avisar a cliente de que o Instagram ainda mostra "Cassia Glow".
2. Logo/marca em arquivo (o logotipo do anúncio é uma folha de lótus dourada com "Nicoleli Glow" em serifada; precisa do original autorizado).
3. **Fotos reais dos produtos.** As imagens dos anúncios parecem ilustrações geradas; não usar como foto de produto no site sem confirmar. Hoje o site usa ilustração própria com fallback.
4. Catálogo completo: outros itens além de pincéis e kit? Preços de cada um; se o kit tem variações; estoque (disponível ou sob encomenda).
5. Entrega: terminais atendidos, dias, horários, frete, retirada.
6. Pagamento aceito (Pix, cartão, dinheiro).
7. Quantidade mínima por pedido.
8. Texto/tagline e descrição para SEO; domínio.
9. Aprovação comercial final da dona da loja.

## Privacidade
O perfil do Instagram traz nome pessoal, idade e hashtags. **Não publicar idade nem dados pessoais** no site; usar só o que a cliente autorizar para a marca.

## Direção visual (derivada das referências, a validar)
- Rosa-blush, vinho/bordô (títulos e botões, como nos anúncios), dourado fino como detalhe, creme/pérola de fundo.
- Tipografia: serifada de display com itálico elegante para títulos (anúncio usa serifada com itálico em "Pincéis de maquiagem") e uma sem serifa suave para o corpo. Fontes auto-hospedadas (licença OFL).
- Elementos: cartões de produto "saquinho" translúcido rosa, selo de preço em pílula bordô, filetes e corações finos, folha de lótus como ornamento.
- Mesmo mecanismo de pedido: escolhe item e cor, monta mensagem de WhatsApp. Cores dos pincéis viram variantes.
- Evitar: rosa choque saturado, glitter, excesso de emoji, visual de template genérico.

## Fora de escopo agora
Pagamento online, estoque, login, API. Site estático por `site-config`, como as empadas.
