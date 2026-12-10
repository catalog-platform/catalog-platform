"use client";

import { useEffect, useId, useRef, useState, type Ref } from "react";
import type { SiteConfig } from "../site-config/schema";
import { isOrderDateSelectable, minOrderDate, parseDateInput } from "../site-config/order";

const MONTHS = ["janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro"];
const WEEKDAYS = [
  ["dom", "domingo"],
  ["seg", "segunda-feira"],
  ["ter", "terça-feira"],
  ["qua", "quarta-feira"],
  ["qui", "quinta-feira"],
  ["sex", "sexta-feira"],
  ["sáb", "sábado"],
] as const;
/** Quantos meses à frente o calendário deixa navegar. */
const MONTHS_AHEAD = 6;

const pad = (n: number) => String(n).padStart(2, "0");
const iso = (y: number, m: number, d: number) => `${y}-${pad(m)}-${pad(d)}`;

type Props = {
  id: string;
  value: string;
  config: SiteConfig;
  /** Relógio do navegador; null antes de montar (aí não há como saber o que está disponível). */
  now: Date | null;
  onChange: (date: string) => void;
  invalid?: boolean;
  describedBy?: string;
  triggerRef?: Ref<HTMLButtonElement>;
};

/** "2026-12-10" -> "quinta-feira, 10/12/2026". */
function longLabel(value: string): string {
  const p = parseDateInput(value);
  return p ? `${WEEKDAYS[p.weekday]![1]}, ${pad(p.d)}/${pad(p.m)}/${p.y}` : "";
}

/**
 * Seletor de data próprio: os dias que não aceitam encomenda (dias da semana bloqueados, datas antes do prazo mínimo)
 * aparecem riscados e não podem ser escolhidos. O input date nativo não permite isso.
 */
export function OrderDatePicker({ id, value, config, now, onChange, invalid, describedBy, triggerRef }: Props) {
  const [open, setOpen] = useState(false);
  const wrapRef = useRef<HTMLDivElement>(null);
  const btnRef = useRef<HTMLButtonElement | null>(null);
  const gridId = useId();
  const first = now ? parseDateInput(minOrderDate(config, now)) : null;
  const sel = parseDateInput(value);
  const [view, setView] = useState<{ y: number; m: number } | null>(null);

  // Mês exibido: o da data escolhida, senão o da primeira data aceita.
  function openCalendar() {
    const base = sel ?? first;
    if (!base) return;
    setView({ y: base.y, m: base.m });
    setOpen(true);
  }

  function close(focusTrigger: boolean) {
    setOpen(false);
    if (focusTrigger) btnRef.current?.focus();
  }

  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent | TouchEvent) => {
      if (wrapRef.current && !wrapRef.current.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", onDown);
    document.addEventListener("touchstart", onDown);
    return () => {
      document.removeEventListener("mousedown", onDown);
      document.removeEventListener("touchstart", onDown);
    };
  }, [open]);

  // Ao abrir, o foco vai para o dia escolhido ou para o primeiro dia disponível.
  useEffect(() => {
    if (!open) return;
    const target =
      wrapRef.current?.querySelector<HTMLButtonElement>("button[data-selected='true']") ??
      wrapRef.current?.querySelector<HTMLButtonElement>("button[data-day]:not(:disabled)");
    target?.focus({ preventScroll: false });
    // só ao abrir
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);

  const label = sel ? longLabel(value) : "Escolha a data";

  let calendar = null;
  if (open && view && now && first) {
    const firstWeekday = new Date(view.y, view.m - 1, 1).getDay();
    const days = new Date(view.y, view.m, 0).getDate();
    const cells: (number | null)[] = [...Array<null>(firstWeekday).fill(null), ...Array.from({ length: days }, (_, i) => i + 1)];
    while (cells.length % 7 !== 0) cells.push(null);
    const weeks: (number | null)[][] = [];
    for (let i = 0; i < cells.length; i += 7) weeks.push(cells.slice(i, i + 7));

    const monthIndex = (y: number, m: number) => y * 12 + (m - 1);
    const canPrev = monthIndex(view.y, view.m) > monthIndex(first.y, first.m);
    const canNext = monthIndex(view.y, view.m) < monthIndex(first.y, first.m) + MONTHS_AHEAD;
    const move = (delta: number) => {
      const idx = monthIndex(view.y, view.m) + delta;
      setView({ y: Math.floor(idx / 12), m: (idx % 12) + 1 });
    };

    calendar = (
      <div
        className="ob-cal"
        role="dialog"
        aria-label="Escolher a data"
        onKeyDown={(e) => {
          if (e.key === "Escape") {
            e.stopPropagation();
            close(true);
          }
        }}
      >
        <div className="ob-cal-head">
          <button type="button" className="ob-cal-nav" onClick={() => move(-1)} disabled={!canPrev} aria-label="Mês anterior">
            <span aria-hidden="true">‹</span>
          </button>
          <p className="ob-cal-title" id={`${gridId}-title`} aria-live="polite">
            {MONTHS[view.m - 1]} de {view.y}
          </p>
          <button type="button" className="ob-cal-nav" onClick={() => move(1)} disabled={!canNext} aria-label="Próximo mês">
            <span aria-hidden="true">›</span>
          </button>
        </div>
        <table className="ob-cal-grid" aria-labelledby={`${gridId}-title`}>
          <thead>
            <tr>
              {WEEKDAYS.map(([short, long]) => (
                <th key={short} scope="col" abbr={long}>
                  {short}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {weeks.map((week, wi) => (
              <tr key={wi}>
                {week.map((d, di) => {
                  if (d === null) return <td key={di} />;
                  const date = iso(view.y, view.m, d);
                  const ok = isOrderDateSelectable(config, date, now);
                  const chosen = date === value;
                  return (
                    <td key={di}>
                      <button
                        type="button"
                        data-day={date}
                        data-selected={chosen ? "true" : undefined}
                        className={`ob-cal-day${chosen ? " is-selected" : ""}`}
                        disabled={!ok}
                        aria-pressed={ok ? chosen : undefined}
                        aria-label={`${longLabel(date)}${ok ? "" : ", indisponível"}`}
                        onClick={() => {
                          onChange(date);
                          close(true);
                        }}
                      >
                        {d}
                      </button>
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
        </table>
        <p className="ob-cal-legend">
          <span className="ob-cal-legend-x" aria-hidden="true">
            12
          </span>{" "}
          Dias riscados não aceitam encomendas.
        </p>
      </div>
    );
  }

  return (
    <div className="ob-date" ref={wrapRef}>
      <button
        type="button"
        id={id}
        ref={(el) => {
          btnRef.current = el;
          if (typeof triggerRef === "function") triggerRef(el);
          else if (triggerRef) (triggerRef as { current: HTMLButtonElement | null }).current = el;
        }}
        className={`ob-date-btn${sel ? "" : " is-empty"}`}
        aria-haspopup="dialog"
        aria-expanded={open}
        aria-invalid={invalid ? true : undefined}
        aria-labelledby={`${id}-label ${id}-value`}
        aria-describedby={describedBy}
        onClick={() => (open ? close(false) : openCalendar())}
        disabled={!now}
      >
        <span id={`${id}-value`}>{label}</span>
        <span className="ob-date-ico" aria-hidden="true">
          ▾
        </span>
      </button>
      {calendar}
    </div>
  );
}
