import type { Product } from "@/site-config/schema";
import { formatPrice, productMessage, whatsappLink } from "@/site-config/format";

export function Price({ cents, unit }: { cents: number; unit: string }) {
  return (
    <p className="price">
      {formatPrice(cents)} <span>/ {unit}</span>
    </p>
  );
}

/** Link de conversa sobre um produto. `label` é o texto visível; o nome acessível sempre cita o produto. */
export function WhatsAppLink({ product, e164, label = "Perguntar pelo WhatsApp" }: { product: Product; e164: string; label?: string }) {
  return (
    <a
      className="link"
      href={whatsappLink(e164, productMessage(product.name))}
      aria-label={`Perguntar pelo WhatsApp sobre ${product.name}`}
    >
      {label}
    </a>
  );
}

/** Card do layout genérico. As variantes da família caixa-carimbo ficam em caixa-carimbo/ProductCardCaixa. */
export function ProductCard({ product, whatsappE164 }: { product: Product; whatsappE164: string | null }) {
  return (
    <li className="product">
      <div className="product-head">
        <h3>{product.name}</h3>
        {product.priceCents !== null && <Price cents={product.priceCents} unit={product.unitLabel} />}
      </div>
      {product.description && <p>{product.description}</p>}
      {whatsappE164 && <WhatsAppLink product={product} e164={whatsappE164} />}
    </li>
  );
}
