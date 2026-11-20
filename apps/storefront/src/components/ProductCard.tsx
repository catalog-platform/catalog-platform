import Link from "next/link";
import type { Product } from "@/site-config/schema";
import { formatPrice } from "@/site-config/format";
import { hasExplicitVariants } from "@/site-config/product-variants";
import { ProductMedia } from "./ProductMedia";
import { VariantList } from "./VariantList";

export function Price({ cents, unit }: { cents: number; unit: string }) {
  return (
    <p className="price">
      {formatPrice(cents)} <span>/ {unit}</span>
    </p>
  );
}

/** Rota do montador com um sabor pré-selecionado (1 unidade): /encomendar?sabor=<chave>. */
export function orderHref(productKey: string): string {
  return `/encomendar?sabor=${encodeURIComponent(productKey)}`;
}

/** Link discreto "Pedir": abre o montador com 1 unidade do sabor. O nome acessível cita o produto. */
export function OrderLink({ product, label = "Pedir" }: { product: Product; label?: string }) {
  return (
    <Link className="link" href={orderHref(product.key)} aria-label={`${label} ${product.name}`}>
      {label}
    </Link>
  );
}

/** Card do layout genérico. As variantes da família caixa-carimbo ficam em caixa-carimbo/ProductCardCaixa. */
export function ProductCard({ product, showExample = false }: { product: Product; whatsappE164?: string | null; showExample?: boolean }) {
  const explicit = hasExplicitVariants(product);
  return (
    <li className="product">
      <div className="product-head">
        <h3>{product.name}</h3>
        {!explicit && product.priceCents !== null && <Price cents={product.priceCents} unit={product.unitLabel} />}
      </div>
      {product.description && <p>{product.description}</p>}
      <ProductMedia product={product} art="neutra" color="currentColor" illustrations={false} />
      {explicit ? (
        <VariantList product={product} showExample={showExample} />
      ) : (
        !product.pendingFlavor && <OrderLink product={product} />
      )}
    </li>
  );
}
