import type { CSSProperties } from "react";
import type { Product } from "@/site-config/schema";
import { formatPrice, productMessage, whatsappLink } from "@/site-config/format";
import { DEFAULT_FILLINGS } from "@/site-config/theme";
import { Empada } from "./caixa-carimbo/illustration";

export function Price({ cents, unit }: { cents: number; unit: string }) {
  return (
    <p className="price">
      {formatPrice(cents)} <span>/ {unit}</span>
    </p>
  );
}

export type ProductVariant = "lista" | "talao" | "etiqueta" | "bandeja";

interface Props {
  product: Product;
  whatsappE164: string | null;
  variant?: ProductVariant;
  /** Texto mostrado no lugar do preço quando ele ainda não existe (ex.: demonstração). Nulo = omitir. */
  pricePending?: string | null;
  /** Posição na categoria: define a cor padrão quando o produto não tem fillingColor. */
  index?: number;
}

function WhatsAppLink({ product, e164 }: { product: Product; e164: string }) {
  return (
    <a
      className="link"
      href={whatsappLink(e164, productMessage(product.name))}
      aria-label={`Perguntar pelo WhatsApp sobre ${product.name}`}
    >
      Perguntar pelo WhatsApp
    </a>
  );
}

function priceText(product: Product, pending: string | null): string | null {
  if (product.priceCents === null) return pending;
  return `${formatPrice(product.priceCents)} / ${product.unitLabel}`;
}

export function ProductCard({ product, whatsappE164, variant = "lista", pricePending = null, index = 0 }: Props) {
  const fill = product.fillingColor ?? DEFAULT_FILLINGS[index % DEFAULT_FILLINGS.length]!;
  const price = priceText(product, pricePending);
  const link = whatsappE164 ? <WhatsAppLink product={product} e164={whatsappE164} /> : null;

  if (variant === "talao") {
    return (
      <li className="product" style={{ "--c": fill } as CSSProperties}>
        <span className="sw" aria-hidden="true" />
        <span className="nm">
          <h4>{product.name}</h4>
          <span className="lead" aria-hidden="true" />
        </span>
        {price && <span className="pr">{price}</span>}
        {product.description && <span className="d">{product.description}</span>}
        {link && <span className="act">{link}</span>}
      </li>
    );
  }

  if (variant === "etiqueta") {
    const style = product.fillingColor ? ({ "--c": product.fillingColor } as CSSProperties) : undefined;
    return (
      <li className={`product tag t${(index % 4) + 1}`} style={style}>
        <h4>{product.name}</h4>
        {product.description && <p>{product.description}</p>}
        {price && <span className="pr">{price}</span>}
        {link && <span className="act">{link}</span>}
      </li>
    );
  }

  if (variant === "bandeja") {
    return (
      <li className="product">
        <Empada color={fill} />
        <h4>{product.name}</h4>
        {product.description && <p>{product.description}</p>}
        {price && <span className="pr">{price}</span>}
        {link && <span className="act">{link}</span>}
      </li>
    );
  }

  return (
    <li className="product">
      <div className="product-head">
        <h4>{product.name}</h4>
        {product.priceCents !== null && <Price cents={product.priceCents} unit={product.unitLabel} />}
      </div>
      {product.description && <p>{product.description}</p>}
      {link}
    </li>
  );
}
