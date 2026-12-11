import type { CSSProperties } from "react";
import { publicUrl } from "@/site-config/base-path";
import type { ProductImage } from "@/site-config/schema";
import { DEFAULT_FILLINGS } from "@/site-config/theme";

/**
 * Material de ilustração da família "glow" (beleza/maquiagem): saquinho de pincéis, kit, folha de lótus e filete
 * com coração. Desenhos próprios e decorativos (aria-hidden): não são foto do produto nem do anúncio da cliente.
 * A cor do pincel vem de `--m` no elemento que usa o símbolo.
 */
const HEADS: { x: number; y: number; rx: number; ry: number; h: number }[] = [
  { x: 26, y: 46, rx: 9, ry: 13, h: 112 },
  { x: 38, y: 52, rx: 5, ry: 9, h: 114 },
  { x: 50, y: 40, rx: 8, ry: 14, h: 116 },
  { x: 62, y: 54, rx: 5, ry: 8, h: 114 },
  { x: 74, y: 48, rx: 8, ry: 12, h: 112 },
];

export function GlowDefs() {
  const tint = { fill: "color-mix(in srgb, var(--m) 48%, white)" } as CSSProperties;
  return (
    <svg width="0" height="0" style={{ position: "absolute" }} aria-hidden="true" focusable="false">
      <defs>
        {/* Saquinho zip translúcido com pincéis na cor `--m`, tira de papel no meio e coração. */}
        <symbol id="cc-saquinho" viewBox="0 0 100 140">
          <rect x="6" y="8" width="88" height="126" rx="11" fill="#F8CFDA" fillOpacity=".78" stroke="#C9778F" strokeWidth="1.6" />
          <path d="M6 28h88" stroke="#C9778F" strokeWidth="1.2" strokeDasharray="2 2.4" fill="none" />
          <circle cx="50" cy="17" r="3.2" fill="#FFF7F3" stroke="#C9778F" strokeWidth="1.1" />
          {HEADS.map((p, i) => (
            <g key={i}>
              <rect x={p.x - 2.6} y={p.y + p.ry - 4} width="5.2" height={p.h - p.y - p.ry + 4} rx="2.6" fill="var(--m)" />
              <rect x={p.x - 3} y={p.y + p.ry - 6} width="6" height="7" rx="1.5" fill="#FFFFFF" fillOpacity=".5" />
              <ellipse cx={p.x} cy={p.y} rx={p.rx} ry={p.ry} style={tint} stroke="var(--m)" strokeWidth=".9" />
            </g>
          ))}
          <rect x="6" y="74" width="88" height="26" fill="#FFF7F3" fillOpacity=".72" />
          <path d="M50 94c-6-4-10-7.4-10-11a5 5 0 0 1 10-1.6 5 5 0 0 1 10 1.6c0 3.6-4 7-10 11Z" fill="#B8406A" fillOpacity=".9" />
          <path d="M14 20c-2 30-2 70 0 104" stroke="#FFFFFF" strokeOpacity=".55" strokeWidth="3.4" strokeLinecap="round" fill="none" />
        </symbol>
        {/* Kit: faixa com laço, esponjas gota, puffs triangulares, disco de limpeza e pincéis rosa. */}
        <symbol id="cc-kit" viewBox="0 0 100 100">
          <rect x="8" y="6" width="84" height="20" rx="10" fill="#F6B9CA" stroke="#D98CA3" strokeWidth="1.4" />
          <path d="M50 16 36 8v16ZM50 16l14-8v16Z" fill="#F29BB5" stroke="#D98CA3" strokeWidth="1.2" strokeLinejoin="round" />
          <rect x="45" y="10" width="10" height="12" rx="4" fill="#EE86A5" stroke="#D98CA3" strokeWidth="1.2" />
          <circle cx="18" cy="44" r="9" fill="#FBE3EA" stroke="#5A1230" strokeWidth="2" />
          <circle cx="18" cy="44" r="5" fill="#FFF7F3" opacity=".6" />
          <path d="M36 34c5-9 13-5 13 3 0 7-6 13-12 13s-8-9-1-16Z" fill="#F7A9BE" stroke="#E58FA8" strokeWidth="1" />
          <path d="M54 34c5-9 13-5 13 3 0 7-6 13-12 13s-8-9-1-16Z" fill="#F4B6C6" stroke="#E58FA8" strokeWidth="1" />
          <circle cx="82" cy="42" r="6.5" fill="#F29BB5" stroke="#E58FA8" strokeWidth="1" />
          <path d="M22 72Q30 51 38 51 46 51 54 72Q38 78 22 72Z" fill="#F29BB5" stroke="#E58FA8" strokeWidth="1" strokeLinejoin="round" />
          <path d="M56 72Q64 51 72 51 80 51 88 72Q72 78 56 72Z" fill="#F7A9BE" stroke="#E58FA8" strokeWidth="1" strokeLinejoin="round" />
          {[24, 34, 44, 54, 64, 74].map((x, i) => (
            <g key={x}>
              <rect x={x} y={84 + (i % 2)} width="2.6" height="13" rx="1.3" fill="#E8A3B6" />
              <ellipse cx={x + 1.3} cy={82 + (i % 2)} rx="3.6" ry="5.2" fill="#F4C2CD" stroke="#D98CA3" strokeWidth=".7" />
            </g>
          ))}
        </symbol>
        {/* Folha de lótus: cinco pétalas em filete. */}
        <symbol id="cc-lotus" viewBox="0 0 60 40">
          <g fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
            <path d="M30 6c-6 7-6 17 0 26 6-9 6-19 0-26Z" />
            <path d="M24 31c-8-2-15-9-17-17 8 0 15 4 19 12" />
            <path d="M36 31c8-2 15-9 17-17-8 0-15 4-19 12" />
            <path d="M22 35c-6 0-11-2-14-6 3-1 7-1 11 1M38 35c6 0 11-2 14-6-3-1-7-1-11 1" />
            <path d="M18 37h24" />
          </g>
        </symbol>
        <symbol id="cc-coracao" viewBox="0 0 20 18">
          <path d="M10 16C4 11.6 1.5 8.6 1.5 5.6A4.2 4.2 0 0 1 10 4a4.2 4.2 0 0 1 8.5 1.6c0 3-2.5 6-8.5 10.4Z" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinejoin="round" />
        </symbol>
      </defs>
    </svg>
  );
}

