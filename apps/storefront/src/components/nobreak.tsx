import type { ReactNode } from "react";
import { tightUnits } from "@/site-config/product-variants";

/**
 * Texto público sem quebras ruins: espaço não separável entre número e unidade ("1,5 kg", "50 unidades") e palavras
 * compostas com hífen ("alho-poró") em um bloco que não parte. Só muda a apresentação, nunca o conteúdo.
 */
export function nb(text: string): ReactNode[] {
  return tightUnits(text)
    .split(/(\p{L}+(?:-\p{L}+)+)/u)
    .map((part, i) => (i % 2 === 1 ? <span key={i} className="nw">{part}</span> : part));
}
