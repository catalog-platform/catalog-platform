"use client";

import { useEffect, useRef, useState } from "react";
import type { Product } from "@/site-config/schema";
import { publicUrl } from "@/site-config/base-path";
import { imageNotice } from "@/site-config/product-variants";
import { ProductArt, type ArtKind } from "./caixa-carimbo/illustration";
import "./variants.css";

/**
 * Foto do produto (a primeira de `images`). Renderiza SÓ quando há foto: sem `images` não sai nada (os layouts já
 * têm a sua marca visual). Se o arquivo falhar ao carregar, entra a ilustração de reserva (nunca imagem quebrada,
 * nunca foto de outro produto). O aviso de "foto da versão mini" vem de `represents`.
 */
export function ProductMedia({ product, art, color, illustrations = true, quiet = false, index = 0 }: { product: Product; art: ArtKind; color: string; illustrations?: boolean; quiet?: boolean; index?: number }) {
  const [failed, setFailed] = useState(false);
  const ref = useRef<HTMLImageElement>(null);
  // O erro pode acontecer antes da hidratação (o onError não dispara de novo): confere ao montar.
  useEffect(() => {
    const el = ref.current;
    if (el && el.complete && el.naturalWidth === 0) setFailed(true);
  }, []);
  const image = product.images[index];
  if (!image) return null;
  // Layout que já desenha a ilustração do item (bandeja): foto que falha não empilha uma segunda igual.
  if (failed && quiet) return null;
  const notice = imageNotice(image);
  const legend = [notice, image.caption].filter(Boolean).join(" · ");
  return (
    <figure className="pm" data-failed={failed ? "true" : undefined}>
      {failed ? (
        illustrations ? (
          <span className="pm-art">
            <ProductArt kind={art} color={color} />
          </span>
        ) : (
          <span className="pm-art pm-txt">Foto indisponível no momento</span>
        )
      ) : (
        // eslint-disable-next-line @next/next/no-img-element -- arquivo interno de public/, também no export estático
        <img
          ref={ref}
          src={publicUrl(image.url)}
          srcSet={image.sources.length ? image.sources.map((s) => `${publicUrl(s.url)} ${s.width}w`).join(", ") : undefined}
          sizes={image.sources.length ? "(min-width: 640px) 28rem, 60vw" : undefined}
          alt={image.alt}
          loading="lazy"
          decoding="async"
          width={image.width ?? 320}
          height={image.height ?? 240}
          onError={() => setFailed(true)}
        />
      )}
      {(legend || failed) && (
        <figcaption>{failed ? [legend, "ilustração, a foto não carregou"].filter(Boolean).join(" · ") : legend}</figcaption>
      )}
    </figure>
  );
}