/** Folha de lótus decorativa (ornamento). */
export function Lotus({ className }: { className?: string }) {
  return (
    <svg className={className} viewBox="0 0 60 40" width="60" height="40" aria-hidden="true" focusable="false">
      <use href="#cc-lotus" />
    </svg>
  );
}

/** Filete fino com coração ao centro (separador). */
export function Filete({ className }: { className?: string }) {
  return (
    <span className={className ? `filete ${className}` : "filete"} aria-hidden="true">
      <i />
      <svg viewBox="0 0 20 18" width="16" height="14" focusable="false">
        <use href="#cc-coracao" />
      </svg>
      <i />
    </span>
  );
}

/** Saquinho de pincéis na cor dada. */
export function Sachet({ color, className }: { color: string; className?: string }) {
  return (
    <svg viewBox="0 0 100 140" className={className} style={{ "--m": color } as CSSProperties} aria-hidden="true" focusable="false">
      <use href="#cc-saquinho" />
    </svg>
  );
}

/** Leque de saquinhos (uma cor por saquinho) sobre um pedestal fino: arte da home e dos cartões. */
export function SachetFan({ colors, small }: { colors: readonly string[]; small?: boolean }) {
  const list = colors.length ? colors : DEFAULT_FILLINGS;
  return (
    <div className={small ? "leque peq" : "leque"} style={{ "--n": list.length } as CSSProperties} aria-hidden="true">
      <div className="leque-fila">
        {list.map((c, i) => (
          <Sachet key={i} color={c} className="saq" />
        ))}
      </div>
      <span className="pedestal" />
    </div>
  );
}

/** Arte da home da família glow: leque de saquinhos, com a pílula (`ribbon`) sobre o pedestal. */
export function GlowTray({ cells, fillings, ariaLabel, ribbon }: { cells: number[]; fillings: readonly string[]; ariaLabel: string; ribbon?: string | null }) {
  const palette = fillings.length ? fillings : DEFAULT_FILLINGS;
  const colors = cells.filter((c) => c >= 0).map((c) => palette[c % palette.length]!);
  return (
    <div className="glow-arte" role="img" aria-label={ariaLabel}>
      <SachetFan colors={colors} />
      {ribbon && (
        <p className="pilula" aria-hidden="true">
          {ribbon.replace(/R\$ /g, "R$ ")}
        </p>
      )}
    </div>
  );
}

/** Foto real da home em moldura (passe-partout), sem filtro nem recorte: o que o cliente enviou. */
export function HeroPhoto({ image, caption }: { image: ProductImage; caption?: string | null }) {
  return (
    <figure className="glow-foto">
      {/* eslint-disable-next-line @next/next/no-img-element -- arquivo interno de public/, também no export estático */}
      <img
        src={publicUrl(image.url)}
        srcSet={image.sources.length ? image.sources.map((s) => `${publicUrl(s.url)} ${s.width}w`).join(", ") : undefined}
        sizes={image.sources.length ? "(min-width: 1000px) 34rem, 92vw" : undefined}
        alt={image.alt}
        width={image.width ?? 960}
        height={image.height ?? 720}
        decoding="async"
        fetchPriority="high"
      />
      {caption && <figcaption>{caption}</figcaption>}
    </figure>
  );
}
