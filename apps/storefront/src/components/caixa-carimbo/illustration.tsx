import type { CSSProperties } from "react";
import { DEFAULT_FILLINGS } from "@/site-config/theme";

const r2 = (n: number) => Math.round(n * 100) / 100;
const rad = (deg: number) => (deg * Math.PI) / 180;

/** Pregas radiais da forminha de papel: 48 traços alternando vinco e luz. */
const CUP_PLEATS = Array.from({ length: 48 }, (_, i) => {
  const a = rad(7.5 * i);
  return {
    d: `M${r2(35 * Math.cos(a))} ${r2(35 * Math.sin(a))}L${r2(47.4 * Math.cos(a))} ${r2(47.4 * Math.sin(a))}`,
    light: i % 2 === 1,
  };
});

/**
 * Definições SVG compartilhadas (forminha de papel, empada fechada e filtro de tinta do carimbo).
 * Renderizar UMA vez por página; a cor da marca de sabor vem de `--m` no elemento que usa o símbolo.
 */
export function IllustrationDefs() {
  return (
    <svg width="0" height="0" style={{ position: "absolute" }} aria-hidden="true" focusable="false">
      <defs>
        <filter id="cc-tinta" x="-8%" y="-8%" width="116%" height="116%">
          <feTurbulence type="fractalNoise" baseFrequency=".035" numOctaves="2" seed="4" result="w" />
          <feDisplacementMap in="SourceGraphic" in2="w" scale="3.5" result="d" />
          <feTurbulence type="fractalNoise" baseFrequency=".8" numOctaves="3" seed="9" result="n" />
          <feColorMatrix in="n" type="matrix" values="0 0 0 0 0  0 0 0 0 0  0 0 0 0 0  7 0 0 0 -2.4" result="h" />
          <feComposite in="d" in2="h" operator="in" />
        </filter>
        <symbol id="cc-forminha" viewBox="-50 -50 100 100">
          <circle r="48" fill="var(--forminha)" stroke="var(--forminha-dk)" strokeWidth=".9" />
          {CUP_PLEATS.map((p, i) => (
            <path key={i} d={p.d} stroke={p.light ? "#FFFFFF" : "var(--forminha-dk)"} strokeWidth={p.light ? 1.2 : 1} opacity={p.light ? 0.9 : 0.7} />
          ))}
        </symbol>
        {/* Empada fechada: forminha de papel plissada + tampa dourada lisa em cúpula baixa, brilho de gema, duas dobras e marca de sabor. */}
        <symbol id="cc-empada" viewBox="-50 -50 100 100">
          <use href="#cc-forminha" x="-50" y="-50" width="100" height="100" />
          <circle r="40.5" fill="var(--massa-dk)" />
          <circle r="39" fill="var(--massa)" />
          <circle cx="-6" cy="-7" r="27" fill="var(--massa-hi)" opacity=".28" />
          <path d="M-22 14 Q-9 5 8 11" fill="none" stroke="var(--massa-dk)" strokeWidth="1.6" strokeLinecap="round" opacity=".55" />
          <path d="M10 -9 Q21 -4 25 8" fill="none" stroke="var(--massa-dk)" strokeWidth="1.4" strokeLinecap="round" opacity=".5" />
          <path d="M-26 -10 A29 29 0 0 1 -6 -27" fill="none" stroke="var(--massa-hi)" strokeWidth="6" strokeLinecap="round" opacity=".9" />
          <path d="M6 -28 A29 29 0 0 1 20 -20" fill="none" stroke="var(--massa-hi)" strokeWidth="3" strokeLinecap="round" opacity=".65" />
          <circle cx="12" cy="18" r="1.3" fill="var(--massa-dk)" />
          <circle cx="-14" cy="19" r="1" fill="var(--massa-dk)" />
          <circle cx="20" cy="2" r="1" fill="var(--massa-dk)" />
          <circle r="6.2" fill="var(--m)" stroke="var(--ink)" strokeWidth="1" />
        </symbol>
        {/* Torta doce vista de cima: borda de massa com pregas, recheio na cor do sabor e brilho. Forma simples, sem pretender ser foto. */}
        <symbol id="cc-torta" viewBox="-50 -50 100 100">
          <circle r="48" fill="var(--massa-dk)" />
          <circle r="45" fill="var(--massa)" />
          <circle r="45" fill="none" stroke="var(--massa-dk)" strokeWidth="2.2" strokeDasharray="1.6 5.2" opacity=".6" />
          <circle r="34" fill="var(--massa-dk)" />
          <circle r="32.5" fill="var(--m)" stroke="var(--ink)" strokeWidth="1" />
          <path d="M-22 -14 A26 26 0 0 1 -6 -26" fill="none" stroke="#FFFFFF" strokeWidth="5" strokeLinecap="round" opacity=".45" />
        </symbol>
        {/* Quiche vista de cima: borda de massa alta, recheio na cor do sabor e dois cortes em fatia. */}
        <symbol id="cc-quiche" viewBox="-50 -50 100 100">
          <circle r="48" fill="var(--massa-dk)" />
          <circle r="45" fill="var(--massa)" />
          <circle r="45" fill="none" stroke="var(--massa-hi)" strokeWidth="3" strokeDasharray="5 3.2" opacity=".55" />
          <circle r="35" fill="var(--m)" stroke="var(--massa-dk)" strokeWidth="1.4" />
          <path d="M0 0L0 -35M0 0L30.3 17.5" fill="none" stroke="var(--massa-dk)" strokeWidth="1.3" strokeLinecap="round" opacity=".7" />
          <circle cx="-14" cy="12" r="3" fill="var(--massa-hi)" opacity=".6" />
          <circle cx="12" cy="-14" r="2.4" fill="var(--massa-hi)" opacity=".6" />
        </symbol>
        {/* Forma neutra: prato vazio tracejado, para item sem ilustração própria. */}
        <symbol id="cc-neutra" viewBox="-50 -50 100 100">
          <circle r="46" fill="none" stroke="var(--ink)" strokeWidth="2.4" strokeDasharray="4 5" opacity=".55" />
          <circle r="30" fill="var(--m)" opacity=".5" />
        </symbol>
      </defs>
    </svg>
  );
}

