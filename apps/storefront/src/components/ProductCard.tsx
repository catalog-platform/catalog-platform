import type { Product } from "@/site-config/schema";
import { formatPrice, productMessage, whatsappLink } from "@/site-config/format";

export function Price({ cents, unit }: { cents: number; unit: string }) {
  return (
    <p className="price">
      {formatPrice(cents)} <span>/ {unit}</span>
    </p>
  );
}

export function ProductCard({ product, whatsappE164 }: { product: Product; whatsappE164: string | null }) {
  return (
    <li className="product">
      <div className="product-head">
        <h4>{product.name}</h4>
        {product.priceCents !== null && <Price cents={product.priceCents} unit={product.unitLabel} />}
      </div>
      {product.description && <p>{product.description}</p>}
      {whatsappE164 && (
        <a className="link" href={whatsappLink(whatsappE164, productMessage(product.name))}>
          Perguntar pelo WhatsApp
        </a>
      )}
    </li>
  );
}
