import type { CSSProperties } from "react";
import { DEFAULT_FILLINGS } from "@/site-config/theme";

const r2 = (n: number) => Math.round(n * 100) / 100;
const rad = (deg: number) => (deg * Math.PI) / 180;

/** Corda de repulgue da forminha: 34 contas ao redor. */
const CRIMP = Array.from({ length: 34 }, (_, i) => {
  const a = rad((360 / 34) * i);
  return { cx: r2(45.5 * Math.cos(a)), cy: r2(45.5 * Math.sin(a)) };
});

/** Pregas da borda da tampa: 60 traços inclinados alternando sombra e brilho. */
const PLEATS = Array.from({ length: 60 }, (_, i) => {
  const a = rad(6 * i);
  const b = rad(6 * i + 15);
  return {
    d: `M${r2(31 * Math.cos(a))} ${r2(31 * Math.sin(a))}L${r2(38.5 * Math.cos(b))} ${r2(38.5 * Math.sin(b))}`,
    light: i % 2 === 1,
  };
});

/**
 * Definições SVG compartilhadas (símbolo da empada de forminha vista de cima e filtro de tinta do carimbo).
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
        <symbol id="cc-empada" viewBox="-50 -50 100 100">
          <circle r="48" fill="var(--foil)" />
          {CRIMP.map((c, i) => (
            <circle key={i} cx={c.cx} cy={c.cy} r="3.3" fill="var(--foil-hi)" stroke="var(--foil-dk)" strokeWidth=".7" />
          ))}
          <circle r="41.5" fill="var(--massa-dk)" />
          <circle r="39.5" fill="var(--massa)" />
          {PLEATS.map((p, i) => (
            <path
              key={i}
              d={p.d}
              stroke={p.light ? "var(--massa-hi)" : "var(--massa-dk)"}
              strokeWidth={p.light ? 1.1 : 2.5}
              strokeLinecap="round"
              opacity={p.light ? 0.7 : 1}
            />
          ))}
          <circle r="29.5" fill="var(--massa)" stroke="var(--massa-dk)" strokeWidth=".9" />
          <path d="M-19.5 -12 A23 23 0 0 1 -2 -22.5" fill="none" stroke="var(--massa-hi)" strokeWidth="5.5" strokeLinecap="round" opacity=".85" />
          <path d="M7 -21 A23 23 0 0 1 17 -15" fill="none" stroke="var(--massa-hi)" strokeWidth="3" strokeLinecap="round" opacity=".6" />
          <circle cx="9" cy="11" r="1.4" fill="var(--massa-dk)" />
          <circle cx="-12" cy="14" r="1.1" fill="var(--massa-dk)" />
          <circle cx="14" cy="-2" r="1" fill="var(--massa-dk)" />
          <circle cx="-15" cy="1" r="1.2" fill="var(--massa-dk)" />
          <circle r="6.2" fill="var(--m)" stroke="var(--ink)" strokeWidth="1" />
          <path d="M-3 .5 Q0 -3 3 .5" fill="none" stroke="var(--ink)" strokeWidth=".8" opacity=".5" />
        </symbol>
      </defs>
    </svg>
  );
}

/** Uma empada vista de cima com a marca de sabor da cor dada. Decorativa (aria-hidden). */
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
          <path id="cc-stamp-arc" d="M100 100 m-74 0 a74 74 0 1 1 148 0 a74 74 0 1 1 -148 0" />
        </defs>
        <circle cx="100" cy="100" r="95" strokeWidth="6" />
        <circle cx="100" cy="100" r="58" strokeWidth="2.5" />
        <text style={font} fontWeight="900" fontSize="24" letterSpacing="2.4" fill="currentColor" stroke="none">
          <textPath href="#cc-stamp-arc" startOffset="0">
            {arcText}
          </textPath>
        </text>
        <text x="100" y="94" textAnchor="middle" style={font} fontWeight="900" fontSize="34" fill="currentColor" stroke="none">
          {centerText}
        </text>
        <path d="M62 105h76" strokeWidth="3" />
        {footText && (
          <text x="100" y="132" textAnchor="middle" style={{ fontFamily: "var(--f-body)" }} fontWeight="700" fontSize="14" fill="currentColor" stroke="none">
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