export type ArtKind = "empada" | "torta" | "quiche" | "neutra" | "saquinho" | "kit";

/** Ilustração de reserva de um item (empada, torta, quiche ou forma neutra) na cor do sabor. Decorativa. */
export function ProductArt({ kind, color, className }: { kind: ArtKind; color: string; className?: string }) {
  return (
    <svg viewBox={kind === "saquinho" ? "0 0 100 140" : "0 0 100 100"} className={className} style={{ "--m": color } as CSSProperties} aria-hidden="true" focusable="false" data-art={kind}>
      <use href={`#cc-${kind}`} />
    </svg>
  );
}

/** Uma empada fechada vista de cima (forminha de papel plissada, tampa dourada) com a marca de sabor da cor dada. Decorativa. */
export function Empada({ color, className }: { color: string; className?: string }) {
  return (
    <svg viewBox="0 0 100 100" className={className} style={{ "--m": color } as CSSProperties} aria-hidden="true" focusable="false">
      <use href="#cc-empada" />
    </svg>
  );
}

/** Carimbo decorativo (aria-hidden): não carrega informação que não esteja em outro lugar. */
export function Stamp({ arcText, centerText, footText }: { arcText: string; centerText: string; footText: string | null }) {
  const font = { fontFamily: "var(--f-heading)" } as CSSProperties;
  return (
    <div className="carimbo" aria-hidden="true">
      <svg viewBox="0 0 200 200" fill="none" stroke="currentColor">
        <defs>
          <path id="cc-stamp-arc" d="M100 100 m-70 0 a70 70 0 1 1 140 0 a70 70 0 1 1 -140 0" />
        </defs>
        <circle cx="100" cy="100" r="95" strokeWidth="6" />
        <circle cx="100" cy="100" r="58" strokeWidth="2.5" />
        <text style={font} fontWeight="900" fontSize="21" letterSpacing="2.1" fill="currentColor" stroke="none">
          <textPath href="#cc-stamp-arc" startOffset="0">
            {arcText}
          </textPath>
        </text>
        <text x="100" y="96" textAnchor="middle" style={font} fontWeight="900" fontSize="29" fill="currentColor" stroke="none">
          {centerText}
        </text>
        <path d="M68 106h64" strokeWidth="3" />
        {footText && (
          <text x="100" y="128" textAnchor="middle" style={{ fontFamily: "var(--f-body)" }} fontWeight="700" fontSize="13" fill="currentColor" stroke="none">
            {footText}
          </text>
        )}
      </svg>
    </div>
  );
}

export interface TrayProps {
  /** Índice em `fillings` por casa; -1 = casa vazia tracejada. */
  cells: number[];
  fillings: readonly string[];
  ariaLabel: string;
  emptyLabel?: string | null;
  ribbon?: string | null;
  stamp?: { arcText: string; centerText: string; footText: string | null } | null;
  /** Bandeja pequena, só decorativa (aria-hidden). */
  small?: boolean;
}

/** Bandeja/caixa aberta 4 colunas, com fita opcional e carimbo opcional. */
export function Tray({ cells, fillings, ariaLabel, emptyLabel, ribbon, stamp, small }: TrayProps) {
  const palette = fillings.length ? fillings : DEFAULT_FILLINGS;
  return (
    <div
      className={small ? "bandeja peq" : "bandeja"}
      {...(small ? { "aria-hidden": true } : { role: "img", "aria-label": ariaLabel })}
    >
      <div className="grid" aria-hidden="true">
        {cells.map((c, i) =>
          c < 0 ? (
            <span key={i} className="c vazio">
              {emptyLabel}
            </span>
          ) : (
            <span key={i} className="c">
              <Empada color={palette[c % palette.length]!} />
            </span>
          ),
        )}
      </div>
      {ribbon && !small && (
        <div className="fita" aria-hidden="true">
          <span>{ribbon}</span>
        </div>
      )}
      {stamp && !small && <Stamp {...stamp} />}
    </div>
  );
}
