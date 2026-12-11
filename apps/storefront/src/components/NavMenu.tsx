"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useRef, useState } from "react";
import type { KeyboardEvent } from "react";
import type { SiteConfig } from "@/site-config/schema";

/** "/cardapio/" e "/cardapio" são a mesma página; o hash não conta. */
function normalize(path: string): string {
  const p = (path.split("#")[0] ?? "").split("?")[0] ?? "";
  return p.length > 1 ? p.replace(/\/+$/, "") : p || "/";
}

/** Menu: lista inline no desktop; botão com disclosure acessível no mobile. Marca a página atual. */
export function NavMenu({
  items,
  badge,
}: {
  items: SiteConfig["navigation"];
  /** Etiqueta no item cujo href é `badge.href` (config.sections.seasonal.navBadge). */
  badge?: { href: string; text: string } | null;
}) {
  const [open, setOpen] = useState(false);
  const toggleRef = useRef<HTMLButtonElement>(null);
  const pathname = normalize(usePathname() ?? "/");

  function onKeyDown(e: KeyboardEvent) {
    if (e.key === "Escape" && open) {
      setOpen(false);
      toggleRef.current?.focus();
    }
  }

  return (
    <nav aria-label="Principal" className="nav" onKeyDown={onKeyDown}>
      <button
        ref={toggleRef}
        type="button"
        className="nav-toggle"
        aria-expanded={open}
        aria-controls="nav-list"
        onClick={() => setOpen((v) => !v)}
      >
        Menu
      </button>
      <ul id="nav-list" data-open={open}>
        {items.map((item) => {
          const internal = item.href.startsWith("/");
          const current = internal && normalize(item.href) === pathname;
          return (
            <li key={`${item.href}|${item.label}`}>
              {internal ? (
                <Link href={item.href} aria-current={current ? "page" : undefined} onClick={() => setOpen(false)}>
                  {item.label}
                  {badge && normalize(badge.href) === normalize(item.href) && <span className="nav-selo" aria-hidden="true"> {badge.text}</span>}
                </Link>
              ) : (
                <a href={item.href} onClick={() => setOpen(false)}>
                  {item.label}
                </a>
              )}
            </li>
          );
        })}
      </ul>
    </nav>
  );
}
