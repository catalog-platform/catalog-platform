import type { CSSProperties } from "react";
import type { Product } from "@/site-config/schema";
import { formatPrice } from "@/site-config/format";
import { DEFAULT_FILLINGS, pickTextColor } from "@/site-config/theme";
import { OrderLink } from "../ProductCard";
import { Empada } from "./illustration";

export type CaixaVariant = "talao" | "etiqueta" | "bandeja";

interface Props {
  product: Product;
  /** Sem uso: o link por item agora leva ao montador (/encomendar?sabor=). Mantido para compatibilidade. */
  whatsappE164?: string | null;
  variant: CaixaVariant;
  /** Texto no lugar do preço quando ele ainda não existe (demonstração). Nulo = omitir. */
  pricePending?: string | null;
  /** Posição na categoria: define a cor padrão quando o produto não tem fillingColor. */
  index?: number;
  /** Tinta e papel do tema: o texto das etiquetas usa o de maior contraste com o fundo. */
  textOptions: { ink: string; paper: string };
}

const TAG_DEFAULTS = ["#F1B52E", "#D9593C", "#7C8A3C"] as const;

function priceText(product: Product, pending: string | null): string | null {
  if (product.priceCents === null) return pending;
  return `${formatPrice(product.priceCents)} / ${product.unitLabel}`;
}

/** Variantes de item da família caixa-carimbo: talão, etiqueta de caixa e bandeja de minis. */
export function ProductCardCaixa({ product, variant, pricePending = null, index = 0, textOptions }: Props) {
  const fill = product.fillingColor ?? DEFAULT_FILLINGS[index % DEFAULT_FILLINGS.length]!;
  const price = priceText(product, pricePending);

  if (variant === "talao") {
    return (
      <li className="product" style={{ "--c": fill } as CSSProperties}>
        <span className="sw" aria-hidden="true" />
        <div className="nm">
          <h3>{product.name}</h3>
          <span className="lead" aria-hidden="true" />
        </div>
        {price && <span className="pr">{price}</span>}
        {product.description && <span className="d">{product.description}</span>}
        <span className="act">
          <OrderLink product={product} />
        </span>
      </li>
    );
  }

  if (variant === "etiqueta") {
    // Cor de fundo da etiqueta e texto de maior contraste (tinta ou papel), nunca fixo.
    const bg = product.fillingColor ?? TAG_DEFAULTS[index % 4] ?? textOptions.paper;
    const color = pickTextColor(bg, textOptions).color;
    return (
      <li className={`product tag t${(index % 4) + 1}`} style={{ "--c": bg, color } as CSSProperties}>
        <h3>{product.name}</h3>
        {product.description && <p>{product.description}</p>}
        {price && <span className="pr">{price}</span>}
        <span className="act">
          <OrderLink product={product} />
        </span>
      </li>
    );
  }

  // bandeja: legenda curta embaixo de cada peça; descrição fica fora para manter a faixa limpa.
  return (
    <li className="product">
      <Empada color={fill} />
      <h3>{product.name}</h3>
      {product.priceCents !== null ? (
        <span className="pr">
          {formatPrice(product.priceCents)}
          <small>/ {product.unitLabel}</small>
        </span>
      ) : (
        price && <span className="pr">{price}</span>
      )}
      <span className="act">
        <OrderLink product={product} />
      </span>
    </li>
  );
}
