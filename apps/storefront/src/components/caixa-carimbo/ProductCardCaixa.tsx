import type { CSSProperties } from "react";
import type { Product } from "@/site-config/schema";
import { formatPrice } from "@/site-config/format";
import { DEFAULT_FILLINGS, pickTextColor } from "@/site-config/theme";
import { OrderLink } from "../ProductCard";
import { highlightParts } from "@/site-config/menu-filter";
import { hasExplicitVariants, isOrderable, effectiveVariants } from "@/site-config/product-variants";
import { ProductArt, type ArtKind } from "./illustration";
import { SachetFan } from "./glow-art";
import { ProductMedia } from "../ProductMedia";
import { nb } from "../nobreak";
import { VariantList } from "../VariantList";

/** Texto com os termos da busca em <mark>. Sem termos, é só o texto (HTML igual ao do servidor/export). */
export function Highlight({ text, terms }: { text: string; terms: readonly string[] }) {
  if (terms.length === 0) return <>{nb(text)}</>;
  return (
    <>
      {highlightParts(text, terms).map((p, i) => (p.match ? <mark key={i}>{p.text}</mark> : <span key={i}>{nb(p.text)}</span>))}
    </>
  );
}

export type CaixaVariant = "talao" | "etiqueta" | "bandeja" | "saquinho";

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
  /** Filtro do cardápio: item fora do resultado fica `hidden` (continua no HTML). */
  hidden?: boolean;
  /** Palavras da busca (normalizadas) a destacar no nome e na descrição. */
  terms?: readonly string[];
  /** Mostra os valores de exemplo das variantes (sempre rotulados). */
  showExample?: boolean;
  /** Ilustração de reserva da categoria (bandeja e foto que não carrega). */
  art?: ArtKind;
  /** Termos da busca a destacar (e subir) nas versões do item; vazio = como sempre. */
  variantTerms?: readonly string[];
  /** Nota discreta nos itens sem foto real (labels.illustrationNote). */
  artNote?: string | null;
}

const TAG_DEFAULTS = ["#D9A441", "#8A9A4F", "#C9B07A"] as const;

function priceText(product: Product, pending: string | null): string | null {
  if (product.priceCents === null) return pending;
  return `${formatPrice(product.priceCents)} / ${product.unitLabel}`;
}

/** Variantes de item da família caixa-carimbo: talão, etiqueta de caixa e bandeja de minis. */
export function ProductCardCaixa({
  product,
  variant,
  pricePending = null,
  index = 0,
  textOptions,
  hidden = false,
  terms = [],
  showExample = false,
  art = "empada",
  artNote = null,
  variantTerms = [],
}: Props) {
  const fill = product.fillingColor ?? DEFAULT_FILLINGS[index % DEFAULT_FILLINGS.length]!;
  const explicit = hasExplicitVariants(product);
  // Com variantes o preço mora em cada versão; sem elas, o preço único de sempre.
  const price = explicit ? null : priceText(product, pricePending);
  const prCls = product.priceCents === null ? "pr pend" : "pr";
  const vars = <VariantList product={product} showExample={showExample} className={variant === "bandeja" ? "compact" : undefined} terms={variantTerms} />;
  const media = <ProductMedia product={product} art={art} color={fill} quiet={variant === "bandeja"} />;
  const pend = product.pendingFlavor;
  // Item sem variante pedível (ex.: vaga pendente) não tem link "Pedir".
  const canOrder = !pend && effectiveVariants(product).some((v) => isOrderable(product, v));
  const link = !explicit && canOrder ? <OrderLink product={product} /> : null;

  if (variant === "saquinho") {
    // Cartão "saquinho": arte (um saquinho por cor de variante, ou a ilustração da categoria), nome, descrição, versões com preço em pílula.
    const swatches = product.variants.filter((v) => v.status === "PUBLISHED" && v.swatch).map((v) => v.swatch as string);
    const hasPhoto = product.images.length > 0;
    return (
      <li className="product sachet" id={`prod-${product.key}`} hidden={hidden} style={{ "--c": fill } as CSSProperties}>
        {hasPhoto ? (
          // Fotos reais lado a lado com a MESMA altura (largura proporcional à proporção de cada arquivo), sem recorte.
          <div className="sachet-fotos">
            {product.images.slice(0, 2).map((im, i) => (
              <div key={i} className="foto" style={{ flex: `${(im.width ?? 4) / (im.height ?? 3)} 1 22px` } as CSSProperties}>
                <ProductMedia product={product} art={art} color={fill} index={i} />
              </div>
            ))}
          </div>
        ) : (
          <div className="sachet-art">
            {swatches.length > 1 ? <SachetFan colors={swatches} small /> : <ProductArt kind={art} color={swatches[0] ?? fill} />}
          </div>
        )}
        <div className="sachet-body">
          <h3 className={pend ? "pend-flavor" : undefined}>
            <Highlight text={product.name} terms={terms} />
          </h3>
          {product.description && (
            <p className="d">
              <Highlight text={product.description} terms={terms} />
            </p>
          )}
          {vars}
          {price && <span className={prCls}>{price}</span>}
          {link && <span className="act">{link}</span>}
          {!hasPhoto && artNote && <p className="art-note">{artNote}</p>}
        </div>
      </li>
    );
  }

  if (variant === "talao") {
    return (
      <li className="product" id={`prod-${product.key}`} hidden={hidden} style={{ "--c": fill } as CSSProperties}>
        <span className="sw" aria-hidden="true" />
        <div className="nm">
          <h3 className={pend ? "pend-flavor" : undefined}>
            <Highlight text={product.name} terms={terms} />
          </h3>
          <span className="lead" aria-hidden="true" />
        </div>
        {price && <span className={prCls}>{price}</span>}
        {product.description && <span className="d">
            <Highlight text={product.description} terms={terms} />
          </span>}
        {product.images.length > 0 && <div className="d">{media}</div>}
        {explicit && <div className="d">{vars}</div>}
        {link && <span className="act">{link}</span>}
      </li>
    );
  }

  if (variant === "etiqueta") {
    // Cor de fundo da etiqueta e texto de maior contraste (tinta ou papel), nunca fixo.
    const bg = product.fillingColor ?? TAG_DEFAULTS[index % 4] ?? textOptions.paper;
    const color = pickTextColor(bg, textOptions).color;
    return (
      <li className={`product tag t${(index % 4) + 1}`} id={`prod-${product.key}`} hidden={hidden} style={{ "--c": bg, color } as CSSProperties}>
        <h3 className={pend ? "pend-flavor" : undefined}>
          <Highlight text={product.name} terms={terms} />
        </h3>
        {product.description && <p>
            <Highlight text={product.description} terms={terms} />
          </p>}
        {media}
        {vars}
        {price && <span className={prCls}>{price}</span>}
        {link && <span className="act">{link}</span>}
      </li>
    );
  }

  // bandeja: legenda curta embaixo de cada peça; descrição fica fora para manter a faixa limpa.
  return (
    <li className="product" id={`prod-${product.key}`} hidden={hidden}>
      <ProductArt kind={art} color={fill} />
      <h3 className={pend ? "pend-flavor" : undefined}>
          <Highlight text={product.name} terms={terms} />
        </h3>
      {media}
      {vars}
      {!explicit &&
        (product.priceCents !== null ? (
          <span className="pr">
            {formatPrice(product.priceCents)}
            <small>/ {product.unitLabel}</small>
          </span>
        ) : (
          price && <span className={prCls}>{price}</span>
        ))}
      {link && <span className="act">{link}</span>}
    </li>
  );
}
