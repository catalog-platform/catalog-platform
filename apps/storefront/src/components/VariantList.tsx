import Link from "next/link";
import { Fragment, type CSSProperties } from "react";
import type { Product } from "@/site-config/schema";
import {
  effectiveVariants,
  hasExplicitVariants,
  isOrderable,
  lineKey,
  variantDetails,
  variantPriceLine,
  type EffectiveVariant,
} from "@/site-config/product-variants";
import { highlightParts } from "@/site-config/menu-filter";
import "./variants.css";

/** Rota do montador com um sabor (e, se houver, a variante) pré-selecionado: /encomendar?sabor=<chave>&variante=<chave>. */
export function orderVariantHref(productKey: string, variantKey?: string): string {
  const base = `/encomendar?sabor=${encodeURIComponent(productKey)}`;
  return variantKey ? `${base}&variante=${encodeURIComponent(variantKey)}` : base;
}

interface Props {
  product: Product;
  showExample: boolean;
  /** Nome do produto vai no nome acessível do link ("Pedir Torta de maracujá (Mini)"). */
  className?: string;
  /** Termos da busca: a versão que combina sobe para o topo e leva destaque. Vazio = ordem declarada. */
  terms?: readonly string[];
}

/** Texto do rótulo de uma variante: o nome, e o peso/medida logo em seguida na linha de detalhes. */
function Row({ product, v, showExample, terms }: { product: Product; v: EffectiveVariant; showExample: boolean; terms: readonly string[] }) {
  const details = variantDetails(v, true);
  const orderable = isOrderable(product, v);
  const price = variantPriceLine(v, { showExample });
  const pending = price === "Consulte";
  return (
    <div className="var" role="listitem" data-variant={lineKey(product, v)}>
      <span className="v-name">
        {v.swatch && <span className="v-sw" style={{ "--sw": v.swatch } as CSSProperties} aria-hidden="true" />}
        {terms.length ? highlightParts(v.label, terms).map((p, i) => (p.match ? <mark key={i}>{p.text}</mark> : <span key={i}>{p.text}</span>)) : v.label}
      </span>
      <span className="visually-hidden">, </span>
      <span className="v-pr" data-pending={pending ? "true" : undefined}>
        {price}
      </span>
      {details.length > 0 && (
        <span className="v-det">
          {details.map((d, i) => (
            <Fragment key={i}>
              {i > 0 && <span className="visually-hidden">, </span>}
              <span className="v-line">{d}</span>
            </Fragment>
          ))}
        </span>
      )}
      {orderable ? (
        <span className="v-act">
          <Link className="link" href={orderVariantHref(product.key, v.key)} aria-label={`Pedir ${product.name} (${v.descriptor || v.label})`}>
            Pedir
          </Link>
        </span>
      ) : (
        !product.pendingFlavor && <span className="v-off">Indisponível no momento</span>
      )}
    </div>
  );
}

/** Versões comerciais do produto (rótulo, peso/medida, preço ou "Consulte", caixa fechada, mínimo). Só para produtos COM variantes. */
export function VariantList({ product, showExample, className, terms = [] }: Props) {
  if (!hasExplicitVariants(product)) return null;
  let variants = effectiveVariants(product);
  if (variants.length === 0) return null;
  if (terms.length) {
    const hit = (v: EffectiveVariant) => highlightParts(`${v.label} ${v.descriptor}`, terms).some((p) => p.match);
    variants = [...variants.filter(hit), ...variants.filter((v) => !hit(v))];
  }
  return (
    <div className={`vars${className ? ` ${className}` : ""}`} role="list" aria-label={`Versões de ${product.name}`}>
      {variants.map((v) => (
        <Row key={v.key} product={product} v={v} showExample={showExample} terms={terms} />
      ))}
    </div>
  );
}
